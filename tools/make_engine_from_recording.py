"""
Engine loop from a real F1 recording (tools/sounds_src/f1_engine_recording.mp3, the sound Alexis picked):
takes a steady, loud stretch, evens out its loudness, and turns it into a seamless 2 s loop by cross-fading
its end into its start. The game pitches it with the speed and gear (GameAudio.EnginePitch).

Run:  python tools/make_engine_from_recording.py     (needs ffmpeg, numpy, scipy)
Writes assets/sounds/engine_loop.wav (22.05 kHz mono).
"""
import os, subprocess, tempfile
import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, filtfilt

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "tools", "sounds_src", "f1_engine_recording.mp3")
OUT = os.path.join(ROOT, "assets", "sounds", "engine_loop.wav")
SR = 22050
START, LENGTH, FADE = 1.0, 2.0, 0.3   # seconds: the steady high-rpm stretch of the recording

tmp = os.path.join(tempfile.mkdtemp(), "src.wav")
subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", SRC, "-ac", "1", "-ar", str(SR), tmp], check=True)
_, x = wavfile.read(tmp)
x = x.astype(np.float64) / 32768

a, n, f = int(START * SR), int(LENGTH * SR), int(FADE * SR)
seg = x[a:a + n + f].copy()

# Even out the loudness (the recording swells as the car passes): divide by a slow RMS envelope.
win = int(0.12 * SR)
env = np.sqrt(np.convolve(seg ** 2, np.ones(win) / win, mode="same")) + 1e-4
seg = seg / env * np.median(env)

# A touch less fizz on top (it is played many times over, and pitched up at speed).
b, aa = butter(2, 7000 / (SR / 2))
seg = filtfilt(b, aa, seg)

# Seamless loop: the extra tail fades out over the first FADE seconds, which fade in.
loop = seg[:n].copy()
ramp = np.linspace(0, 1, f)
loop[:f] = loop[:f] * ramp + seg[n:n + f] * (1 - ramp)

loop = loop / np.max(np.abs(loop)) * 0.85
wavfile.write(OUT, SR, (loop * 32767).astype(np.int16))
print("wrote", OUT, f"{len(loop) / SR:.2f}s")
