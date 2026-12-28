"""
Procedural sound effects for the game (no recordings): engine loop, crowd ambience and cheer, circuit PA
(chime + unintelligible announcer with stadium echo), tyre lock-up squeal and the start-light beeps.

Run:  python tools/make_sounds.py      (needs numpy + scipy; writes assets/sounds/*.wav, 22.05 kHz mono)
Loops are built to repeat seamlessly (whole numbers of cycles, noise shaped in the frequency domain).
"""
import os
import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, lfilter

SR = 22050
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "assets", "sounds")
os.makedirs(OUT, exist_ok=True)
rng = np.random.default_rng(7)


def save(name, x, peak=0.9):
    x = np.asarray(x, dtype=np.float64)
    x = x / (np.max(np.abs(x)) + 1e-9) * peak
    wavfile.write(os.path.join(OUT, name + ".wav"), SR, (x * 32767).astype(np.int16))
    print("wrote", name, f"{len(x) / SR:.2f}s")


def t_axis(seconds):
    return np.arange(int(SR * seconds)) / SR


def periodic_noise(seconds, lo, hi, tilt=0.0):
    """Band-limited noise that loops perfectly (random spectrum, inverse FFT)."""
    n = int(SR * seconds)
    f = np.fft.rfftfreq(n, 1 / SR)
    mag = ((f >= lo) & (f <= hi)).astype(float)
    with np.errstate(divide="ignore"):
        mag *= np.where(f > 0, (f / max(lo, 1)) ** (-tilt), 0)
    spec = mag * np.exp(1j * rng.uniform(0, 2 * np.pi, len(f)))
    x = np.fft.irfft(spec, n)
    return x / (np.max(np.abs(x)) + 1e-9)


def bandpass(x, lo, hi, order=2):
    b, a = butter(order, [lo / (SR / 2), hi / (SR / 2)], btype="band")
    return lfilter(b, a, x)


def fade(x, a=0.01, b=0.05):
    n = len(x)
    env = np.ones(n)
    na, nb = int(a * SR), int(b * SR)
    if na: env[:na] = np.linspace(0, 1, na)
    if nb: env[-nb:] = np.linspace(1, 0, nb)
    return x * env


# ---------------------------------------------------------------- engine (loop, pitch-shifted in game)
def engine():
    # V6 turbo-hybrid, kept low and warm (a bright buzz gets tiring fast): a harmonic stack that falls off
    # steeply, every third harmonic a little stronger (V6 firing), a growl from uneven firing (sub-harmonic
    # amplitude modulation), gentle saturation, a breath of low exhaust noise, and everything above ~2.8 kHz
    # rolled off. 1 s loop, every component a whole number of cycles. The game plays it at pitch ~0.7-1.8
    # (f0 here = 120 Hz, so 85-215 Hz at the fundamental).
    t = t_axis(1.0)
    f0 = 120.0
    x = np.zeros_like(t)
    for k in range(1, 22):
        amp = 1.0 / k ** 1.15
        if k % 3 == 0: amp *= 1.45
        x += amp * np.sin(2 * np.pi * f0 * k * t + rng.uniform(0, 2 * np.pi))
    growl = 1 + 0.25 * np.sin(2 * np.pi * (f0 / 3) * t) + 0.12 * np.sin(2 * np.pi * (f0 / 6) * t + 1.0)
    x *= growl
    x = np.tanh(1.1 * x / np.max(np.abs(x)))
    x += 0.07 * periodic_noise(1.0, 120, 1800, tilt=1.0)
    # Roll off the highs in the frequency domain (keeps the loop seamless).
    n = len(x)
    spec = np.fft.rfft(x)
    f = np.fft.rfftfreq(n, 1 / SR)
    spec *= 1 / np.sqrt(1 + (f / 2800.0) ** 4)
    x = np.fft.irfft(spec, n)
    save("engine_loop", x, 0.8)


# ---------------------------------------------------------------- crowd
def crowd_loop():
    # A big crowd from a distance: shaped noise (murmur band) with slow swells, plus a babble of voice-like
    # formant bursts. 8 s loop.
    sec = 8.0
    t = t_axis(sec)
    murmur = periodic_noise(sec, 180, 2600, tilt=0.8)
    swell = 0.75 + 0.15 * np.sin(2 * np.pi * t / sec) + 0.1 * np.sin(2 * np.pi * 3 * t / sec + 2)
    x = murmur * swell
    # Voices: many short pitched grains (wrap around the loop end).
    n = len(t)
    for _ in range(140):
        dur = rng.uniform(0.15, 0.5)
        m = int(dur * SR)
        start = rng.integers(0, n)
        tt = np.arange(m) / SR
        f = rng.uniform(140, 420) * (1 + 0.15 * np.sin(2 * np.pi * rng.uniform(2, 6) * tt))
        g = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.hanning(m) * rng.uniform(0.05, 0.18)
        idx = (start + np.arange(m)) % n
        x[idx] += g
    x = bandpass(np.concatenate([x, x]), 150, 3500)[n:]   # filter as a loop (second pass = steady state)
    save("crowd_loop", x, 0.7)


def crowd_cheer():
    # A roar that swells and fades (overtakes, the start, the chequered flag), with whistles.
    sec = 3.2
    t = t_axis(sec)
    roar = bandpass(rng.standard_normal(len(t)), 200, 3000)
    env = np.clip(t / 0.5, 0, 1) * np.clip((sec - t) / 1.6, 0, 1)
    x = roar * env ** 1.3
    for _ in range(6):
        s = rng.uniform(0.2, 1.8)
        d = rng.uniform(0.3, 0.7)
        m = (t > s) & (t < s + d)
        f = rng.uniform(1800, 2900)
        x[m] += 0.25 * np.sin(2 * np.pi * (f + 400 * np.sin(2 * np.pi * 3 * (t[m] - s))) * t[m]) * np.hanning(m.sum())
    save("crowd_cheer", fade(x, 0.05, 0.4), 0.8)


# ---------------------------------------------------------------- circuit PA
VOWELS = [(730, 1090, 2440), (270, 2290, 3010), (300, 870, 2240), (530, 1840, 2480), (570, 840, 2410), (440, 1020, 2240)]


def resonator(x, f, bw):
    r = np.exp(-np.pi * bw / SR)
    a1, a2 = -2 * r * np.cos(2 * np.pi * f / SR), r * r
    return lfilter([1 - r], [1, a1, a2], x)


def pa_announcement():
    # Ding-dong chime, then an announcer whose words you can't make out: a glottal pulse train through
    # vowel formants changing every syllable, phrase intonation, then the stadium: band-limited like a
    # loudspeaker and repeated by echoes off the stands.
    chime_t = t_axis(1.4)
    chime = np.zeros_like(chime_t)
    for i, f in enumerate([659.3, 523.3, 392.0]):
        s = i * 0.38
        m = chime_t >= s
        tt = chime_t[m] - s
        chime[m] += np.exp(-tt * 3.2) * (np.sin(2 * np.pi * f * tt) + 0.3 * np.sin(2 * np.pi * 2 * f * tt))
    sec = 4.6
    t = t_axis(sec)
    pitch = 125 * (1 + 0.12 * np.sin(2 * np.pi * 0.45 * t) - 0.08 * t / sec)
    phase = np.cumsum(pitch) / SR
    pulses = (np.diff(np.floor(phase), prepend=0) > 0).astype(float)
    voice = np.zeros_like(t)
    syl = 0.13
    nsyl = int(sec / syl)
    for k in range(nsyl):
        a, b = int(k * syl * SR), int((k + 1) * syl * SR)
        seg = pulses[a:b] + 0.02 * rng.standard_normal(b - a)
        f1, f2, f3 = VOWELS[rng.integers(len(VOWELS))]
        y = resonator(seg, f1, 90) + 0.6 * resonator(seg, f2, 120) + 0.3 * resonator(seg, f3, 160)
        gap = rng.random() < 0.15   # short pauses between words
        voice[a:b] = y * np.hanning(b - a) ** 0.5 * (0.15 if gap else 1.0)
    voice = bandpass(voice, 300, 3400, order=3)                 # loudspeaker
    out = np.concatenate([chime * 0.6, np.zeros(int(0.25 * SR)), voice / (np.max(np.abs(voice)) + 1e-9)])
    tail = np.zeros(int(1.2 * SR))
    out = np.concatenate([out, tail])
    wet = np.copy(out)
    for delay, gain in [(0.11, 0.45), (0.23, 0.3), (0.37, 0.2), (0.55, 0.12)]:   # echoes off the stands
        d = int(delay * SR)
        wet[d:] += gain * out[:-d]
    save("pa_announcement", fade(wet, 0.005, 0.6), 0.75)


# ---------------------------------------------------------------- tyres and lights
def lockup():
    # Tyre squeal: a wavering high tone with grit, fading out.
    sec = 1.1
    t = t_axis(sec)
    f = 1250 + 160 * np.sin(2 * np.pi * 7 * t) + 90 * rng.standard_normal(len(t)).cumsum() / np.sqrt(len(t))
    tone = np.sin(2 * np.pi * np.cumsum(f) / SR) + 0.35 * np.sin(2 * np.pi * np.cumsum(2.03 * f) / SR)
    grit = bandpass(rng.standard_normal(len(t)), 1800, 6000)
    x = (tone + 0.5 * grit / np.max(np.abs(grit))) * np.clip(t / 0.04, 0, 1) * np.exp(-t * 2.2)
    save("lockup", fade(x, 0.0, 0.2), 0.8)


def impact():
    # Two cars touching: a dull thump, the crack of carbon fibre and a rattle of bits.
    sec = 0.7
    t = t_axis(sec)
    thump = np.sin(2 * np.pi * np.cumsum(95 * np.exp(-t * 9) + 45) / SR) * np.exp(-t * 14)
    noise = rng.standard_normal(len(t))
    crack = bandpass(noise, 1200, 5200) * np.exp(-t * 38)
    rattle = bandpass(rng.standard_normal(len(t)), 2200, 7000) * (rng.random(len(t)) > 0.985) * np.exp(-t * 7)
    x = thump + 1.1 * crack / np.max(np.abs(crack)) + 0.5 * rattle / (np.max(np.abs(rattle)) + 1e-9)
    save("impact", fade(x, 0.0, 0.1), 0.9)


def light_beep():
    t = t_axis(0.18)
    x = np.sin(2 * np.pi * 880 * t) * np.exp(-t * 8)
    save("light_on", fade(x, 0.003, 0.03), 0.6)


# engine() is no longer used: assets/sounds/engine_loop.wav now comes from a real recording
# (tools/make_engine_from_recording.py). Uncomment to go back to the synthesised engine.
# engine()
crowd_loop()
crowd_cheer()
pa_announcement()
lockup()
impact()
light_beep()
