"""
The F1 engine's sound: three loops the game mixes by revs and throttle (EngineSound.cs), and the two sounds
of the gearbox. The base is the recording Alexis picked (tools/sounds_src/f1_engine_recording.mp3): its note
wanders (a car going by), so it is followed and straightened to a constant pitch, which leaves a long loop
instead of a fraction of a second. Under it goes a V6 built pulse by pulse (six slightly uneven cylinders,
each cycle a little different, through the resonances of the exhaust), for the growl and body a microphone
far from the car doesn't catch.

  engine_low.wav   on the throttle, low revs       engine_high.wav  on the throttle, high revs
  engine_off.wav   off the throttle: burble and crackle
  gear_up.wav      upshift crack                   gear_down.wav    downshift blip and pops

All loops hold the same note (440 Hz of firing, 8800 rpm) and length, and wrap around seamlessly.
Run:  python tools/make_engine.py     (needs ffmpeg, numpy, scipy)
"""
import os
import subprocess
import tempfile
import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, sosfiltfilt

ROOT = os.environ.get("ROOT") or os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "tools", "sounds_src", "f1_engine_recording.mp3")
OUT = os.environ.get("OUT") or os.path.join(ROOT, "assets", "sounds")
SR = 32000
F0 = 440.0                 # firing frequency of the loops
CYCLES = 176               # engine cycles (six firings each) in a loop: 2.4 s
N = int(round(CYCLES * 6 / F0 * SR))
rng = np.random.default_rng(11)


def save(name, x, rms_db=None, peak=0.95):
    if rms_db is not None: x = x / np.sqrt(np.mean(x ** 2)) * 10 ** (rms_db / 20)
    over = np.max(np.abs(x)) / peak
    if over > 1: x = np.tanh(x / peak * 1.0) * peak if over < 1.6 else x / over
    wavfile.write(os.path.join(OUT, name + ".wav"), SR, (x * 32767).astype(np.int16))
    print(f"{name}: {len(x) / SR:.2f} s, rms {20 * np.log10(np.sqrt(np.mean(x ** 2))):.1f} dB, peak {np.max(np.abs(x)):.2f}")


def shape(x, gain):
    """Circular filter: gain(f) for each frequency (loops stay seamless)."""
    return np.fft.irfft(np.fft.rfft(x) * gain(np.fft.rfftfreq(len(x), 1 / SR)), len(x))


def low(f, fc, order=2): return 1 / np.sqrt(1 + (f / fc) ** (2 * order))
def high(f, fc, order=2): return 1 - low(f, fc, order) if fc <= 0 else 1 / np.sqrt(1 + (fc / np.maximum(f, 1e-3)) ** (2 * order))
def bump(f, fc, width, db): return 10 ** (db / 20 * np.exp(-0.5 * (np.log2(np.maximum(f, 1) / fc) / width) ** 2))


# ---------------------------------------------------------------- the recording, straightened
def recording():
    wav = os.path.join(tempfile.mkdtemp(), "src.wav")
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", SRC, "-ac", "1", "-ar", str(SR), wav], check=True)
    x = wavfile.read(wav)[1].astype(float) / 32768
    a, b = int(3.05 * SR), int(6.6 * SR)
    x = x[a:b]
    # The note, moment by moment: the strongest harmonic comb near the last one.
    win, hop = 4096, 256
    w = np.hanning(win)
    pad = 16384
    freqs, cur = [], 375.0
    for i in range(0, len(x) - win, hop):
        spec = np.abs(np.fft.rfft(x[i:i + win] * w, pad))
        cand = np.arange(cur - 9, cur + 9, 0.25)
        score = sum(g * np.interp(cand * k, np.arange(len(spec)) * SR / pad, spec) for k, g in ((1, 1.0), (2, 1.0), (3, 0.8)))
        cur = cand[int(np.argmax(score))]
        freqs.append(cur)
    k = np.ones(9) / 9
    f = np.convolve(np.pad(freqs, 4, mode="edge"), k, "valid")
    t = (np.arange(len(f)) * hop + win / 2)
    note = np.interp(np.arange(len(x)), t, f)
    print(f"recording: note {note.min():.0f}-{note.max():.0f} Hz")
    # Read it at a speed that holds F0, and settle what drift is left on the fundamental itself.
    for _ in range(3):
        phase = np.cumsum(note) / SR                       # firings since the start
        m = int((phase[-1] - phase[0]) / F0 * SR)
        at = np.interp(phase[0] + np.arange(m) * F0 / SR, phase, np.arange(len(x)))
        y = np.interp(at, np.arange(len(x)), x)
        demod = y * np.exp(-2j * np.pi * F0 * np.arange(m) / SR)
        sos = butter(2, 12 / (SR / 2), output="sos")
        env = sosfiltfilt(sos, demod.real) + 1j * sosfiltfilt(sos, demod.imag)
        drift = np.gradient(np.unwrap(np.angle(env))) * SR / (2 * np.pi)
        note = np.maximum(note + np.interp(np.arange(len(x)), at, np.clip(drift, -8, 8) * note[np.clip(at.astype(int), 0, len(x) - 1)] / F0), 200)
    # Even out the level band by band (the car drives away during it).
    out = np.zeros_like(y)
    edges = [0, 700, 1500, 3200, 14000]
    for lo, hi in zip(edges[:-1], edges[1:]):
        sos = butter(4, [max(lo, 60) / (SR / 2), hi / (SR / 2)], btype="band", output="sos")
        band = sosfiltfilt(sos, y)
        lvl = np.sqrt(np.maximum(sosfiltfilt(butter(2, 3 / (SR / 2), output="sos"), band ** 2), 1e-9))
        ref = np.percentile(lvl, 70)
        out += band * np.clip(ref / lvl, 0.4, 3.5)
    # A loop: whole cycles, the end melting into the start, at the point where the two agree best.
    fade = int(0.22 * SR)
    period = SR / F0
    best = max(range(0, max(1, len(out) - N - fade), int(period * 6)), key=lambda s: np.dot(out[s:s + fade], out[s + N:s + N + fade])) if len(out) > N + fade else 0
    if len(out) < N + fade: raise SystemExit(f"too short: {len(out)} of {N + fade}")
    loop = out[best:best + N].copy()
    r = np.linspace(0, 1, fade)
    loop[:fade] = loop[:fade] * np.sin(r * np.pi / 2) ** 2 + out[best + N:best + N + fade] * np.cos(r * np.pi / 2) ** 2
    return loop / np.sqrt(np.mean(loop ** 2))


# ---------------------------------------------------------------- the engine, pulse by pulse
def pulses(uneven, jitter, misfire=0.0, width=0.32):
    """Exhaust pulses of a V6 (one buffer, wrapping around): banks not evenly spaced, no two cylinders alike."""
    t = np.zeros(N)
    amp = 1 + uneven * np.array([0.55, -0.35, 0.2, -0.6, 0.4, -0.2])
    lag = uneven * np.array([0.0, 0.09, -0.02, 0.07, 0.01, 0.10])     # in firings
    step = SR / F0
    for c in range(CYCLES):
        for k in range(6):
            a = amp[k] * (1 + jitter * rng.standard_normal())
            if misfire and rng.random() < misfire: a *= rng.uniform(0.0, 2.6)
            at = (c * 6 + k + lag[k] + 0.012 * jitter * 10 * rng.standard_normal() * 0.3) * step
            n0 = int(np.floor(at))
            m = int(step * 2.2)
            u = (np.arange(m) + (n0 - at)) / step
            # A sharp front, then the rarefaction behind it.
            p = np.where(u >= 0, (np.maximum(u, 0) / 0.05) * np.exp(1 - np.maximum(u, 0) / 0.05) * 1.0 - 0.42 * np.exp(-((u - width) / 0.16) ** 2), 0)
            np.add.at(t, (n0 + np.arange(m)) % N, a * p)
    return t - t.mean()


def noise(lo, hi):
    x = rng.standard_normal(N)
    return shape(x, lambda f: high(f, lo) * low(f, hi))


def exhaust(x, pitch, tilt):
    """The pipe, as heard when the loop is played at this pitch (its resonances don't move with the revs)."""
    def g(f):
        r = f * pitch
        return (high(r, 90) * bump(r, 210, 0.5, 5) * bump(r, 520, 0.35, 6) * bump(r, 1150, 0.3, 5) * bump(r, 2300, 0.35, 4)
                * bump(r, 1650, 0.2, -4) * low(r, tilt, 1) * low(r, 9000, 3))
    return shape(x, g)


def unit(x): return x / np.sqrt(np.mean(x ** 2))


def voice(x, target):
    """Sets how loud each order of the note is (dB, by multiples of the firing note), leaving its texture alone."""
    spec = np.abs(np.fft.rfft(x))
    f = np.fft.rfftfreq(N, 1 / SR)
    ks = np.array(sorted(target))
    have = np.array([20 * np.log10(np.sqrt(np.sum(spec[(f > F0 * k - 10) & (f < F0 * k + 10)] ** 2)) + 1e-9) for k in ks])
    want = np.array([target[k] for k in ks])
    fix = np.clip(want - have - (want - have)[list(ks).index(1.0)], -24, 24)
    return shape(x, lambda f: 10 ** (np.interp(f / F0, ks, fix) / 20) * high(f, F0 / 7, 3))


def on(rec, pitch, tilt, growl, rec_gain, drive, hiss, target):
    p = pulses(uneven=growl, jitter=0.10)
    gate = np.maximum(p, 0) / np.max(p)
    air = noise(700, 7000) * (0.35 + gate) * hiss          # gas rushing out with every pulse
    x = unit(exhaust(unit(p) + air, pitch, tilt))
    x = unit(np.tanh(drive * x))
    r = unit(shape(rec, lambda f: high(f * pitch, 150) * low(f * pitch, 7500, 2)))
    y = x + rec_gain * r
    y = unit(voice(y, target))
    # Turbo and hybrid: a thin whistle far above, barely there.
    t = np.arange(N) / SR
    k = round(6.27 * F0 * N / SR) * SR / N
    y += 0.018 * np.sin(2 * np.pi * k * t + 1.5 * np.sin(2 * np.pi * 5 * SR / N * t))
    return shape(y, lambda f: low(f * pitch, 8500, 3))


# Orders of the note, in dB: the recording's own balance (its first two are as loud as each other), with the
# halves (the growl of the uneven cylinders) that a far microphone loses.
LOW = {1 / 6: -24, 1 / 3: -15, 0.5: -7, 1: 0, 1.5: -6, 2: 0, 2.5: -9, 3: -5, 3.5: -12, 4: -8, 4.5: -15, 5: -11, 5.5: -18, 6: -13, 6.5: -20, 7: -16, 7.5: -22, 8: -18, 8.5: -25, 10: -22, 14: -28}
HIGH = {1 / 6: -30, 1 / 3: -24, 0.5: -10, 1: 0, 1.5: -11, 2: -1, 2.5: -13, 3: -5, 3.5: -16, 4: -9, 4.5: -19, 5: -12, 5.5: -23, 6: -18, 6.5: -25, 7: -21, 7.5: -27, 8: -24, 8.5: -30, 10: -28, 14: -34}
OFF = {1 / 6: -18, 1 / 3: -12, 0.5: -4, 1: 0, 1.5: -3, 2: -5, 2.5: -7, 3: -9, 3.5: -12, 4: -13, 4.5: -17, 5: -17, 5.5: -20, 6: -20, 6.5: -23, 7: -23, 7.5: -26, 8: -26, 8.5: -29, 10: -30, 14: -36}


def off(rec, pitch):
    # Throttle shut: the note thins out, uneven firing takes over, fuel crackles in the pipes.
    p = pulses(uneven=0.75, jitter=0.45, misfire=0.16)
    x = unit(np.tanh(1.5 * unit(exhaust(unit(p) + 0.5 * noise(400, 4000) * np.maximum(p, 0), pitch, 1500))))
    pops = np.zeros(N)
    for _ in range(15):
        at, m = rng.integers(0, N), int(0.035 * SR)
        u = np.arange(m) / SR
        b = rng.standard_normal(m) * np.exp(-u * rng.uniform(140, 260)) * rng.uniform(0.6, 1.9)
        np.add.at(pops, (at + np.arange(m)) % N, b)
    pops = shape(pops, lambda f: high(f * pitch, 180) * low(f * pitch, 2600, 1))
    r = unit(shape(rec, lambda f: high(f * pitch, 200) * low(f * pitch, 2200, 2)))
    return unit(voice(x + 0.5 * r, OFF)) + 1.4 * pops


def gear_up():
    # The ignition cut on an upshift: a dry crack and a short bark.
    n = int(0.16 * SR)
    t = np.arange(n) / SR
    crack = shape(rng.standard_normal(n) * np.exp(-t * 75), lambda f: high(f, 350) * low(f, 3800))
    thump = np.sin(2 * np.pi * np.cumsum(150 + 160 * np.exp(-t * 60)) / SR) * np.exp(-t * 38)
    return (unit(crack) * 0.8 + unit(thump) * 0.8) * np.minimum(1, t / 0.001) * np.minimum(1, (t[-1] - t) / 0.02)


def gear_down():
    # The blip on a downshift, and two or three pops of unburnt fuel behind it.
    n = int(0.42 * SR)
    t = np.arange(n) / SR
    x = np.zeros(n)
    for at, g in ((0.0, 1.0), (0.085, 0.55), (0.15, 0.75), (0.26, 0.4)):
        u = np.maximum(t - at, 0)
        b = rng.standard_normal(n) * np.exp(-u * 95) * (t >= at) + 1.3 * np.sin(2 * np.pi * (120 + 60 * np.exp(-u * 50)) * u) * np.exp(-u * 45) * (t >= at)
        x += g * b
    return shape(x, lambda f: high(f, 110) * low(f, 2600, 1)) * np.minimum(1, (t[-1] - t) / 0.05)


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    rec = recording()
    save("engine_low", on(rec, pitch=0.68, tilt=1700, growl=0.62, rec_gain=0.55, drive=1.5, hiss=0.5, target=LOW), -15)
    save("engine_high", on(rec, pitch=1.12, tilt=2600, growl=0.38, rec_gain=0.8, drive=1.2, hiss=0.6, target=HIGH), -15)
    save("engine_off", off(rec, pitch=0.85), -16)
    save("gear_up", gear_up(), -16)
    save("gear_down", gear_down(), -17)
