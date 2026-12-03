"""
Engine loop from a real F1 recording (tools/sounds_src/f1_engine_recording.mp3, the sound Alexis picked):
takes the stretch where the note holds steady (a pass-by recording wanders in pitch elsewhere) and turns it
into a seamless loop of a whole number of engine cycles, cross-fading its end into its start. The game pitches it with the speed and gear (GameAudio.EnginePitch).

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
START, END = 3.55, 4.15   # seconds: where the recording holds a steady note (~350 Hz) at full volume
FADE = 0.06              # cross-fade at the loop point

tmp = os.path.join(tempfile.mkdtemp(), "src.wav")
subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", SRC, "-ac", "1", "-ar", str(SR), tmp], check=True)
_, x = wavfile.read(tmp)
x = x.astype(np.float64) / 32768

# Fundamental of the chosen stretch (autocorrelation), so the loop holds a whole number of engine cycles:
# no pitch jump or click where it wraps around.
a, b_ = int(START * SR), int(END * SR)
seg = x[a:b_ + int(FADE * SR) + 4000].copy()
core = seg[: b_ - a] - np.mean(seg[: b_ - a])
ac = np.correlate(core, core, "full")[len(core) - 1:]
lo, hi = int(SR / 700), int(SR / 200)
period = (lo + int(np.argmax(ac[lo:hi])))
cycles = int((b_ - a) / period)
n = cycles * period
f = int(FADE * SR)
print(f"fundamental {SR / period:.1f} Hz, {cycles} cycles, loop {n / SR:.3f} s")

# A touch less fizz on top (it is played many times over, and pitched up at speed).
bb, aa = butter(2, 7000 / (SR / 2))
seg = filtfilt(bb, aa, seg)

# Seamless loop: the material just after the loop end fades out over the start, which fades in.
loop = seg[:n].copy()
ramp = np.linspace(0, 1, f)
loop[:f] = loop[:f] * ramp + seg[n:n + f] * (1 - ramp)

loop = loop / np.max(np.abs(loop)) * 0.85
wavfile.write(OUT, SR, (loop * 32767).astype(np.int16))
print("wrote", OUT, f"{len(loop) / SR:.2f}s")
