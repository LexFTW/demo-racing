"""
Menu music, second version: "Leading Line II". Not in the game (too epic); its instruments, hall and master are what
make_menu_music_pieces.py works with. MenuAudio.Track chooses which music plays.

Same key, tempo and idea (G minor, 96 BPM, slow-burning and epic), but played by recorded instruments instead of
synthesised ones, with a theme that is hinted at from the first bar, a proper bridge and an even level throughout.
64 bars, 160 s, stereo:

  0-8    intro     felt piano with the theme's first notes, low strings, a soft pulse
  8-16   build     celli in quavers, a horn answers, far-off drums
  16-24  drive     semiquaver strings, half-time drums, low brass
  24-32  theme     horns and celli
  32-40  bridge    drums out: violins and piano over new harmony, then a swell
  40-56  finale    the theme twice, violins and horns, then trumpets on top with the choir
  56-64  outro     thins back to the piano and the pulse of the intro

Everything is laid on a circle (notes, echoes, reverb and the master run over the end into the start), so the loop has
no seam.

Samples (not in the repo; only the finished music is):
  VSCO 2 Community Edition, Versilian Studios, CC0      https://github.com/sgossner/VSCO-2-CE
  SplendidGrandPiano, AKAI Steinway, public domain      https://github.com/sfzinstruments/SplendidGrandPiano
  MuseScore General soundfont (choir), MIT              apt install musescore-general-soundfont-lossless

Run:  python3 tools/make_menu_music_v2.py <folder with vsco/ and piano/>
      (numpy scipy soundfile mido; fluidsynth; ffmpeg with libvorbis)
"""
import glob
import os
import re
import subprocess
import sys
import numpy as np
import soundfile as sf
from scipy.ndimage import map_coordinates, minimum_filter1d, uniform_filter1d
from scipy.signal import butter, sosfilt

SR = 44100
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LIB = sys.argv[1] if len(sys.argv) > 1 else "/home/claude/musica"
VSCO = os.path.join(LIB, "vsco")
PIANO = os.path.join(LIB, "piano", "Samples")
CHOIR_SF = "/usr/share/sounds/sf3/MuseScore_General_Full.sf3"
rng = np.random.default_rng(96)

BEAT = 60 / 96
BAR = 4 * BEAT
BARS = 64
N = int(round(BARS * BAR * SR))
PC = {"C": 0, "C#": 1, "D": 2, "D#": 3, "E": 4, "F": 5, "F#": 6, "G": 7, "G#": 8, "A": 9, "A#": 10, "B": 11}


def sos(x, f, kind, order=2):
    return sosfilt(butter(order, f, btype=kind, fs=SR, output="sos"), x, axis=0)


def db(x):
    return 10 ** (x / 20)


# ---------------------------------------------------------------- recorded instruments

def resample(x, ratio):
    """x played `ratio` times faster (pitch and time together), cubic."""
    if abs(ratio - 1) < 1e-5: return x
    at = np.arange(int((len(x) - 4) / ratio)) * ratio
    return np.stack([map_coordinates(x[:, c], [at], order=3, mode="nearest") for c in range(2)], 1).astype(np.float32)


def cents_off(x, midi):
    """How far a recorded note is from its name, in cents (harmonic sum over +-60 cents)."""
    a = int(0.15 * SR)
    w = x[a:a + 2 * SR].mean(1)
    if len(w) < SR // 4: return 0.0
    w = w * np.hanning(len(w))
    spec, base = np.abs(np.fft.rfft(w, SR * 8)), 440 * 2 ** ((midi - 69) / 12)
    def score(c):
        f = base * 2 ** (c / 1200)
        return sum(np.sqrt(spec[int(round(f * k * 8)) - 1:int(round(f * k * 8)) + 2].max()) * 0.85 ** k for k in range(1, 9) if f * k < 18000)
    return float(max(range(-60, 61, 3), key=score))


class Sampled:
    """One articulation: nearest recorded note, layer by loudness, round robins; every sample levelled and in tune."""

    def __init__(self, folder, pattern=r"_([A-G]#?)(-?\d)_v(\d)", octave=2, sustained=True, top=1.0):
        self.sustained, self.cache, self.turn, self.top = sustained, {}, 0, top
        self.notes = {}                                                  # midi -> layer -> [file]
        for path in sorted(glob.glob(glob.escape(os.path.join(VSCO, folder)) + "/*.wav")):
            m = re.search(pattern, os.path.basename(path))
            if m: self.notes.setdefault(12 * (int(m[2]) + octave) + PC[m[1]], {}).setdefault(int(m[3]), []).append(path)
        self.raw = {}

    def load(self, path, midi):
        if path not in self.raw:
            x, sr = sf.read(path, dtype="float32", always_2d=True)
            assert sr == SR, path
            if x.shape[1] == 1: x = np.repeat(x, 2, 1)
            m = np.abs(x).max(1)
            on = int(np.argmax(m > m.max() * (0.04 if self.sustained else 0.12)))
            x = x[max(0, on - int(0.004 * SR)):]
            part = x[int(0.5 * SR):int(3 * SR)] if self.sustained else x[:int(0.18 * SR)]
            self.raw[path] = (x / (np.sqrt((part ** 2).mean()) + 1e-6) * 0.1, cents_off(x, midi))
        return self.raw[path]

    def pitched(self, midi, vel, shift=0):
        """`shift`: take the sample of a neighbouring note instead, for a second player who doesn't sound the same."""
        names = sorted(self.notes, key=lambda k: (abs(k - midi), k))
        src = names[min(shift, len(names) - 1)]
        layers = sorted(self.notes[src])
        files = self.notes[src][layers[min(int(vel * self.top * len(layers)), len(layers) - 1)]]
        self.turn += 1
        path = files[self.turn % len(files)]
        key = (path, midi)
        if key not in self.cache:
            x, off = self.load(path, src)
            self.cache[key] = resample(x, 2 ** ((midi - src - off / 100) / 12))
        return self.cache[key]

    def hit(self, midi, vel, length=None):
        x = self.pitched(midi, vel)
        if length is not None:
            n, r = int(length * SR), int(0.09 * SR)
            x = x[:n + r].copy()
            k = min(r, len(x))
            x[-k:] *= np.linspace(1, 0, k)[:, None] ** 1.5
        return x * (0.25 + 0.75 * vel)

    def hold(self, midi, seconds, vel, shape=None, attack=0.08, release=0.5, skip=0.0, shift=0):
        """A held note, looped inside its steady part if it must outlast the recording. shape: levels spread along it."""
        x = self.pitched(midi, vel, shift)[int(skip * SR):]
        n = int((seconds + release) * SR)
        fade = int(0.7 * SR)
        a, z = int(len(x) * 0.25), int(len(x) * 0.80)                    # the steady part
        if len(x) < n and z - a > 2 * fade:
            ramp = np.linspace(0, np.pi / 2, fade)[:, None]
            turn = x[a:z].copy()                                         # one turn of the loop, its end faded into its start
            turn[:fade] = x[a:a + fade] * np.sin(ramp) + x[z - fade:z] * np.cos(ramp)
            turn = turn[:-fade]
            x = np.concatenate([x[:z - fade]] + [turn] * (1 + n // len(turn)))
        x = x[:n].copy()
        n = len(x)
        e = np.ones(n)
        k = min(int(attack * SR), n)
        e[:k] = np.sin(np.linspace(0, np.pi / 2, k)) ** 1.3
        k = min(int(release * SR), n)
        e[-k:] *= np.cos(np.linspace(0, np.pi / 2, k)) ** 1.5
        if shape: e *= np.interp(np.linspace(0, 1, n), np.linspace(0, 1, len(shape)), shape)
        return x * e[:, None] * (0.3 + 0.7 * vel)


class Piano:
    """The Steinway's quiet layers, closed down a little so it sounds like felt."""

    def __init__(self):
        self.files, self.cache = {}, {}
        for p in glob.glob(PIANO + "/PP *.flac"):
            m = re.match(r"PP ([A-G]#?)(-?\d)", os.path.basename(p))
            self.files[12 * (int(m[2]) + 2) + PC[m[1]]] = p

    def note(self, midi, vel, seconds=4.0):
        src = min(self.files, key=lambda k: abs(k - midi))
        if (midi,) not in self.cache:
            x, sr = sf.read(self.files[src], dtype="float32", always_2d=True)
            if x.shape[1] == 1: x = np.repeat(x, 2, 1)
            m = np.abs(x).max(1)
            x = x[max(0, int(np.argmax(m > m.max() * 0.05)) - 100):][: 8 * sr]
            x = x / (np.sqrt((x[: sr // 2] ** 2).mean()) + 1e-6) * 0.1
            x = resample(x, sr / SR * 2 ** ((midi - src - cents_off(x, src) / 100) / 12))
            self.cache[(midi,)] = sos(x, 2600, "low", 1)
        x = self.cache[(midi,)][: int((seconds + 0.6) * SR)].copy()
        k = int(0.6 * SR)
        x[-k:] *= np.linspace(1, 0, k)[:, None] ** 2
        return x * (0.15 + 0.85 * vel)


def one_shot(path, length=None, gain=1.0):
    x, sr = sf.read(os.path.join(VSCO, path), dtype="float32", always_2d=True)
    if x.shape[1] == 1: x = np.repeat(x, 2, 1)
    if sr != SR: x = resample(x, sr / SR)
    m = np.abs(x).max(1)
    x = x[max(0, int(np.argmax(m > m.max() * 0.08)) - 60):]
    x = x / (np.abs(x).max() + 1e-9) * gain
    if length:
        x = x[: int(length * SR)].copy()
        k = min(len(x), int(0.25 * SR))
        x[-k:] *= np.linspace(1, 0, k)[:, None] ** 2
    return x


# ---------------------------------------------------------------- the electronic side

def mono(x):
    return np.stack([x, x], 1)


def saw(f, t, ph=0.0, top=24):
    x = np.zeros_like(t)
    for k in range(1, top + 1):
        if f * k > 15000: break
        x += np.sin(2 * np.pi * f * k * t + ph * k) / k
    return x * 0.6


def pulse_bass(midi, vel, cutoff, seconds):
    """A round sub with some harmonics on top, so it is heard on a phone's speaker too."""
    n = int((seconds + 0.05) * SR)
    t = np.arange(n) / SR
    f = 440 * 2 ** ((midi - 69) / 12)
    x = np.sin(2 * np.pi * f * t) * 0.8
    top = saw(f * 2, t, 0.3) * 0.5 + saw(f * 2 * 1.004, t, 1.7) * 0.5
    x = np.tanh((x + sos(top, cutoff, "low") * 0.8) * 1.2)
    e = np.minimum(1, t / 0.006) * (0.55 + 0.45 * np.exp(-t * 9)) * np.clip((seconds + 0.05 - t) / 0.05, 0, 1)
    return mono(x * e * vel)


_pluck = {}


def pluck(midi, cutoff):
    key = (midi, int(cutoff))
    if key not in _pluck:
        n = int(0.5 * SR)
        t = np.arange(n) / SR
        f = 440 * 2 ** ((midi - 69) / 12)
        bright = np.exp(-t * 22)
        x = saw(f, t, 0.5, 12) + saw(f * 1.006, t, 2.1, 12)
        x = sos(x, cutoff, "low") * bright + sos(x, cutoff * 0.35, "low") * (1 - bright)
        _pluck[key] = mono(x * np.exp(-t * 9) * np.minimum(1, t / 0.003))
    return _pluck[key]


def kick():
    t = np.arange(int(0.55 * SR)) / SR
    f = 47 + 110 * np.exp(-t * 38)
    x = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * 6.5)
    click = sos(rng.standard_normal(len(t)), [1800, 6000], "band") * np.exp(-t * 180) * 0.25
    return mono(np.tanh((x + click) * 1.7))


def clap():
    t = np.arange(int(0.5 * SR)) / SR
    e = sum(np.exp(-np.clip(t - d, 0, None) * (160 if d < 0.03 else 14)) * (t >= d) for d in (0, 0.011, 0.022, 0.031))
    l, r = (sos(rng.standard_normal(len(t)), [900, 5200], "band") * e for _ in range(2))
    return np.stack([l, r], 1) * 0.5


def shaker():
    t = np.arange(int(0.09 * SR)) / SR
    return mono(sos(rng.standard_normal(len(t)), [5500, 12000], "band") * np.sin(np.pi * np.clip(t / 0.09, 0, 1)) ** 2)


def riser(seconds):
    t = np.arange(int(seconds * SR)) / SR
    u = t / seconds
    out = []
    for _ in range(2):
        x = rng.standard_normal(len(t))
        out.append(sos(x, [300, 1200], "band") * (1 - u) + sos(x, [1500, 7000], "band") * u)
    return np.stack(out, 1) * (u ** 2.5)[:, None]


# ---------------------------------------------------------------- the circle everything is laid on

class Bus:
    def __init__(self):
        self.x = np.zeros((N, 2), np.float32)

    def add(self, x, start, gain=1.0, pan=0.0, width=1.0, loose=0.0):
        """start in seconds; pan -1..1; width 0 mono .. 1 as recorded; loose: how far off the beat a player may be, s."""
        i = int(round((start + (rng.normal(0, loose) if loose else 0)) * SR)) % N
        mid, side = x.mean(1), (x[:, 0] - x[:, 1]) / 2 * width
        a = (pan + 1) * np.pi / 4
        y = np.stack([mid * np.cos(a) * 1.414 + side, mid * np.sin(a) * 1.414 - side], 1) * gain
        while len(y):
            k = min(len(y), N - i)
            self.x[i:i + k] += y[:k]
            y, i = y[k:], 0


def round_filter(x, f, kind, order=2):
    """A filter that has already been running when the loop starts."""
    k = 4 * SR
    return sos(np.concatenate([x[-k:], x]), f, kind, order)[k:]


def hall(send, seconds_low, seconds_high, pre, seed):
    """A concert hall: a few early reflections, then a tail whose treble dies first. Circular, so it wraps round."""
    r = np.random.default_rng(seed)
    n = int(seconds_low * 1.3 * SR)
    t = np.arange(n) / SR
    out = np.zeros((N, 2), np.float32)
    for c in range(2):
        ir = np.zeros(n)
        bands = [(60, 250, seconds_low), (250, 1000, seconds_low * 0.92), (1000, 3500, (seconds_low + seconds_high) / 2), (3500, 9000, seconds_high)]
        for lo, hi, rt in bands:
            ir += sos(r.standard_normal(n), [lo, hi], "band") * np.exp(-6.9 * t / rt) * (1 - np.exp(-t / 0.018))
        for _ in range(9):
            at = int(r.uniform(0.008, 0.075) * SR)
            ir[at] += r.choice((-1, 1)) * 2.2 * np.exp(-at / SR * 14)
        ir = np.concatenate([np.zeros(int(pre * SR)), ir])
        ir /= np.sqrt((ir ** 2).sum())
        out[:, c] = np.fft.irfft(np.fft.rfft(send[:, c]) * np.fft.rfft(ir, N), N)
    return out


# ---------------------------------------------------------------- the score

#         bass, strings (low to high), brass triad
CHORDS = {
    "Gm":   (43, [50, 55, 58, 62], [43, 50, 58]),
    "Gm9":  (43, [50, 57, 58, 62], [43, 50, 58]),
    "Eb":   (39, [51, 55, 58, 63], [39, 46, 55]),
    "EbM7": (39, [50, 55, 58, 63], [39, 46, 55]),
    "Bb":   (46, [53, 58, 62, 65], [46, 53, 62]),
    "Bb/D": (38, [53, 58, 62, 65], [38, 46, 53]),
    "F":    (41, [53, 57, 60, 65], [41, 48, 57]),
    "F/A":  (45, [53, 57, 60, 65], [45, 48, 53]),
    "Cm":   (36, [51, 55, 60, 63], [36, 43, 51]),
    "Cm7":  (36, [51, 55, 58, 63], [36, 43, 51]),
    "Dsus": (38, [50, 55, 57, 62], [38, 45, 55]),
    "D":    (38, [50, 54, 57, 62], [38, 45, 54]),
}
CALM = ["Gm9", "Gm9", "EbM7", "EbM7", "Bb", "Bb/D", "F", "F"]
DRIVE = ["Gm", "Gm", "Eb", "Eb", "Bb", "Bb/D", "Cm7", "F"]
THEME_CH = ["Gm", "Eb", "Bb", "F/A", "Gm", "Eb", "Cm", ("Dsus", "D")]
BRIDGE = ["Eb", "F", "Gm", "Bb/D", "Eb", "F", "Cm7", ("Dsus", "D")]
HOME = ["Gm", "Eb", "Bb", "F/A", "Gm", "Eb", "Cm7", "F"]
FORM = CALM + CALM[:4] + ["Bb", "Bb/D", "Cm7", "F"] + DRIVE + THEME_CH + BRIDGE + THEME_CH + HOME + CALM
assert len(FORM) == BARS

# (bar, beat, beats, note). The leap of a fifth it opens with is what the piano plays alone in the intro.
THEME = [(0, 0, 2, 67), (0, 2, 2, 74), (1, 0, 1.5, 75), (1, 1.5, .5, 74), (1, 2, 2, 70), (2, 0, 1.5, 74), (2, 1.5, .5, 72), (2, 2, 1, 70), (2, 3, 1, 65),
         (3, 0, 3, 69), (3, 3, 1, 70), (4, 0, 2, 67), (4, 2, 2, 74), (5, 0, 1.5, 79), (5, 1.5, .5, 77), (5, 2, 2, 75),
         (6, 0, 1, 75), (6, 1, 1, 74), (6, 2, 1, 72), (6, 3, 1, 70), (7, 0, 2, 67), (7, 2, 2, 66)]
THEME_2 = [(0, 0, 2, 67), (0, 2, 2, 74), (1, 0, 1.5, 75), (1, 1.5, .5, 74), (1, 2, 2, 70), (2, 0, 1.5, 77), (2, 1.5, .5, 75), (2, 2, 1, 74), (2, 3, 1, 70),
           (3, 0, 3, 72), (3, 3, 1, 74), (4, 0, 2, 74), (4, 2, 2, 79), (5, 0, 1.5, 82), (5, 1.5, .5, 81), (5, 2, 2, 79),
           (6, 0, 1, 79), (6, 1, 1, 77), (6, 2, 1, 75), (6, 3, 1, 74), (7, 0, 3, 72), (7, 3, 1, 69)]
SONG = [(0, 0, 3, 70), (0, 3, 1, 72), (1, 0, 2, 72), (1, 2, 2, 69), (2, 0, 3, 74), (2, 3, 1, 70), (3, 0, 4, 77),
        (4, 0, 2, 79), (4, 2, 1, 77), (4, 3, 1, 75), (5, 0, 2, 77), (5, 2, 2, 72), (6, 0, 3, 75), (6, 3, 1, 74), (7, 0, 2, 74), (7, 2, 2, 72)]
ANSWER = [(3, 2, 2, 62), (4, 0, 3, 65), (4, 3, 1, 62), (5, 0, 4, 58), (6, 0, 2, 60), (6, 2, 2, 63), (7, 0, 4, 60)]


def chord(bar, beat=0):
    c = FORM[bar % BARS]
    return CHORDS[c if isinstance(c, str) else c[0 if beat < 2 else 1]]


def spans():
    """Chords as (start beat, beats, name), a chord held over bars being one span."""
    flat = []
    for b, c in enumerate(FORM):
        for k, name in enumerate([c] if isinstance(c, str) else c):
            beats = 4 if isinstance(c, str) else 2
            if flat and flat[-1][2] == name and b % 8: flat[-1][1] += beats
            else: flat.append([b * 4 + k * 2, beats, name])
    return flat


def choir_stem(path="/tmp/mm2_choir"):
    """The choir, by the soundfont: written as MIDI, played dry, two turns of the loop, the second one kept."""
    import mido
    mid = mido.MidiFile(ticks_per_beat=480)
    track = mido.MidiTrack(); mid.tracks.append(track)
    track.append(mido.MetaMessage("set_tempo", tempo=mido.bpm2tempo(96)))
    track.append(mido.Message("program_change", program=52))
    ev = []
    for turn in (0, 1):
        for start, beats, name in spans():
            bar = start / 4
            loud = 52 if 24 <= bar < 32 else 60 if 36 <= bar < 40 else 74 if 40 <= bar < 48 else 92 if 48 <= bar < 56 else 0
            if not loud: continue
            for note in CHORDS[name][1][1:] + ([CHORDS[name][1][1] + 12] if bar >= 48 else []):
                ev += [(turn * BARS * 4 + start, 1, note, loud), (turn * BARS * 4 + start + beats * 0.985, 0, note, 0)]
    ev.append((2 * BARS * 4 + 8, 0, 60, 0))
    now = 0
    for at, on, note, vel in sorted(ev):
        tick = int(at * 480)
        track.append(mido.Message("note_on" if on else "note_off", note=note, velocity=vel, time=tick - now)); now = tick
    mid.save(path + ".mid")
    subprocess.run(["fluidsynth", "-ni", "-q", "-R", "0", "-C", "0", "-g", "0.6", "-r", str(SR), "-F", path + ".wav", CHOIR_SF, path + ".mid"], check=True,
                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    x, _ = sf.read(path + ".wav", dtype="float32", always_2d=True)
    return x[N:2 * N]


def compose():
    b = {k: Bus() for k in "piano low high tune ost horns brass trumpets drums perc metal bass arp fx".split()}
    duck = np.ones(N)
    vln = Sampled("Strings/Violin Section/susVib")
    vla = Sampled("Strings/Viola Section/susvib")
    vc = Sampled("Strings/Cello Section/susvib")
    cb = Sampled("Strings/Solo Contrabass/SusVib")
    vc_s = Sampled("Strings/Cello Section/spic", r"_([A-G]#?)(-?\d)_v(\d)", sustained=False)
    vla_s = Sampled("Strings/Viola Section/spic", sustained=False)
    vln_s = Sampled("Strings/Violin Section/Spic", sustained=False)
    horn = Sampled("Brass/F Horn/sus")
    tbn = Sampled("Brass/Tenor Trombone/sus")
    tuba = Sampled("Brass/Tuba/sus")
    tpt = Sampled("Brass/Trumpet/sus")
    for name, inst in dict(vln=vln, vla=vla, vc=vc, cb=cb, vc_s=vc_s, vla_s=vla_s, vln_s=vln_s, horn=horn, tbn=tbn, tuba=tuba, tpt=tpt).items():
        assert inst.notes, name
        print(f"{name}: {min(inst.notes)}-{max(inst.notes)}, {len(inst.notes)} notes")
    piano = Piano()
    at = lambda bar, beat=0.0: (bar * 4 + beat) * BEAT

    def line(bus, inst, notes, bar0, vel, gain, pan=0.0, up=0, players=1, attack=0.07, width=1.0, arch=True):
        """A melody, legato: each note runs a little into the next, and starts inside the sample's own attack."""
        for k, (bar, beat, beats, note) in enumerate(notes):
            first = k == 0
            v = vel * (1.0 if beat in (0, 2) else 0.9)
            shape = [0.82, 1.0, 1.0, 0.86] if arch and beats >= 1.5 else None
            for p in range(players):
                x = inst.hold(note + up, beats * BEAT + 0.05, v, shape, attack if first else attack * 0.8, 0.22 if beats < 2 else 0.35, 0 if first else 0.05, shift=p % 3)
                bus.add(x, at(bar0 + bar, beat) - 0.03 + (p * 0.011 if p else 0), gain / players ** 0.6, pan + (p - (players - 1) / 2) * 0.16, width, 0.006)

    # ---- piano: broken chords in quavers, the theme's fifth above them
    def piano_bar(bar, vel, top=True):
        bass, v, _ = chord(bar)
        low = bass if bass >= 38 else bass + 12
        pat = [low, v[0] if v[0] - low > 4 else v[1], v[1], v[2], v[3], v[2], v[1], v[2]]
        for k, note in enumerate(pat):
            b["piano"].add(piano.note(note, vel * (1.0 if k == 0 else 0.62 + 0.1 * (k == 4)), 2.6), at(bar, k / 2), 1.0, -0.15 + (note - 55) * 0.012, 0.8, 0.007)

    for bar in list(range(0, 16)) + list(range(32, 40)) + list(range(56, 64)):
        piano_bar(bar, 0.50 if bar < 8 else 0.42 if bar < 16 else 0.55 if bar < 40 else 0.5)
    for start in (0, 56):                                                    # G - D, and what follows, in octaves
        for bar, beat, note in [(0, 2, 67), (1, 0, 74), (2, 2, 75), (2, 3.5, 74), (3, 0, 70), (4, 2, 74), (4, 3.5, 72), (5, 0, 70), (6, 2, 72), (7, 0, 69)]:
            for o, v in ((0, 0.72), (12, 0.45)):
                b["piano"].add(piano.note(note + o, v, 3.5), at(start + bar, beat), 1.0, 0.12, 0.8, 0.006)
    for bar, beat, beats, note in SONG:
        b["piano"].add(piano.note(note + 12, 0.6, 3), at(32 + bar, beat), 1.0, 0.15, 0.8, 0.006)

    # ---- held strings, chord by chord, each voice overlapping the next chord
    for start, beats, name in spans():
        bar, sec = start / 4, beats * BEAT
        bass, v, tri = CHORDS[name]
        level = (0.42 if bar < 8 else 0.50 if bar < 16 else 0.62 if bar < 24 else 0.60 if bar < 32 else 0.50 if bar < 36 else 0.64 if bar < 40 else 0.85 if bar < 56
                 else 0.62 if bar < 58 else 0.46)
        shape = [0.75, 1.0, 0.95, 0.8] if bar < 16 or bar >= 56 or 32 <= bar < 40 else [0.9, 1.0, 0.95, 0.9]
        slow = 0.55 if bar < 16 or bar >= 32 and bar < 40 or bar >= 56 else 0.22
        for k, note in enumerate(v):
            inst = vc if k == 0 else vla if k < 3 else vln
            b["low" if k < 2 else "high"].add(inst.hold(note, sec + 0.15, level, shape, slow, 0.7), start * BEAT - slow * 0.35, 0.8, (0.4, 0.2, 0.1, -0.35)[k], 1.0, 0.01)
        if 40 <= bar < 56:                                                   # the finale opens upwards
            b["high"].add(vln.hold(v[2] + 12, sec + 0.15, level, shape, slow, 0.7), start * BEAT - 0.08, 0.6, -0.45, 1.0, 0.01)
        b["low"].add(cb.hold(bass if bass < 46 else bass - 12, sec + 0.1, level, shape, slow, 0.6), start * BEAT - slow * 0.3, 0.9, 0.3, 0.7, 0.01)
        # low brass: on the big sections
        if 16 <= bar < 32 or 40 <= bar < 56:
            big = bar >= 40
            sh = [0.55, 0.9, 1.0, 0.8] if not big else [1.0, 0.85, 0.9, 0.8]
            vel = 0.45 if bar < 24 else 0.40 if bar < 32 else 0.85 if bar >= 48 else 0.72
            for k, note in enumerate(tri):
                for p in range(2):
                    b["brass"].add((tuba if k == 0 else tbn).hold(note, sec * 0.97, vel, sh, 0.05 if big else 0.25, 0.3, shift=p), start * BEAT, 0.55, (0.35, 0.25, 0.1)[k] + p * 0.1, 0.8, 0.008)

    # ---- the moving strings
    accents = {0: 1.0, 3: 0.82, 6: 0.9, 8: 0.85, 10: 0.8, 12: 0.9, 14: 0.78}
    for bar in range(8, 58):
        if 32 <= bar < 38: continue
        full = 16 <= bar < 32 or 40 <= bar < 56
        for s in range(16):
            if not full and s % 2: continue
            bass, v, tri = chord(bar, s / 4)
            r = bass if bass >= 41 else bass + 12
            third = next(x for x in v if (x - r) % 12 in (3, 4)) if any((x - r) % 12 in (3, 4) for x in v) else v[1]
            fifth, octave = next((x for x in range(r + 3, r + 12) if any((x - y) % 12 == 0 for y in v) and x - r >= 5), r + 7), r + 12
            while third < octave: third += 12
            tune = [r, r, fifth, r, octave, r, fifth, r, r, fifth, octave, fifth, third, octave, fifth, r]
            vel = accents.get(s, 0.5)
            amount = (0.40 + 0.03 * (bar - 8)) if bar < 16 else 0.72 if bar < 24 else 0.55 if bar < 32 else 0.45 + 0.1 * (bar - 38) if bar < 40 else 0.85 if bar < 56 else 0.6 - 0.2 * (bar - 56)
            t = at(bar, s / 4)
            b["ost"].add(vc_s.hit(tune[s], vel * amount, 0.30), t, 1.0, 0.35, 0.9, 0.005)
            if full and (s % 2 == 0 or bar >= 40): b["ost"].add(vla_s.hit(tune[s] + 12, vel * amount * 0.9, 0.26), t, 0.75, 0.1, 0.9, 0.006)
            if (20 <= bar < 24 or bar >= 40) and full and s in accents:
                for note in (v[1] + 12, v[3] + 12 if bar >= 48 else v[2] + 12):
                    b["ost"].add(vln_s.hit(note, vel * amount * 0.8, 0.24), t, 0.5, -0.4, 0.9, 0.006)

    # ---- the tune
    line(b["horns"], horn, ANSWER, 8, 0.45, 0.85, -0.25, 0, 2, 0.15)
    line(b["horns"], horn, [(b_, t_, l_, n_ - 12) for b_, t_, l_, n_ in THEME], 24, 0.70, 1.0, -0.25, 0, 4)
    line(b["tune"], vc, [(b_, t_, l_, n_ - 12) for b_, t_, l_, n_ in THEME], 24, 0.75, 1.0, 0.3)
    line(b["tune"], vln, SONG, 32, 0.45, 1.1, -0.3, 0, 1, 0.18)
    line(b["tune"], vc, [(b_, t_, l_, n_ - 12) for b_, t_, l_, n_ in SONG], 36, 0.5, 0.7, 0.3)
    for bar0, tune, v in ((40, THEME, 0.85), (48, THEME_2, 0.95)):
        line(b["tune"], vln, tune, bar0, v, 1.35, -0.35)
        line(b["tune"], vln, tune, bar0, v, 0.75, -0.2, 12)
        line(b["horns"], horn, [(b_, t_, l_, n_ - 12) for b_, t_, l_, n_ in tune], bar0, v, 1.15, -0.2, 0, 4)
    line(b["trumpets"], tpt, THEME_2, 48, 0.8, 1.0, 0.15, 0, 2, 0.05)
    line(b["horns"], horn, [(0, 0, 4, 62), (1, 0, 4, 62), (2, 0, 4, 63), (3, 0, 4, 58)], 56, 0.35, 0.7, -0.25, 0, 2, 0.3)

    # ---- drums: half-time, recorded big drums with an electronic kick and clap under them
    K, C, S = kick(), clap(), shaker()
    D = "VSCO 1 Percussion/drums/"
    big = [one_shot(D + f"bass/bdrum_{f}.wav", 3.0) for f in ("fff_1", "fff_2", "ff_1")]
    far = [one_shot(D + f"bass/bdrum_{f}.wav", 3.0) for f in ("mp_1", "mp_2")]
    taiko = [one_shot(D + f"other/ethnic/giant/mallet/EthnicLargeMallet_hit_{f}.wav", 2.5) for f in ("ff_1", "ff_2", "f_1", "mf_1")]
    tenor = [one_shot(D + f"tenor/tenor_lower/tenor_{f}.wav", 1.2) for f in ("fff_1", "fff_2", "ff_1", "ff_2", "f_1", "f_2")]
    soft = [one_shot(D + f"tenor/tenor_lower/tenor_{f}.wav", 1.2) for f in ("mf_1", "mf_2", "mf_3", "mp_1")]
    snare = [one_shot(p, 0.9) for p in sorted(os.path.relpath(q, VSCO) for q in glob.glob(VSCO + "/VSCO 1 Percussion/drums/snare/drum1/*")) if re.search(r"_ff?f?_\d", p)][:4]
    print("snares", len(snare))
    swell = one_shot("VSCO 1 Percussion/varMetal/Cymbals/susp/susp_hit_softmall_roll2_cresc.wav")
    crash = one_shot("VSCO 1 Percussion/varMetal/Cymbals/susp/susp_hit_softmall_ff.wav", 6.0)
    top_of_swell = np.argmax(uniform_filter1d(np.abs(swell).max(1), SR // 10)) / SR

    def ducked(t, depth):
        n = int(0.34 * SR)
        g = 1 - depth * np.exp(-np.arange(n) / SR * 11)
        i = (int(t * SR) + np.arange(n)) % N
        duck[i] = np.minimum(duck[i], g)

    pick = lambda xs: xs[rng.integers(len(xs))]
    for bar in range(BARS):
        t = lambda beat: at(bar, beat)
        if 8 <= bar < 16:
            b["perc"].add(pick(far), t(0), 0.55, 0, 0.7, 0.004)
            if bar >= 12:
                for beat, v in ((2.5, 0.35), (2.75, 0.3), (3, 0.45)): b["perc"].add(pick(soft), t(beat), v, -0.3, 0.8, 0.005)
        if 16 <= bar < 32 or 40 <= bar < 56:
            hot, last = bar >= 40, bar % 8 == 7
            lean = 24 <= bar < 32                                            # under the first theme the drums step back
            for beat in ((0, 2.5) if not hot else (0, 1.5, 2.5) if bar % 2 == 0 else (0, 2.5, 3.5)):
                b["drums"].add(K, t(beat), 0.9 if beat == 0 else 0.7); ducked(t(beat), 0.32 if beat == 0 else 0.2)
            b["drums"].add(C, t(2), 0.55 if not hot else 0.75)
            b["perc"].add(pick(snare), t(2), 0.5 if not hot else 0.75, 0.05, 0.7, 0.003)
            b["perc"].add(pick(big) if not lean else pick(far), t(0), 0.9 if hot else 0.7, 0, 0.7, 0.003)
            pattern = [(0, 0.8), (0.75, 0.5), (1.5, 0.6), (2.25, 0.4), (2.5, 0.6), (3.25, 0.5), (3.5, 0.45)]
            if last: pattern = [(0, 0.8), (0.75, 0.5), (1.5, 0.6)] + [(2 + k / 4, 0.45 + 0.07 * k) for k in range(8)]
            for beat, v in pattern:
                if lean and not last and beat % 1.5: continue
                b["perc"].add(pick(taiko if beat % 2 == 0 else tenor if hot or last else soft), t(beat), v * (0.95 if hot else 0.7), -0.35 + 0.7 * ((beat * 4) % 3) / 2, 0.8, 0.005)
            for k in range(16):
                b["drums"].add(S, t(k / 4), (0.48 if k % 4 == 2 else 0.29 if k % 2 == 0 else 0.16) * (1.0 if hot else 0.7) * rng.uniform(0.85, 1.1), 0.35, 1, 0.003)
        if bar in (16, 24, 40, 48, 56): b["metal"].add(crash, t(0), 0.55 if bar in (16, 24, 56) else 0.85, 0.15, 1)
        if bar in (16, 40, 48): b["perc"].add(one_shot("VSCO 1 Percussion/varMetal/Gong/" + GONG, 6.0) if GONG else big[0], t(0), 0.35)
    for bar in (16, 24, 40, 48):
        b["metal"].add(swell, (at(bar) - top_of_swell) % (N / SR), 0.45 if bar < 40 else 0.7, -0.1, 1)
    roll = [(38 + k / 32, k) for k in range(64)]                             # into the finale
    for bar, k in roll:
        b["perc"].add(pick(soft if k < 32 else tenor), at(bar), 0.10 + 0.5 * (k / 64) ** 1.6, -0.2 + 0.4 * (k % 2), 0.8, 0.003)
    b["fx"].add(riser(2 * BAR), at(38), 0.5)
    b["fx"].add(riser(BAR), at(15), 0.3)

    # ---- timpani at the turns
    timps = {}
    for p in sorted(glob.glob(VSCO + "/Percussion/Timpani/Timpani*_Hit_v3_rr1_Sum.wav")):
        x = one_shot(os.path.relpath(p, VSCO), 3.5)
        timps[timp_pitch(x)] = x
    print("timpani", sorted(round(k, 1) for k in timps))
    def timp(note, when, gain):
        src = min(timps, key=lambda k: abs(k - note))
        b["perc"].add(resample(timps[src], 2 ** ((note - src) / 12)), when, gain, 0.1, 0.7, 0.003)
    for bar in range(40, 56):
        root = chord(bar)[0]
        timp(root if root >= 41 else root + 12 if root < 38 else root, at(bar), 0.5)
    for k in range(8): timp(38, at(39, 2 + k / 4), 0.16 + 0.05 * k)
    for bar in (16, 24, 56): timp(43, at(bar), 0.5)

    # ---- the pulse, the thread that never stops
    for bar in range(BARS):
        calm = bar < 8 or 32 <= bar < 38 or bar >= 58
        for e in range(8):
            bass = chord(bar, e / 2)[0]
            note = bass - 12 if bass > 40 else bass
            loud = 1.0 if e in (0, 3, 6) else 0.68
            cut = 260 if calm else 420 + 40 * max(0, min(bar, 16) - 8) if bar < 40 else 1000 if bar < 56 else 500
            b["bass"].add(pulse_bass(note, loud * (0.62 if calm else 0.85 if bar < 16 else 1.0), cut, BEAT / 2 * 0.86), at(bar, e / 2), 1.0)
    # ---- a glassy sequence over the top, with a dotted echo
    for bar in list(range(12, 32)) + list(range(36, 58)):
        v = chord(bar)[1]
        notes = [v[1] + 12, v[2] + 12, v[3] + 12, v[1] + 24, v[3] + 12, v[2] + 12]
        cut = 900 + 130 * (bar - 12) if bar < 24 else 1700 if bar < 32 else 900 + 350 * (bar - 36) if bar < 40 else 3200 if bar < 56 else 1400
        amount = 0.5 if bar < 16 else 0.8 if bar < 24 else 0.55 if bar < 32 else 0.5 if bar < 40 else 0.9 if bar < 56 else 0.5
        for s in range(16):
            x = pluck(notes[(bar * 16 + s) % 6], cut) * amount * (1.0 if s % 4 == 0 else 0.7)
            for echo, (delay, g) in enumerate(((0, 1), (0.75, 0.38), (1.5, 0.16))):
                b["arp"].add(x, at(bar, s / 4 + delay), g, (0.5, -0.6, 0.6)[echo])
    return {k: v.x for k, v in b.items()}, duck


def timp_pitch(x):
    w = x[int(0.1 * SR):int(1.6 * SR)].mean(1)
    w = w * np.hanning(len(w))
    spec = np.abs(np.fft.rfft(w, SR * 8))
    lo, hi = 65 * 8, 200 * 8
    return 69 + 12 * np.log2((lo + np.argmax(spec[lo:hi])) / 8 / 440)


_g = sorted(glob.glob(VSCO + "/VSCO 1 Percussion/varMetal/Gong/*.wav"))
GONG = next((os.path.basename(g) for g in _g if g.endswith("hit_f.wav")), None)

# ---------------------------------------------------------------- the mix

#            level (dB, over the bars where it plays), reverb send (dB), highpass Hz, ducked by the kick
MIX = {
    "piano":    (-23.0, -9, 90, 0),   "low":   (-25.0, -10, 45, 1),  "high": (-24.5, -7, 170, 1), "tune":  (-20.0, -6, 180, 0),   "ost":   (-23.5, -11, 95, 0.6),
    "horns":    (-20.5, -5, 90, 0),   "brass": (-25.0, -8, 50, 0.6), "trumpets": (-24.0, -6, 180, 0), "choir": (-26.5, -5, 180, 0.6),
    "drums":    (-24.5, -20, 30, 0),  "perc":  (-23.0, -10, 32, 0),  "metal": (-26.5, -10, 300, 0), "bass":  (-22.5, -40, 32, 1),
    "arp":      (-31.0, -9, 300, 0.6), "fx":   (-29.0, -8, 200, 0),
}


def active_level(x):
    """RMS in dB over the bars where a bus is playing."""
    beat = N // (BARS * 4)
    m = (x[: beat * BARS * 4].reshape(BARS * 4, beat, 2) ** 2).mean((1, 2))
    m = m[m > m.max() * 0.01]
    return 10 * np.log10(m.mean() + 1e-12)


def master(mix):
    """Glue, then a ceiling. Run over three turns and the middle one kept, so the gain has no step at the loop."""
    x = np.concatenate([mix[-10 * SR:], mix, mix[:10 * SR]])
    side = sos(x.mean(1), 110, "high")
    power = np.sqrt(uniform_filter1d(side ** 2, int(0.30 * SR))) + 1e-6
    slow = np.sqrt(uniform_filter1d(side ** 2, int(6.0 * SR))) + 1e-6
    level, drift = 20 * np.log10(power), 20 * np.log10(slow)
    ref = np.percentile(drift, 90)
    gain = -np.clip(level - (ref - 3), 0, None) * 0.30 + np.clip(ref - drift, 0, 12) * 0.34           # the loud eased, the quiet lifted
    gain = uniform_filter1d(gain, int(0.25 * SR))
    x = x * db(gain)[:, None]
    return x


def limit(x, drive, ceiling=db(-1.6)):
    x = x * drive
    peak = np.abs(x).max(1)
    g = np.minimum(1, ceiling / np.maximum(peak, 1e-9))
    look = int(0.006 * SR)
    g = minimum_filter1d(g, 2 * look + 1)
    g = uniform_filter1d(g, look)
    g = np.minimum(g, uniform_filter1d(minimum_filter1d(g, int(0.08 * SR)), int(0.08 * SR)) * 0.5 + g * 0.5)
    return x * g[:, None]


def loudness(x):
    """Integrated loudness, LUFS (BS.1770, gated), and the short-term curve."""
    y = sosfilt([[1.53512485958697, -2.69169618940638, 1.19839281085285, 1, -1.69065929318241, 0.73248077421585]], x, axis=0)
    y = sosfilt([[1, -2, 1, 1, -1.99004745483398, 0.99007225036621]], y, axis=0)
    hop, size = int(0.1 * SR), int(0.4 * SR)
    c = np.concatenate([[0], np.cumsum((y ** 2).sum(1))])
    m = np.array([(c[i + size] - c[i]) / size for i in range(0, len(y) - size, hop)])
    l = -0.691 + 10 * np.log10(m + 1e-12)
    g = m[l > -70]
    g = g[-0.691 + 10 * np.log10(g) > -0.691 + 10 * np.log10(g.mean()) - 10]
    return -0.691 + 10 * np.log10(g.mean())


def main():
    parts, duck = compose()
    parts["choir"] = choir_stem()
    dry, send = np.zeros((N, 2)), np.zeros((N, 2))
    for name, x in parts.items():
        level, wet, low, ducks = MIX[name]
        x = round_filter(x, low, "high")
        if name == "choir": x = round_filter(x, 7000, "low")
        if name == "high": x = x + round_filter(x, 7000, "high", 1) * -0.25
        x = x * db(level - active_level(x))
        if ducks: x = x * (1 - (1 - duck) * ducks)[:, None]
        if os.environ.get("STEMS"): sf.write(f"/tmp/mm2_{name}.wav", x, SR)
        dry += x
        send += x * db(wet)
    wet = hall(round_filter(send, 160, "high"), 2.7, 1.1, 0.024, 7)
    mix = round_filter(dry + wet, 28, "high")
    # tone: a little out of the boxy low mids, a little air
    mix = mix - 0.16 * round_filter(round_filter(mix, 220, "high", 1), 480, "low", 1) + 0.45 * round_filter(mix, 4500, "high", 1)
    x = master(mix)
    drive = db(-15.0 - loudness(x))
    for _ in range(4):
        y = limit(x, drive)[10 * SR:-10 * SR]
        drive *= db(-15.0 - loudness(y))
    y = limit(x, drive)[10 * SR:-10 * SR]
    print("the limiter takes, dB: most", round(float(20 * np.log10((np.abs(x * drive).max() / np.abs(y).max()))), 1))
    assert len(y) == N
    wav = "/tmp/menu_music_v2.wav"
    sf.write(wav, y, SR, subtype="PCM_16")
    ogg = os.path.join(ROOT, "assets", "sounds", "menu_music_v2.ogg")
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", wav, "-c:a", "libvorbis", "-q:a", "5", ogg], check=True)
    print("LUFS", round(loudness(y), 1), "peak dB", round(20 * np.log10(np.abs(y).max()), 2))
    for k in range(0, BARS, 8):
        p = y[int(k * BAR * SR):int((k + 8) * BAR * SR)]
        f = np.abs(np.fft.rfft(p.mean(1))) ** 2
        hz = np.fft.rfftfreq(len(p), 1 / SR)
        bands = [10 * np.log10(f[(hz >= a) & (hz < c)].sum() / f.sum()) for a, c in ((30, 120), (120, 400), (400, 1500), (1500, 5000), (5000, 16000))]
        print(f"bars {k:2d}-{k + 8}: {loudness(p):6.1f} LUFS   " + " ".join(f"{v:6.1f}" for v in bands))


if __name__ == "__main__":
    main()
