"""
Menu music: "Leading Line", an epic, slow-burning loop in the spirit of the Motorsport Manager soundtrack,
written and synthesised from scratch (no samples): G minor, 96 BPM, 48 bars (120 s), stereo.

  0-8    intro     sub pulse on G and a closed choir pad
  8-16   build     a low string ostinato and cinematic booms on 1 and 3; the pad opens
  16-24  drive     full drums, brass swells on the chord changes
  24-32  theme     strings and brass at full width, no melody yet
  32-36  breakdown pad, choir and pulse
  36-44  finale    everything, and only here the theme
  44-48  outro     drums and theme drop out, the pad closes back to the intro's colour

The progression (Gm - Eb - Bb - F) ends on F, which leads back to G minor, the outro thins back to exactly the intro's texture and the
reverb tail is wrapped onto the start, so the loop has no seam.

Run:  python3 tools/make_menu_music.py     (numpy + scipy; ffmpeg with libvorbis for the .ogg)
"""
import os
import subprocess
import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, sosfilt, fftconvolve

SR = 44100
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "assets", "sounds")
rng = np.random.default_rng(2026)

BPM = 96
BEAT = 60 / BPM
BAR = 4 * BEAT
BARS = 48
LENGTH = BARS * BAR
N = int(round(LENGTH * SR))
TAIL = int(5 * SR)


def midi(n):
    return 440.0 * 2 ** ((n - 69) / 12)


def lp(x, f, order=2):
    return sosfilt(butter(order, min(f, SR * 0.45), btype="low", fs=SR, output="sos"), x)


def hp(x, f, order=2):
    return sosfilt(butter(order, f, btype="high", fs=SR, output="sos"), x)


def bp(x, lo, hi, order=2):
    return sosfilt(butter(order, [lo, hi], btype="band", fs=SR, output="sos"), x)


def env(n, a, d, s, r):
    a, d, r = max(int(a * SR), 1), max(int(d * SR), 1), max(int(r * SR), 1)
    hold = max(0, n - a - d - r)
    e = np.concatenate([np.linspace(0, 1, a, endpoint=False), np.linspace(1, s, d, endpoint=False), np.full(hold, s), np.linspace(s, 0, r)])
    return e[:n] if len(e) >= n else np.pad(e, (0, n - len(e)))


def saw(f, t, ph):
    # a softened saw: the sum of the first harmonics only (no buzzy aliasing, nothing "8-bit")
    x = np.zeros_like(t)
    for k in range(1, 14):
        if f * k > SR * 0.4: break
        x += np.sin(2 * np.pi * f * k * t + ph * k) / k
    return x * 0.6


class Mix:
    def __init__(self):
        self.l = np.zeros(N + TAIL)
        self.r = np.zeros(N + TAIL)

    def add(self, x, start, gain=1.0, pan=0.0):
        """x: mono or (left, right). pan -1..1 for mono."""
        i = int(round(start * SR))
        if i >= N + TAIL: return
        if isinstance(x, tuple):
            xl, xr = x
        else:
            xl, xr = x * np.sqrt((1 - pan) / 2) * 1.41, x * np.sqrt((1 + pan) / 2) * 1.41
        j = min(N + TAIL, i + len(xl))
        self.l[i:j] += xl[: j - i] * gain
        self.r[i:j] += xr[: j - i] * gain


# ---------------------------------------------------------------- instruments

def ensemble(notes, seconds, cutoff, attack=0.5, release=0.8, voices=5, spread=0.14):
    """Strings / pad: several detuned voices per note, split over the stereo field."""
    n = int((seconds + release) * SR)
    t = np.arange(n) / SR
    xl, xr = np.zeros(n), np.zeros(n)
    for note in notes:
        for v in range(voices):
            det = (v - (voices - 1) / 2) / max(voices - 1, 1) * spread * 2
            vib = 1 + 0.0025 * np.sin(2 * np.pi * (4.6 + v * 0.3) * t + rng.random() * 6)
            f = midi(note) * 2 ** (det / 12)
            ph = rng.random() * 6
            x = saw(f, t * vib, ph)
            w = (v / max(voices - 1, 1))
            xl += x * (1 - w * 0.7)
            xr += x * (0.3 + w * 0.7)
    e = env(n, attack, 0.4, 0.9, release)
    k = 1 / (len(notes) * voices)
    return (lp(xl * k, cutoff) * e, lp(xr * k, cutoff) * e)


def choir(notes, seconds, cutoff):
    """An "aah" choir: the ensemble through two vowel formants."""
    l, r = ensemble(notes, seconds, 5000, attack=1.0, release=1.2, voices=4, spread=0.1)
    def vowel(x):
        return bp(x, 600, 900) * 1.0 + bp(x, 1000, 1350) * 0.6 + lp(x, 400) * 0.4
    return (lp(vowel(l), cutoff), lp(vowel(r), cutoff))


def spiccato(note, cutoff, amp):
    """A short bowed string note for the ostinato."""
    n = int(BEAT / 2 * SR)
    t = np.arange(n) / SR
    x = saw(midi(note), t, rng.random() * 6) + saw(midi(note) * 1.003, t, rng.random() * 6)
    return lp(x * 0.5, cutoff) * env(n, 0.006, 0.12, 0.25, 0.08) * amp


def brass(notes, seconds, peak_cut):
    """A brass swell: the filter opens with the note."""
    n = int((seconds + 0.6) * SR)
    t = np.arange(n) / SR
    x = np.zeros(n)
    for note in notes:
        for det in (-0.06, 0.06):
            x += saw(midi(note) * 2 ** (det / 12), t, rng.random() * 6)
    x /= len(notes) * 2
    # the filter opens with the swell: a crossfade from a dark to a bright version
    frac = np.clip(t / (seconds * 0.7), 0, 1) ** 1.5
    out = lp(x, 350) * (1 - frac) + lp(x, peak_cut) * frac
    return np.tanh(out * 1.6) * env(n, seconds * 0.6, 0.2, 0.8, 0.6)


def horn(note, seconds, amp):
    """The theme: a warm horn, slow vibrato."""
    n = int((seconds + 0.4) * SR)
    t = np.arange(n) / SR
    vib = 1 + 0.004 * np.sin(2 * np.pi * 5 * t) * np.clip(t * 2 - 0.4, 0, 1)
    f = midi(note)
    # mostly the fundamental: round and warm, not buzzy
    x = saw(f, t * vib, 0) * 0.35 + np.sin(2 * np.pi * f * t * vib) * 0.8 + np.sin(2 * np.pi * f * 2 * t * vib) * 0.12
    return lp(x, 1300) * env(n, 0.12, 0.3, 0.85, 0.5) * amp


def sub_pulse(note, cutoff, amp):
    n = int(BEAT / 2 * 0.9 * SR)
    t = np.arange(n) / SR
    f = midi(note)
    x = np.sin(2 * np.pi * f * t) * 0.9 + lp(saw(f * 2, t, 0), cutoff) * 0.35
    return np.tanh(x * 1.2) * env(n, 0.005, 0.1, 0.75, 0.04) * amp


def boom():
    """A cinematic low hit: a falling sine, a felt-mallet thump and a little noise."""
    n = int(2.2 * SR)
    t = np.arange(n) / SR
    f = 38 + 70 * np.exp(-t * 9)
    x = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * 2.2)
    thump = lp(rng.standard_normal(n), 300) * np.exp(-t * 25) * 0.8
    return np.tanh((x + thump) * 1.5)


def kick():
    n = int(0.5 * SR)
    t = np.arange(n) / SR
    f = 45 + 90 * np.exp(-t * 30)
    x = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * 6)
    return np.tanh((x + hp(rng.standard_normal(n), 2500) * np.exp(-t * 400) * 0.15) * 1.8)


def snare():
    n = int(0.6 * SR)
    t = np.arange(n) / SR
    body = np.sin(2 * np.pi * 180 * t) * np.exp(-t * 22) * 0.7
    noise = bp(rng.standard_normal(n), 900, 6000) * np.exp(-t * 11)
    return np.tanh((body + noise) * 1.3)


def tom(f0):
    n = int(0.9 * SR)
    t = np.arange(n) / SR
    f = f0 * (1 + 0.5 * np.exp(-t * 15))
    return np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * 5) + lp(rng.standard_normal(n), 800) * np.exp(-t * 30) * 0.3


def hat():
    n = int(0.05 * SR)
    t = np.arange(n) / SR
    return hp(rng.standard_normal(n), 8000) * np.exp(-t * 100)


def cymbal():
    n = int(3.5 * SR)
    t = np.arange(n) / SR
    return hp(rng.standard_normal(n), 4500) * np.exp(-t * 1.3)


# ---------------------------------------------------------------- the score

GM = (43, [55, 58, 62])   # G minor
EB = (39, [55, 58, 63])   # Eb
CM = (36, [55, 60, 63])   # C minor
BB = (46, [53, 58, 62])   # Bb
FM = (41, [53, 57, 60])   # F
# i - VI - III - VII: the heroic, "epic trailer" turn of a minor key, back to G minor through F
PROGRESSION = [GM, GM, EB, EB, BB, BB, FM, FM]

# the theme over 8 bars: (bar, beat, beats, MIDI). It climbs to the Bb chord and lands on the fifth of F.
THEME = [
    (0, 0, 1.5, 62), (0, 1.5, 0.5, 65), (0, 2, 2, 67),
    (1, 0, 3, 70), (1, 3, 1, 69),
    (2, 0, 2, 67), (2, 2, 2, 70),
    (3, 0, 4, 70),
    (4, 0, 2, 74), (4, 2, 2, 77),
    (5, 0, 3, 74), (5, 3, 1, 72),
    (6, 0, 2, 72), (6, 2, 2, 69),
    (7, 0, 4, 72),
]


def section(bar):
    if bar < 8: return "intro"
    if bar < 16: return "build"
    if bar < 24: return "drive"
    if bar < 32: return "theme"
    if bar < 36: return "break"
    if bar < 44: return "finale"
    return "outro"


def music():
    strings, pads, brass_bus, lead, drums, sub = (Mix() for _ in range(6))
    duck = np.ones(N + TAIL)
    K, S, H, B, CY = kick(), snare(), hat(), boom(), cymbal()
    T1, T2 = tom(95), tom(70)

    def pad_cut(bar):
        sec = section(bar)
        if sec == "intro": return 700
        if sec == "build": return 700 + (bar - 8) * 180
        if sec in ("drive", "theme"): return 2600
        if sec == "break": return 1400
        if sec == "finale": return 3200
        return 3200 - (bar - 43) * 600   # outro: back to the intro's 700 by the last bar

    for bar in range(BARS):
        sec = section(bar)
        root, tones = PROGRESSION[bar % 8]
        t0 = bar * BAR
        # choir pad on every bar (the thread that runs through the whole loop)
        pads.add(choir(tones, BAR, pad_cut(bar)), t0, 0.9)
        # strings: long chords from the build on, an octave lower too in the big sections
        if sec in ("build", "drive", "theme", "break", "finale") or (sec == "outro" and bar < 46):
            voicing = tones + ([tones[0] - 12] if sec in ("drive", "theme", "finale") else [])
            strings.add(ensemble(voicing, BAR, 1800 if sec != "finale" else 2800, attack=0.35), t0, 0.7)
        # sub pulse in 8ths on the root, with the loop's heartbeat accent on 1 and 3
        pcut = 220 if sec in ("intro", "break", "outro") else 420
        for k in range(8):
            sub.add(sub_pulse(root - 12 if root > 40 else root, pcut, 0.9 if k % 4 == 0 else 0.6), t0 + k * BEAT / 2)
        # ostinato: low strings in 8ths, root and fifth
        if sec in ("build", "drive", "theme", "finale") or (sec == "outro" and bar < 46):
            pattern = [root + 12, root + 19, root + 24, root + 19] * 2
            amp = 0.5 if sec == "build" else 0.7
            for k, note in enumerate(pattern):
                strings.add(spiccato(note, 1600 if sec == "build" else 2400, amp * (1.0 if k % 2 == 0 else 0.75)), t0 + k * BEAT / 2,
                            pan=-0.35 if k % 2 else 0.35)
        # brass swells when the harmony moves (into Eb, Cm and D)
        if sec in ("drive", "theme", "finale") and bar % 8 in (2, 4, 6):
            brass_bus.add(brass([n - 12 for n in tones], BAR * 1.9, 2400 if sec == "finale" else 1800), t0, 0.5)
        # percussion
        if sec in ("build",):
            for b in (0, 2):
                drums.add(B * 0.75, t0 + b * BEAT)
        if sec in ("drive", "theme", "finale"):
            drums.add(B * 0.6, t0)
            for b in range(4):
                drums.add(K * 0.8, t0 + b * BEAT)
                i = int((t0 + b * BEAT) * SR)
                d = 1 - 0.35 * np.exp(-np.arange(int(BEAT * SR)) / SR * 7)
                duck[i:i + len(d)] = np.minimum(duck[i:i + len(d)], d)
            for b in (1, 3):
                drums.add(S * 0.5, t0 + b * BEAT)
            for k in range(8):
                drums.add(H * (0.12 if k % 2 else 0.07), t0 + k * BEAT / 2, pan=0.3)
            if bar % 8 == 7:   # a tom fill into the next phrase
                for k, (tm, off) in enumerate([(T1, 2.0), (T1, 2.5), (T2, 3.0), (T2, 3.5)]):
                    drums.add(tm * 0.55, t0 + off * BEAT, pan=-0.3 + k * 0.2)
        if sec == "outro" and bar < 46:
            drums.add(B * 0.5, t0)
        if bar in (16, 24, 36):
            drums.add(CY * 0.25, t0, pan=0.2)
        if bar == 35:   # into the finale: a roll and a swell
            for k in range(16):
                drums.add(S * (0.08 + 0.4 * k / 16), t0 + k * BEAT / 4)
        # the theme
        # (only in the finale, as in the soundtrack that inspired it: before that the strings carry it)
        if sec == "finale":
            octave = 12
            pb = bar % 8
            for (b, beat, length, note) in THEME:
                if b == pb:
                    lead.add(horn(note + octave, length * BEAT * 0.98, 0.5), t0 + beat * BEAT, pan=-0.1)
                    if sec == "finale":
                        lead.add(horn(note, length * BEAT * 0.98, 0.35), t0 + beat * BEAT, pan=0.15)

    # mix: busses, ducking for the sustained parts, a long stereo hall
    def bus(m, gain, ducked=False):
        l, r = m.l * gain, m.r * gain
        if ducked: l, r = l * duck, r * duck
        return l, r

    parts = [bus(pads, 0.55, True), bus(strings, 0.55, True), bus(brass_bus, 0.5, True), bus(lead, 0.3), bus(drums, 0.75), bus(sub, 0.55, True)]
    dry_l = sum(p[0] for p in parts)
    dry_r = sum(p[1] for p in parts)
    send_l = parts[0][0] * 0.6 + parts[1][0] * 0.5 + parts[2][0] * 0.5 + parts[3][0] * 0.9 + parts[4][0] * 0.25
    send_r = parts[0][1] * 0.6 + parts[1][1] * 0.5 + parts[2][1] * 0.5 + parts[3][1] * 0.9 + parts[4][1] * 0.25
    ir_n = int(4.2 * SR)
    tt = np.arange(ir_n) / SR
    pre = int(0.03 * SR)
    irs = []
    for _ in range(2):
        ir = lp(rng.standard_normal(ir_n), 4500) * np.exp(-tt * 1.6)
        irs.append(np.concatenate([np.zeros(pre), ir]))
    wet_l = fftconvolve(hp(send_l, 150), irs[0])[: N + TAIL] * 0.035
    wet_r = fftconvolve(hp(send_r, 150), irs[1])[: N + TAIL] * 0.035
    l = hp(dry_l + wet_l, 28)
    r = hp(dry_r + wet_r, 28)

    # the seamless loop: the tail (reverb, releases) wraps onto the start
    def wrap(x):
        y = x[:N].copy()
        y[:TAIL] += x[N:N + TAIL]
        return y
    l, r = wrap(l), wrap(r)
    peak = max(np.max(np.abs(l)), np.max(np.abs(r)))
    l, r = np.tanh(l / peak * 1.2), np.tanh(r / peak * 1.2)
    peak = max(np.max(np.abs(l)), np.max(np.abs(r)))
    st = np.stack([l, r], 1) / peak * 0.89
    wav = "/tmp/menu_music.wav"
    wavfile.write(wav, SR, (st * 32767).astype(np.int16))
    os.makedirs(OUT, exist_ok=True)
    ogg = os.path.join(OUT, "menu_music.ogg")
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", wav, "-c:a", "libvorbis", "-q:a", "5", ogg], check=True)
    print("wrote menu_music.ogg", f"{LENGTH:.1f}s")


if __name__ == "__main__":
    music()
