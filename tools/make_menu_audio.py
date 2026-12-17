"""
Menu music and interface sounds, all synthesised (no recordings, no samples):

  (menu_music.ogg is made by tools/make_menu_music.py)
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
