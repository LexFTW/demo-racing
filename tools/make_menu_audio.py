"""
Menu music and interface sounds, all synthesised (no recordings, no samples):

  menu_music.ogg   a 64 s seamless loop at 120 BPM in A minor (Am - F - C - G): supersaw pad and a
                   16th-note bass arpeggio pumping against a four-on-the-floor kick, claps and hats, a lead
                   hook; intro -> groove -> full -> breakdown -> full, so it can loop for ever.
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

BPM = 120
BEAT = 60 / BPM
BAR = 4 * BEAT
BARS = 32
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

# chords per bar (root, minor/major triad tones as MIDI), A minor: Am F C G
CHORDS = [
    (57, [57, 60, 64]),   # Am
    (53, [53, 57, 60]),   # F
    (48, [55, 60, 64]),   # C (voiced G-C-E)
    (55, [55, 59, 62]),   # G
]


def section(bar):
    if bar < 4: return "intro"
    if bar < 12: return "groove"
    if bar < 20: return "full"
    if bar < 24: return "break"
    return "full2"


def kick():
    n = int(0.45 * SR)
    t = np.arange(n) / SR
    f = 48 + 110 * np.exp(-t * 32)
    ph = 2 * np.pi * np.cumsum(f) / SR
    x = np.sin(ph) * np.exp(-t * 7)
    click = rng.standard_normal(n) * np.exp(-t * 400) * 0.25
    return np.tanh((x + click) * 1.6)


def clap():
    n = int(0.3 * SR)
    t = np.arange(n) / SR
    noise = rng.standard_normal(n)
    e = np.zeros(n)
    for k, o in enumerate((0, 0.008, 0.017, 0.026)):
        i = int(o * SR)
        e[i:] += np.exp(-(t[: n - i]) * (60 if k < 3 else 16))
    x = noise * e
    return sosfilt(butter(2, [900, 4000], btype="band", fs=SR, output="sos"), x) * 1.6


def hat(open_=False):
    n = int((0.22 if open_ else 0.05) * SR)
    t = np.arange(n) / SR
    x = highpass(rng.standard_normal(n), 7000) * np.exp(-t * (14 if open_ else 90))
    return x


def pad_chord(notes, seconds, cutoff):
    n = int(seconds * SR)
    t = np.arange(n) / SR
    x = np.zeros(n)
    for note in notes:
        for det in (-0.12, -0.05, 0.0, 0.06, 0.13):
            x += saw(midi(note + 12) * 2 ** (det / 12), t, rng.random())
    x = lowpass(x / (len(notes) * 5), cutoff, 2)
    return x * env_adsr(n, 0.25, 0.3, 0.85, 0.35)


def pluck(note, seconds, cutoff, amp=1.0):
    n = int(seconds * SR)
    t = np.arange(n) / SR
    x = saw(midi(note), t) * 0.6 + np.sign(np.sin(2 * np.pi * midi(note) * t)) * 0.4
    x = lowpass(x, cutoff, 2)
    return x * env_adsr(n, 0.003, 0.09, 0.25, 0.04) * amp


def sub(note, seconds):
    n = int(seconds * SR)
    t = np.arange(n) / SR
    return np.sin(2 * np.pi * midi(note) * t) * env_adsr(n, 0.004, 0.05, 0.8, 0.03)


def lead_note(note, seconds, amp=1.0):
    n = int(seconds * SR)
    t = np.arange(n) / SR
    vib = 1 + 0.004 * np.sin(2 * np.pi * 5.5 * t) * np.clip(t * 4 - 0.4, 0, 1)
    ph = np.cumsum(midi(note) * vib) / SR
    x = (2 * (ph % 1) - 1) * 0.5 + (2 * ((ph * 1.005) % 1) - 1) * 0.5
    x = lowpass(x, 3800, 2)
    return x * env_adsr(n, 0.01, 0.15, 0.7, 0.12) * amp


# lead hook: (bar offset in a 4-bar phrase, beat, length in beats, MIDI note)
HOOK = [
    (0, 0, 1.5, 76), (0, 1.5, 0.5, 74), (0, 2, 1, 72), (0, 3, 1, 74),
    (1, 0, 2, 72), (1, 2, 1, 69), (1, 3, 1, 72),
    (2, 0, 1.5, 67), (2, 1.5, 0.5, 69), (2, 2, 1, 72), (2, 3, 1, 76),
    (3, 0, 3, 74), (3, 3, 0.5, 72), (3, 3.5, 0.5, 71),
]
HOOK2 = [
    (0, 0, 1, 81), (0, 1, 1, 79), (0, 2, 1.5, 76), (0, 3.5, 0.5, 74),
    (1, 0, 2, 77), (1, 2, 1, 76), (1, 3, 1, 72),
    (2, 0, 1, 79), (2, 1, 1, 76), (2, 2, 1, 72), (2, 3, 1, 76),
    (3, 0, 2, 74), (3, 2, 1, 76), (3, 3, 1, 79),
]


def music():
    tail = int(3 * SR)
    drums = np.zeros(N + tail)
    synths = np.zeros(N + tail)   # ducked by the kick
    leads = np.zeros(N + tail)
    duck = np.ones(N + tail)
    K, C, HC, HO = kick(), clap(), hat(), hat(True)
    for bar in range(BARS):
        sec = section(bar)
        root, tones = CHORDS[bar % 4]
        t0 = bar * BAR
        # pad on every bar, darker in the intro and breakdown
        cutoff = {"intro": 900 + bar * 250, "groove": 2200, "full": 3200, "break": 1500, "full2": 3600}[sec]
        add(synths, pad_chord(tones, BAR + 0.3, cutoff) * (0.85 if sec == "intro" else 0.55 if sec != "break" else 0.75), t0)
        # 16th-note arpeggio
        arp = [tones[0], tones[1], tones[2], tones[1] + 12, tones[2], tones[1], tones[0] + 12, tones[2]]
        if sec != "break" or bar >= 22:
            acut = {"intro": 700 + bar * 450, "groove": 2600, "full": 3800, "break": 1200, "full2": 4200}[sec]
            for k in range(16):
                add(synths, pluck(arp[k % 8] + 12, BEAT / 4, acut, 0.32), t0 + k * BEAT / 4)
        # bass: root offbeat 8ths with a sub
        if sec in ("groove", "full", "full2"):
            for k in range(8):
                note = root - 24 + (12 if k % 2 else 0)
                add(synths, pluck(note, BEAT / 2 * 0.9, 900, 0.6) + sub(root - 24, BEAT / 2 * 0.9) * 0.55, t0 + k * BEAT / 2)
        # drums
        if sec in ("groove", "full", "full2"):
            for b in range(4):
                add(drums, K * 0.95, t0 + b * BEAT)
                i = int((t0 + b * BEAT) * SR)
                d = 1 - 0.55 * np.exp(-np.arange(int(BEAT * SR)) / SR * 9)
                duck[i:i + len(d)] = np.minimum(duck[i:i + len(d)], d)
                if b in (1, 3): add(drums, C * 0.5, t0 + b * BEAT)
                add(drums, HO * 0.22, t0 + b * BEAT + BEAT / 2)
        if sec != "break":
            for k in range(16):
                add(drums, HC * (0.16 if k % 2 else 0.1), t0 + k * BEAT / 4)
        if sec == "break" and bar == 23:   # build-up: snare roll into the drop
            for k in range(16):
                add(drums, C * (0.15 + 0.4 * k / 16), t0 + k * BEAT / 4)
        # lead hook
        if sec in ("full", "full2", "break"):
            hook = HOOK2 if sec == "full2" and (bar - 24) >= 4 else HOOK
            phrase = bar % 4
            for (pb, beat, length, note) in hook:
                if pb == phrase:
                    add(leads, lead_note(note, length * BEAT, 0.42 if sec != "break" else 0.3), t0 + beat * BEAT)
    # crash at the drops
    for bar in (4, 12, 24):
        n = int(1.6 * SR)
        tt = np.arange(n) / SR
        add(drums, highpass(rng.standard_normal(n), 4500) * np.exp(-tt * 2.5) * 0.22, bar * BAR)

    synths *= duck
    # reverb: a decaying noise tail, stereo by two different tails
    ir_n = int(2.2 * SR)
    tt = np.arange(ir_n) / SR
    irs = [lowpass(rng.standard_normal(ir_n), 6000) * np.exp(-tt * 2.6) for _ in range(2)]
    # stereo delay on the lead (dotted 8th)
    dly = int(BEAT * 0.75 * SR)
    lead_l = leads.copy(); lead_r = leads.copy()
    lead_l[dly:] += leads[:-dly] * 0.35
    lead_r[2 * dly:] += leads[:-2 * dly] * 0.25
    send = synths * 0.35 + leads * 0.45 + drums * 0.05
    out = []
    for ch, (ir, lead) in enumerate(zip(irs, (lead_l, lead_r))):
        wet = fftconvolve(send, ir)[: N + tail] * 0.05
        # small stereo width: synths slightly delayed on one side
        s = synths.copy()
        if ch == 1: s = np.concatenate([np.zeros(int(0.011 * SR)), s[: -int(0.011 * SR)]])
        out.append(drums + s + lead + wet)
    x = highpass(np.stack(out, 1).T, 28).T
    # wrap the tail onto the start: a seamless loop
    loop = x[:N].copy()
    loop[:tail] += x[N:N + tail]
    loop = np.tanh(loop / np.max(np.abs(loop)) * 1.25)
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
