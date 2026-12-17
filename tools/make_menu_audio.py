"""
Menu music and interface sounds, all synthesised (no recordings, no samples):

  menu_music.ogg   a 120 s seamless loop at 96 BPM in G minor, dark and slow-burning in the spirit of
                   the Motorsport Manager soundtrack: a sub pulse on the tonic, a pad that opens bar by
                   bar, a half-time kick that turns four-to-the-floor, an arpeggio, a lead; then a
                   breakdown and the finale, back into the start.
  ui_click.wav     soft tick for any button
  ui_tab.wav       lighter tick for tabs and chips
  ui_confirm.wav   two rising notes (primary actions)
  ui_back.wav      two falling notes (back)
  ui_error.wav     low double buzz (errors)
  ui_notify.wav    bright chime (notifications / toasts)

Run:  python3 tools/make_menu_audio.py     (numpy + scipy; ffmpeg with libvorbis for the .ogg)
"""
import os
import subprocess
import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, sosfilt, fftconvolve

SR = 44100
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "assets", "sounds")
os.makedirs(OUT, exist_ok=True)
rng = np.random.default_rng(11)

BPM = 96
BEAT = 60 / BPM
BAR = 4 * BEAT
BARS = 48
LENGTH = BARS * BAR
N = int(round(LENGTH * SR))


def midi(n):
    return 440.0 * 2 ** ((n - 69) / 12)


def env_adsr(n, a, d, s, r, sr=SR):
    a, d, r = int(a * sr), int(d * sr), int(r * sr)
    hold = max(0, n - a - d - r)
    e = np.concatenate([
        np.linspace(0, 1, max(a, 1), endpoint=False),
        np.linspace(1, s, max(d, 1), endpoint=False),
        np.full(hold, s),
        np.linspace(s, 0, max(r, 1)),
    ])
    return e[:n] if len(e) >= n else np.pad(e, (0, n - len(e)))


def saw(f, t, phase=0.0):
    x = (t * f + phase) % 1.0
    return 2 * x - 1


def lowpass(x, cutoff, order=2):
    cutoff = min(cutoff, SR * 0.45)
    return sosfilt(butter(order, cutoff, btype="low", fs=SR, output="sos"), x)


def highpass(x, cutoff, order=2):
    return sosfilt(butter(order, cutoff, btype="high", fs=SR, output="sos"), x)


def add(buf, x, start):
    i = int(round(start * SR))
    if i >= len(buf): return
    j = min(len(buf), i + len(x))
    buf[i:j] += x[: j - i]


# ---------------------------------------------------------------- music
#
# "Pole": dark, driving and slow-burning, in the spirit of the Motorsport Manager soundtrack (a heavy sub
# pulse on the tonic, a filtered pad that opens bar by bar, layers that pile up towards the end), written
# from scratch. G minor, 96 BPM, 48 bars:
#   0-8   pulse + pad, closed hats only          8-16  half-time kick, the pad opens
#   16-24 16th arpeggio and snare                24-32 the harmony moves (Eb, Cm, D), first lead phrase
#   32-36 breakdown (pad and pulse)              36-48 everything, brighter, the lead answers itself

# chords per bar group: (bass root, pad tones as MIDI)
GM = (43, [55, 58, 62])      # G minor
EB = (39, [55, 58, 63])      # Eb (G-Bb-Eb)
CM = (36, [55, 60, 63])      # C minor (G-C-Eb)
DM = (38, [54, 57, 62])      # D major (F#-A-D)
PROGRESSION = [GM, GM, GM, GM, EB, CM, GM, DM]


def section(bar):
    if bar < 8: return "intro"
    if bar < 16: return "build"
    if bar < 24: return "drive"
    if bar < 32: return "move"
    if bar < 36: return "break"
    return "full"


def kick():
    n = int(0.6 * SR)
    t = np.arange(n) / SR
    f = 42 + 95 * np.exp(-t * 26)
    ph = 2 * np.pi * np.cumsum(f) / SR
    x = np.sin(ph) * np.exp(-t * 5.5)
    click = highpass(rng.standard_normal(n), 2000) * np.exp(-t * 500) * 0.2
    return np.tanh((x + click) * 2.0)


def snare():
    n = int(0.35 * SR)
    t = np.arange(n) / SR
    body = np.sin(2 * np.pi * 185 * t) * np.exp(-t * 30) * 0.6
    noise = sosfilt(butter(2, [1200, 7000], btype="band", fs=SR, output="sos"), rng.standard_normal(n)) * np.exp(-t * 18)
    return np.tanh((body + noise) * 1.4)


def hat(open_=False):
    n = int((0.25 if open_ else 0.04) * SR)
    t = np.arange(n) / SR
    return highpass(rng.standard_normal(n), 8000) * np.exp(-t * (12 if open_ else 110))


def pad_chord(notes, seconds, cutoff):
    n = int(seconds * SR)
    t = np.arange(n) / SR
    x = np.zeros(n)
    for note in notes:
        for det in (-0.1, -0.03, 0.04, 0.11):
            x += saw(midi(note) * 2 ** (det / 12), t, rng.random())
    x = lowpass(x / (len(notes) * 4), cutoff, 2)
    return x * env_adsr(n, 0.6, 0.4, 0.9, 0.6)


def pulse(note, seconds, cutoff, amp=1.0):
    """The sub pulse: a sine an octave down plus a growling filtered saw."""
    n = int(seconds * SR)
    t = np.arange(n) / SR
    f = midi(note)
    x = np.sin(2 * np.pi * f / 2 * t) * 0.9 + lowpass(saw(f, t) + saw(f * 1.004, t), cutoff, 2) * 0.45
    return np.tanh(x * 1.3) * env_adsr(n, 0.004, 0.08, 0.7, 0.03) * amp


def pluck(note, seconds, cutoff, amp=1.0):
    n = int(seconds * SR)
    t = np.arange(n) / SR
    x = saw(midi(note), t) * 0.5 + np.sign(np.sin(2 * np.pi * midi(note) * t)) * 0.5
    return lowpass(x, cutoff, 2) * env_adsr(n, 0.002, 0.07, 0.15, 0.03) * amp


def lead_note(note, seconds, amp=1.0):
    n = int(seconds * SR)
    t = np.arange(n) / SR
    vib = 1 + 0.005 * np.sin(2 * np.pi * 5 * t) * np.clip(t * 3 - 0.5, 0, 1)
    ph = np.cumsum(midi(note) * vib) / SR
    x = (2 * (ph % 1) - 1) * 0.45 + np.sign(np.sin(2 * np.pi * ph * 0.5 * 2)) * 0.25 + (2 * ((ph * 1.006) % 1) - 1) * 0.3
    return lowpass(x, 3200, 2) * env_adsr(n, 0.02, 0.2, 0.75, 0.25) * amp


# lead phrases over 8 bars: (bar, beat, beats long, MIDI note)
LEAD_A = [
    (0, 0, 3, 67), (0, 3, 1, 70), (1, 0, 2, 74), (1, 2, 2, 72),
    (2, 0, 3, 70), (2, 3, 1, 69), (3, 0, 4, 67),
    (4, 0, 2, 70), (4, 2, 2, 75), (5, 0, 3, 72), (5, 3, 1, 70),
    (6, 0, 2, 74), (6, 2, 1, 72), (6, 3, 1, 70), (7, 0, 4, 69),
]
LEAD_B = [
    (0, 0, 1.5, 79), (0, 1.5, 0.5, 77), (0, 2, 2, 74), (1, 0, 1, 75), (1, 1, 1, 74), (1, 2, 2, 70),
    (2, 0, 1.5, 72), (2, 1.5, 0.5, 74), (2, 2, 2, 75), (3, 0, 4, 74),
    (4, 0, 1.5, 75), (4, 1.5, 0.5, 74), (4, 2, 2, 72), (5, 0, 2, 79), (5, 2, 2, 75),
    (6, 0, 1.5, 74), (6, 1.5, 0.5, 72), (6, 2, 2, 70), (7, 0, 2, 69), (7, 2, 2, 78),
]


def music():
    tail = int(4 * SR)
    drums = np.zeros(N + tail)
    synths = np.zeros(N + tail)   # ducked by the kick
    leads = np.zeros(N + tail)
    duck = np.ones(N + tail)
    K, S, HC, HO = kick(), snare(), hat(), hat(True)
    for bar in range(BARS):
        sec = section(bar)
        root, tones = PROGRESSION[bar % 8]
        t0 = bar * BAR
        # the pad opens bar by bar through the intro and build, closes in the breakdown
        cutoff = {"intro": 300 + bar * 70, "build": 850 + (bar - 8) * 110, "drive": 1800, "move": 2300,
                  "break": 700, "full": 2600 + (bar - 36) * 80}[sec]
        add(synths, pad_chord(tones, BAR + 0.5, cutoff) * (0.7 if sec in ("intro", "break") else 0.5), t0)
        # the pulse: 8ths on the root, a chromatic push into the next bar every 4th bar
        pcut = {"intro": 180, "build": 260, "drive": 420, "move": 520, "break": 200, "full": 650}[sec]
        for k in range(8):
            note = root
            if bar % 4 == 3 and k == 7: note = root + 1
            if bar % 4 == 3 and k == 6: note = root - 1
            add(synths, pulse(note, BEAT / 2 * 0.85, pcut, 0.85 if k % 2 == 0 else 0.6), t0 + k * BEAT / 2)
        # drums
        if sec in ("build", "drive", "move", "full"):
            for b in range(4):
                # half time in the build (beats 1 and 3), four to the floor from the drive
                if sec == "build" and b % 2: continue
                add(drums, K * 0.9, t0 + b * BEAT)
                i = int((t0 + b * BEAT) * SR)
                d = 1 - 0.5 * np.exp(-np.arange(int(BEAT * SR)) / SR * 8)
                duck[i:i + len(d)] = np.minimum(duck[i:i + len(d)], d)
            if sec != "build":
                for b in (1, 3): add(drums, S * 0.42, t0 + b * BEAT)
        if sec in ("move", "full"):
            for b in range(4): add(drums, HO * 0.14, t0 + b * BEAT + BEAT / 2)
        if sec != "break":
            for k in range(16):
                accent = 0.12 if k % 4 == 2 else 0.07
                if sec == "intro" and k % 2: continue
                add(drums, HC * accent, t0 + k * BEAT / 4)
        if bar == 35:   # into the finale: a snare roll and a riser
            for k in range(16):
                add(drums, S * (0.08 + 0.35 * k / 16), t0 + k * BEAT / 4)
            n = int(BAR * SR); tt = np.arange(n) / SR
            add(drums, (highpass(rng.standard_normal(n), 3000) * (1 - tt / BAR) + highpass(rng.standard_normal(n), 7000) * (tt / BAR)) * (tt / BAR) ** 2 * 0.25, t0)
        # 16th arpeggio over the chord, an octave up, opening with the section
        if sec in ("drive", "move", "full"):
            arp = [tones[0], tones[1], tones[2], tones[1], tones[0] + 12, tones[2], tones[1], tones[2]]
            acut = {"drive": 1500 + (bar - 16) * 150, "move": 2800, "full": 3600}[sec]
            for k in range(16):
                add(synths, pluck(arp[k % 8] + 12, BEAT / 4, acut, 0.22), t0 + k * BEAT / 4)
        # the lead: first phrase in the move, both in the finale
        if sec == "move" or sec == "full":
            phrase = LEAD_B if sec == "full" and bar >= 40 else LEAD_A
            pb = (bar - (24 if sec == "move" else 36 if bar < 40 else 40)) % 8
            for (b, beat, length, note) in phrase:
                if b == pb:
                    add(leads, lead_note(note, length * BEAT * 0.97, 0.36), t0 + beat * BEAT)
    # cymbals at the drops
    for bar in (8, 16, 24, 36):
        n = int(2.2 * SR)
        tt = np.arange(n) / SR
        add(drums, highpass(rng.standard_normal(n), 5000) * np.exp(-tt * 1.8) * 0.2, bar * BAR)

    synths *= duck
    ir_n = int(2.8 * SR)
    tt = np.arange(ir_n) / SR
    irs = [lowpass(rng.standard_normal(ir_n), 5000) * np.exp(-tt * 2.2) for _ in range(2)]
    dly = int(BEAT * 0.75 * SR)
    lead_l = leads.copy(); lead_r = leads.copy()
    lead_l[dly:] += leads[:-dly] * 0.3
    lead_r[2 * dly:] += leads[:-2 * dly] * 0.22
    send = synths * 0.3 + leads * 0.5 + drums * 0.06
    out = []
    for ch, (ir, lead) in enumerate(zip(irs, (lead_l, lead_r))):
        wet = fftconvolve(send, ir)[: N + tail] * 0.045
        s = synths.copy()
        if ch == 1: s = np.concatenate([np.zeros(int(0.012 * SR)), s[: -int(0.012 * SR)]])
        out.append(drums + s + lead + wet)
    x = highpass(np.stack(out, 1).T, 25).T
    loop = x[:N].copy()
    loop[:tail] += x[N:N + tail]
    loop = np.tanh(loop / np.max(np.abs(loop)) * 1.3)
    loop = loop / np.max(np.abs(loop)) * 0.9
    wav = os.path.join("/tmp", "menu_music.wav")
    wavfile.write(wav, SR, (loop * 32767).astype(np.int16))
    ogg = os.path.join(OUT, "menu_music.ogg")
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", wav, "-c:a", "libvorbis", "-q:a", "4", ogg], check=True)
    print("wrote menu_music.ogg", f"{LENGTH:.1f}s")


# ---------------------------------------------------------------- interface sounds

def save_ui(name, x, peak=0.8):
    x = np.asarray(x, dtype=np.float64)
    x = x / (np.max(np.abs(x)) + 1e-9) * peak
    fade = min(len(x), int(0.004 * SR))
    x[-fade:] *= np.linspace(1, 0, fade)
    wavfile.write(os.path.join(OUT, name + ".wav"), SR, (x * 32767).astype(np.int16))
    print("wrote", name)


def tone(f, seconds, decay, harm=(1.0, 0.3, 0.1)):
    n = int(seconds * SR)
    t = np.arange(n) / SR
    x = sum(a * np.sin(2 * np.pi * f * (k + 1) * t) for k, a in enumerate(harm))
    return x * np.exp(-t * decay) * np.clip(t / 0.002, 0, 1)


def ui_sounds():
    # click: a short filtered tick with a tiny pitched body
    n = int(0.05 * SR); t = np.arange(n) / SR
    click = highpass(rng.standard_normal(n), 2500) * np.exp(-t * 260) * 0.5 + tone(1800, 0.05, 120, (1.0,)) * 0.6
    save_ui("ui_click", click, 0.55)
    save_ui("ui_tab", highpass(rng.standard_normal(n), 4000) * np.exp(-t * 400) * 0.4 + tone(2600, 0.05, 160, (1.0,)) * 0.5, 0.4)
    c = np.zeros(int(0.32 * SR))
    add(c, tone(midi(81), 0.25, 18), 0); add(c, tone(midi(88), 0.25, 14), 0.075)
    save_ui("ui_confirm", c, 0.6)
    b = np.zeros(int(0.3 * SR))
    add(b, tone(midi(79), 0.22, 22), 0); add(b, tone(midi(74), 0.22, 18), 0.065)
    save_ui("ui_back", b, 0.5)
    e = np.zeros(int(0.32 * SR))
    for o in (0, 0.13):
        nn = int(0.11 * SR); tt = np.arange(nn) / SR
        buzz = lowpass(saw(150, tt) + saw(153, tt), 1200) * np.clip(1 - tt / 0.11, 0, 1)
        add(e, buzz, o)
    save_ui("ui_error", e, 0.6)
    m = np.zeros(int(0.7 * SR))
    for k, note in enumerate((84, 88, 91)):
        add(m, tone(midi(note), 0.6, 7, (1.0, 0.2, 0.05)), k * 0.06)
    save_ui("ui_notify", m, 0.55)


if __name__ == "__main__":
    ui_sounds()
    music()
