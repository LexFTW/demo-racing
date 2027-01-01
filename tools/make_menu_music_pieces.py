"""
Menu music: three modern pieces. Same workshop as make_menu_music_v2.py (recorded instruments, everything laid on a
circle so the loop has no seam). The first two are quiet, to have on while you run the team: no brass, no choir, no big
drums and no climax. The third has the drive of a television opening of the sport.

  paddock     88 BPM, D minor / F major, 56 bars (152.7 s). Felt piano and electric piano over a soft, slightly swung
              beat, a round bass, a low cushion of strings, harp.
  telemetria  108 BPM, A minor (dorian), 72 bars (160 s). Electronic: a sequence that slowly opens and closes, warm pad,
              soft four-to-the-floor, electric piano chords off the beat.
  parrilla    126 BPM, D minor, 80 bars (152.4 s). Semiquaver strings over an electronic pulse, drums that push, horns
              with a tune of our own. Its last bars are its first bars, so it starts again without being noticed.

Samples, besides those of make_menu_music_v2.py:
  jRhodes3d, Jeff Learman's 1977 Rhodes Mark I      https://github.com/sfzinstruments/jlearman.jRhodes3d

Run:  python3 tools/make_menu_music_pieces.py <samples folder> paddock|telemetria|parrilla [out.wav]
"""
import glob
import os
import re
import sys
import numpy as np
import soundfile as sf
import make_menu_music_v2 as m
from make_menu_music_v2 import SR, VSCO, LIB, Bus, Piano, Sampled, db, mono, one_shot, resample, round_filter, saw, sos

rng = np.random.default_rng(88)


def tempo(bpm, bars):
    """Sets the workshop's clock."""
    m.BEAT, m.BAR, m.BARS = 60 / bpm, 240 / bpm, bars
    m.N = int(round(bars * m.BAR * SR))


class Keys:
    """Single recorded notes that ring out: the electric piano and the harp."""

    def __init__(self, files, tone=None):
        self.files, self.cache, self.tone = files, {}, tone             # midi -> [soft .. loud]

    def note(self, midi, vel, seconds, release=0.35):
        src = min(self.files, key=lambda k: abs(k - midi))
        layer = self.files[src][min(int(vel * len(self.files[src])), len(self.files[src]) - 1)]
        if (layer, midi) not in self.cache:
            x, sr = sf.read(layer, dtype="float32", always_2d=True)
            if x.shape[1] == 1: x = np.repeat(x, 2, 1)
            e = np.abs(x).max(1)
            x = x[max(0, int(np.argmax(e > e.max() * 0.05)) - 60):][: 8 * sr]
            x = x / (np.sqrt((x[: sr // 2] ** 2).mean()) + 1e-6) * 0.1
            x = resample(x, sr / SR * 2 ** ((midi - src - m.cents_off(x, src) / 100) / 12))
            self.cache[(layer, midi)] = sos(x, self.tone, "low", 1) if self.tone else x
        x = self.cache[(layer, midi)][: int((seconds + release) * SR)].copy()
        k = min(len(x), int(release * SR))
        x[-k:] *= np.cos(np.linspace(0, np.pi / 2, k))[:, None] ** 1.5
        return x * (0.2 + 0.8 * vel)


def rhodes():
    files = {}
    for p in sorted(glob.glob(LIB + "/rhodes/jRhodes3d-st/*.flac")):
        files.setdefault(int(re.search(r"_(\d{3})__", p)[1]), []).append(p)
    return Keys({k: sorted(v, key=lambda p: int(re.search(r"_(\d)-", p)[1]))[:3] for k, v in files.items()}, 6500)


def harp():
    files = {}
    for p in glob.glob(VSCO + "/Strings/Harp/*.wav"):
        g = re.search(r"_([A-G])(\d)_", p)
        files[12 * (int(g[2]) + 1) + m.PC[g[1]]] = [p]
    return Keys(files, 5000)


def warm_pad(notes, seconds, cutoff, seed):
    """Slow analogue-like pad: two detuned saws a side for each note, its filter breathing."""
    r = np.random.default_rng(seed)
    attack, release = 1.1, 1.6
    n = int((seconds + release) * SR)
    t = np.arange(n) / SR
    out = []
    for side in (-1, 1):
        x = np.zeros(n)
        for note in notes:
            f = 440 * 2 ** ((note - 69) / 12)
            for det in (0.0012, 0.0041):
                x += saw(f * (1 + side * det), t + 0.0006 * np.sin(2 * np.pi * 0.31 * t + r.uniform(0, 6)), r.uniform(0, 6), 10)
        dark, light = sos(x, cutoff * 0.6, "low"), sos(x, cutoff * 1.5, "low")
        w = 0.5 + 0.5 * np.sin(2 * np.pi * t / 7.3 + r.uniform(0, 6))
        out.append(dark * (1 - w) + light * w)
    e = np.clip(t / attack, 0, 1) ** 1.2 * np.clip((seconds + release - t) / release, 0, 1) ** 1.3
    return np.stack(out, 1) * e[:, None] / len(notes)


def round_bass(midi, seconds, vel, cutoff=500, slide=0):
    """A finger-bass-like tone: a sine with a few soft harmonics that close quickly."""
    n = int((seconds + 0.08) * SR)
    t = np.arange(n) / SR
    f = 440 * 2 ** ((midi + slide * np.exp(-t * 40) - 69) / 12)
    ph = 2 * np.pi * np.cumsum(f) / SR
    x = np.sin(ph) + (0.38 * np.sin(2 * ph) + 0.20 * np.sin(3 * ph) + 0.10 * np.sin(4 * ph)) * (0.35 + 0.65 * np.exp(-t * 7))
    x = sos(np.tanh(x * 0.9), cutoff, "low", 1)
    e = np.minimum(1, t / 0.008) * (0.7 + 0.3 * np.exp(-t * 5)) * np.clip((seconds + 0.08 - t) / 0.08, 0, 1)
    return mono(x * e * vel)


def soft_kick(top=70, decay=9.0):
    t = np.arange(int(0.42 * SR)) / SR
    f = 48 + top * np.exp(-t * 42)
    x = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * decay)
    return mono(np.tanh(x * 1.3) + sos(rng.standard_normal(len(t)), [900, 3500], "band") * np.exp(-t * 220) * 0.06)


def hat(length=0.045, lo=7500):
    t = np.arange(int(length * 5 * SR)) / SR
    return np.stack([sos(rng.standard_normal(len(t)), [lo, 14000], "band") * np.exp(-t / length) * np.minimum(1, t / 0.0015) for _ in range(2)], 1)


def brush(length=0.16):
    """A soft snare: brushed noise with a little body."""
    t = np.arange(int(0.45 * SR)) / SR
    n = np.stack([sos(rng.standard_normal(len(t)), [700, 6500], "band", 1) for _ in range(2)], 1) * (np.exp(-t / length * 1.6) * np.minimum(1, t / 0.004))[:, None]
    return n * 0.5 + mono(np.sin(2 * np.pi * 190 * t) * np.exp(-t * 26) * 0.25)


def glass(midi, cutoff, length=0.45):
    """The sequence's sound: a soft pluck, more triangle than saw."""
    n = int(length * 2.2 * SR)
    t = np.arange(n) / SR
    f = 440 * 2 ** ((midi - 69) / 12)
    x = sum(np.sin(2 * np.pi * f * k * t) / k ** 1.5 * np.exp(-t * (2 + 3.0 * k)) * min(1, (cutoff / (f * k)) ** 2) for k in range(1, 9) if f * k < 14000)
    return mono(x * np.exp(-t / length * 2.2) * np.minimum(1, t / 0.004))


def ducker(duck, start, depth, seconds=0.30):
    n = int(seconds * SR)
    i = (int(start * SR) + np.arange(n)) % m.N
    duck[i] = np.minimum(duck[i], 1 - depth * np.sin(np.linspace(np.pi / 2, 0, n)) ** 1.5)


# ------------------------------------------------------------------------------------------------ paddock

def paddock():
    tempo(88, 56)
    at = lambda bar, beat=0.0: bar * m.BAR + (np.floor(beat * 2) / 2 + (beat * 2 % 1) / 2 + (0.035 if (beat * 4) % 2 == 1 else 0)) * m.BEAT    # late semiquavers
    #        bass, electric piano, strings
    C = {"Fmaj9": (41, [57, 60, 64, 67], [53, 60, 64]), "Am7": (45, [55, 60, 64, 67], [52, 60, 64]), "Dm9": (38, [53, 57, 60, 64], [53, 57, 64]),
         "Bbmaj9": (46, [53, 57, 60, 62], [53, 58, 62]), "C6": (36, [55, 57, 60, 64], [52, 57, 64]), "Gm9": (43, [53, 57, 58, 62], [53, 58, 62]),
         "C9sus": (36, [53, 58, 60, 62], [53, 58, 60]), "Csus": (36, [53, 55, 60, 62], [53, 55, 60])}
    A = ["Dm9", "Bbmaj9", "Fmaj9", "C6"]
    B = ["Bbmaj9", "Am7", "Gm9", "C9sus"]
    form = A * 4 + B * 2 + A * 4 + B * 2 + A * 2
    assert len(form) == m.BARS
    buses = {k: Bus() for k in "piano rhodes strings harp bass drums tops".split()}
    duck = np.ones(m.N)
    piano, ep, hp_ = Piano(), rhodes(), harp()
    vc, vla = Sampled("Strings/Cello Section/susvib"), Sampled("Strings/Viola Section/susvib")
    # where each layer plays, by blocks of 8 bars:  0    1    2    3    4    5    6
    play = dict(beat=(0, 1, 1, 1, 1, 0, 1), strings=(0, 0, 1, 0, 1, 1, 0), harp=(0, 0, 1, 0, 0, 1, 0), tune=(1, 1, 0, 1, 1, 1, 1))

    # a tune with air in it: (bar, beat, note); the second one answers it over the B chords
    tune = [(0, 1, 69), (0, 2.5, 72), (0, 3, 76), (1, 1.5, 74), (1, 3, 72), (2, 1, 69), (2, 2.5, 72), (2, 3.5, 67), (3, 1.5, 69),
            (4, 1, 69), (4, 2.5, 72), (4, 3, 76), (5, 1.5, 77), (5, 3, 74), (6, 1, 72), (6, 3, 74), (7, 1.5, 72)]
    low = [(0, 0.5, 74), (0, 2, 77), (1, 0.5, 76), (1, 2, 72), (2, 0.5, 70), (2, 2, 74), (2, 3.5, 72), (3, 2, 70), (4, 0.5, 74), (4, 2, 81), (5, 0.5, 79), (5, 2, 76),
           (6, 0.5, 77), (6, 2, 74), (7, 0, 72)]
    for bar in range(m.BARS):
        block, name = bar // 8, form[bar]
        bass, keys, strs = C[name]
        on = {k: v[block] for k, v in play.items()}
        # electric piano: one chord, and a lighter one late in the bar
        for k, note in enumerate(keys):
            buses["rhodes"].add(ep.note(note, 0.34 if block else 0.28, 2.3 * m.BEAT), at(bar, 0) + k * 0.012, 1, (k - 1.5) * 0.12, 1, 0.006)
            if k: buses["rhodes"].add(ep.note(note, 0.22, 1.1 * m.BEAT), at(bar, 2.5), 1, (k - 1.5) * 0.12, 1, 0.006)
        # piano left hand in the quiet blocks
        if not on["beat"]:
            for beat, note in ((0, bass + 12 if bass < 40 else bass), (1, keys[1]), (1.5, keys[2]), (2, keys[3]), (3, keys[2]), (3.5, keys[1])):
                buses["piano"].add(piano.note(note, 0.34, 2.2), at(bar, beat), 0.8, -0.2, 0.8, 0.009)
        if on["strings"]:
            for k, note in enumerate(strs):
                buses["strings"].add((vc if k == 0 else vla).hold(note, m.BAR + 0.3, 0.30, [0.7, 1, 1, 0.75], 0.9, 1.1), at(bar) - 0.3, 1, (0.35, 0.05, -0.35)[k], 1, 0.01)
        if on["harp"]:
            for k, beat in enumerate((0, 0.5, 1, 1.5, 2, 2.5)):
                notes = [keys[0], keys[1], keys[2], keys[3], keys[1] + 12, keys[2] + 12]
                buses["harp"].add(hp_.note(notes[k], 0.5 + 0.06 * k, 2.5), at(bar, beat), 1, -0.45 + 0.14 * k, 0.8, 0.008)
        # bass: root, a push into the third beat, a passing note
        nxt = C[form[(bar + 1) % m.BARS]][0]
        step = nxt + (1 if nxt < bass else -1) * (1 if nxt == 46 else 2 if abs(nxt - bass) > 2 else 0)
        for beat, length, note, v in ([(0, 1.3, bass, 1.0), (1.75, 0.6, bass, 0.7), (2.5, 1.0, bass + 7 if bass < 42 else bass - 5, 0.8)] + ([(3.5, 0.45, step, 0.6)] if bar % 2 else [])
                                      if on["beat"] else [(0, 3.4, bass, 0.8)]):
            buses["bass"].add(round_bass(note, length * m.BEAT, v, 600, -0.3), at(bar, beat), 1, 0, 1, 0.004)
    for block in range(7):
        if not play["tune"][block]: continue
        notes = low if form[block * 8] == "Bbmaj9" else tune
        for bar, beat, note in notes:
            loud = 0.62 if beat in (1, 3, 2) else 0.52
            buses["piano"].add(piano.note(note, loud, 3.0), at(block * 8 + bar, beat), 1, 0.15, 0.8, 0.010)
            if block in (3, 4): buses["piano"].add(piano.note(note + 12, loud * 0.45, 3.0), at(block * 8 + bar, beat), 1, 0.3, 0.8, 0.010)
    # the beat
    K, S, H, O = soft_kick(), brush(), hat(0.022), hat(0.07, 6500)
    click = one_shot("VSCO 1 Percussion/drums/snare/drum1/snare1_click2.wav", 0.3)
    for bar in range(m.BARS):
        if not play["beat"][bar // 8]: continue
        first = bar % 8 == 0
        for beat, v in ((0, 1.0), (1.75, 0.55), (2.5, 0.8)) if bar % 2 == 0 else ((0, 1.0), (2.5, 0.8), (3.25, 0.4)):
            buses["drums"].add(K, at(bar, beat), v, 0, 1, 0.003); ducker(duck, at(bar, beat), 0.16 * v)
        for beat in (1, 3):
            buses["drums"].add(S, at(bar, beat), 0.55, 0.05, 1, 0.004)
            buses["drums"].add(click, at(bar, beat), 0.16, -0.1, 0.5, 0.003)
        if bar % 4 == 3: buses["drums"].add(S, at(bar, 3.75), 0.2, 0.1, 1, 0.004)
        for s in range(16):
            v = (0.9 if s % 4 == 2 else 0.5 if s % 2 == 0 else 0.26) * rng.uniform(0.8, 1.1)
            buses["tops"].add(H, at(bar, s / 4), v, 0.3, 0.6, 0.004)
        if bar % 2: buses["tops"].add(O, at(bar, 3.5), 0.45, 0.35, 1, 0.004)
    mix = {  # level dB, reverb dB, highpass Hz, ducking
        "piano": (-20.5, -8, 110, 0), "rhodes": (-22.5, -11, 120, 0.6), "strings": (-28.0, -6, 150, 0.6), "harp": (-28.5, -6, 180, 0), "bass": (-22.0, -40, 35, 1),
        "drums": (-23.5, -17, 32, 0), "tops": (-44.5, -16, 3000, 0)}
    return {k: v.x for k, v in buses.items()}, duck, mix, (2.1, 0.9, 0.018)


# ------------------------------------------------------------------------------------------------ telemetria

def telemetria():
    tempo(108, 72)
    at = lambda bar, beat=0.0: (bar * 4 + beat) * m.BEAT
    C = {"Am9": (33, [57, 60, 64, 67, 71], [57, 64, 71]), "Fmaj7": (29, [57, 60, 64, 65, 69], [57, 64, 69]), "Cadd9": (36, [55, 60, 62, 64, 67], [55, 64, 67]),
         "G6": (31, [55, 59, 62, 64, 67], [55, 62, 64]), "Em7": (28, [55, 59, 62, 64, 67], [55, 62, 67]), "D9": (38, [54, 57, 60, 64, 66], [54, 60, 64])}
    A = ["Am9", "Am9", "Fmaj7", "Fmaj7", "Cadd9", "Cadd9", "G6", "G6"]
    B = ["Fmaj7", "Fmaj7", "G6", "G6", "Am9", "Am9", "D9", "D9"]
    form = A * 3 + B + A * 2 + B + A * 2
    assert len(form) == m.BARS
    #             0  1  2  3  4  5  6  7  8
    play = dict(kick=(0, 1, 1, 1, 0, 1, 1, 1, 0), tops=(0, 0, 1, 1, 0, 1, 1, 1, 0), stabs=(0, 0, 1, 1, 0, 1, 1, 0, 0), tune=(0, 0, 0, 1, 1, 0, 1, 0, 0), strings=(0, 0, 0, 1, 1, 0, 1, 0, 0),
                clap=(0, 0, 1, 1, 0, 1, 1, 1, 0))
    buses = {k: Bus() for k in "pad seq bass kick tops clap rhodes tune strings".split()}
    duck = np.ones(m.N)
    ep, piano = rhodes(), Piano()
    vla, vln = Sampled("Strings/Viola Section/susvib"), Sampled("Strings/Violin Section/susVib")
    K, H, O, S = soft_kick(85, 10.0), hat(0.018), hat(0.075, 7000), brush(0.11)
    click = one_shot("VSCO 1 Percussion/drums/snare/drum1/snare1_click3.wav", 0.3)
    for start in range(0, m.BARS, 2):
        bass, keys, _ = C[form[start]]
        buses["pad"].add(warm_pad([keys[0] - 12, keys[0], keys[2], keys[3], keys[4]], 2 * m.BAR, 900, start), at(start) - 0.4)
    order = [0, 2, 4, 1, 3, 2, 4, 3, 0, 3, 4, 2, 1, 4, 3, 2]
    for bar in range(m.BARS):
        block = bar // 8
        on = {k: v[block] for k, v in play.items()}
        bass, keys, strs = C[form[bar]]
        # the sequence: its brightness rises and falls once over the whole piece, and never closes at the seam alone
        u = 0.5 - 0.5 * np.cos(2 * np.pi * (bar + 0.5) / m.BARS)
        cut = 900 * (1 + 4.0 * u + 0.6 * np.sin(2 * np.pi * bar / 16))
        for s in range(16):
            if block in (0, 8) and s % 2: continue
            accent = 1.0 if s % 8 in (0, 3, 6) else 0.58
            x = glass(keys[order[s]] + 12, cut, 0.30) * accent
            for delay, g, pan in ((0, 1, 0.25), (0.75, 0.42, -0.65), (1.5, 0.20, 0.65), (2.25, 0.09, -0.5)):
                buses["seq"].add(x, at(bar, s / 4 + delay), g, pan)
        if on["kick"]:
            for beat in range(4):
                buses["kick"].add(K, at(bar, beat), 1.0 if beat == 0 else 0.9); ducker(duck, at(bar, beat), 0.38, 0.34)
            for beat, length, up, v in ((0.5, 0.4, 0, 0.9), (1.5, 0.4, 0, 0.9), (2.25, 0.2, 0, 0.6), (2.5, 0.4, 0, 0.9), (3.5, 0.4, 12 if bar % 2 else 0, 0.8)):
                buses["bass"].add(round_bass(bass + up + (12 if bass < 30 else 0), length * m.BEAT, v, 750), at(bar, beat), 1, 0, 1, 0.002)
        else:
            buses["bass"].add(round_bass(bass + (12 if bass < 30 else 0), 3.6 * m.BEAT, 0.75, 350), at(bar, 0), 1)
        if on["tops"]:
            for s in range(16):
                buses["tops"].add(H, at(bar, s / 4), (0.20 if s % 2 else 0.34) * rng.uniform(0.8, 1.1), 0.25, 0.6, 0.002)
            for beat in (0.5, 1.5, 2.5, 3.5): buses["tops"].add(O, at(bar, beat), 0.62, -0.15, 1, 0.002)
        if on["clap"]:
            for beat in (1, 3): buses["clap"].add(S, at(bar, beat), 0.8, 0, 1, 0.002); buses["clap"].add(click, at(bar, beat), 0.3, 0.1, 0.6, 0.002)
            if bar % 8 == 7: buses["clap"].add(click, at(bar, 3.75), 0.25, -0.2, 0.6, 0.002)
        if on["stabs"]:
            for beat, length, v in ((0.5, 0.35, 0.42), (2, 0.9, 0.34)) if bar % 2 == 0 else ((0.5, 0.35, 0.40), (1.75, 0.3, 0.30), (3, 0.7, 0.34)):
                for k, note in enumerate(keys[1:]):
                    buses["rhodes"].add(ep.note(note, v, length * m.BEAT, 0.25), at(bar, beat), 1, (k - 1.5) * 0.15, 1, 0.004)
        if on["strings"] and bar % 2 == 0:
            for k, note in enumerate(strs):
                buses["strings"].add((vla if k < 2 else vln).hold(note + (12 if k == 2 else 0), 2 * m.BAR + 0.3, 0.28, [0.6, 1, 1, 0.7], 1.2, 1.4), at(bar) - 0.4, 1, (0.3, 0, -0.35)[k])
    # a few notes on the electric piano, high and far apart
    tune_a = [(0, 1, 76), (0, 3, 79), (1, 1.5, 83), (2, 1, 81), (2, 3, 76), (4, 1, 79), (4, 3, 76), (5, 1.5, 74), (6, 1, 71), (6, 3, 74)]
    tune_b = [(0, 1, 76), (0, 2.5, 81), (1, 1, 79), (2, 1, 78 + 1), (2, 2.5, 74), (4, 1, 76), (4, 2.5, 79), (5, 1, 83), (6, 1, 81), (6, 2.5, 78), (7, 1, 76)]
    for block in range(9):
        if not play["tune"][block]: continue
        for bar, beat, note in (tune_b if form[block * 8] == "Fmaj7" else tune_a):
            for delay, g, pan in ((0, 1, 0.1), (1.5, 0.30, -0.5), (3, 0.12, 0.5)):
                buses["tune"].add(ep.note(note, 0.45, 2.2 * m.BEAT), at(block * 8 + bar, beat + delay), g, pan, 1, 0.005 if delay == 0 else 0)
                if delay == 0: buses["tune"].add(piano.note(note, 0.4, 3), at(block * 8 + bar, beat), 0.7, 0.15, 0.8, 0.005)
    mix = {
        "pad": (-25.0, -9, 140, 1), "seq": (-24.0, -11, 220, 0.5), "bass": (-22.0, -40, 35, 0.6), "kick": (-22.5, -40, 32, 0), "tops": (-43.5, -18, 4000, 0), "clap": (-30.5, -11, 180, 0),
        "rhodes": (-25.0, -9, 160, 0.7), "tune": (-25.0, -6, 250, 0), "strings": (-29.0, -6, 220, 0.8)}
    return {k: v.x for k, v in buses.items()}, duck, mix, (2.6, 1.0, 0.022)


# ------------------------------------------------------------------------------------------------ parrilla

def parrilla():
    tempo(126, 80)
    at = lambda bar, beat=0.0: (bar * 4 + beat) * m.BEAT
    #       bass, strings, low brass
    C = {"Dm": (38, [57, 62, 65, 69], [50, 57, 62]), "Dm/C": (36, [57, 62, 65, 69], [48, 57, 62]), "Bb": (34, [58, 62, 65, 70], [46, 53, 62]),
         "Gm": (43, [58, 62, 67, 70], [43, 50, 58]), "F/A": (33, [57, 60, 65, 69], [45, 53, 60]), "C": (36, [55, 60, 64, 67], [48, 55, 64]),
         "F": (41, [57, 60, 65, 69], [41, 53, 57]), "Asus": (33, [57, 62, 64, 69], [45, 52, 62]), "A": (33, [57, 61, 64, 69], [45, 52, 61])}
    A = ["Dm", "Dm/C", "Bb", "Bb", "Gm", "F/A", "Bb", "C"]
    B = ["Bb", "C", "Dm", "F", "Bb", "C", "Gm", ("Asus", "A")]
    form = A * 4 + B + A * 3 + B + A
    assert len(form) == m.BARS
    chord = lambda bar, beat=0: C[c if isinstance(c := form[bar % m.BARS], str) else c[int(beat >= 2)]]
    tune_a = [(0, 0, 1.5, 74), (0, 1.5, .5, 72), (0, 2, 2, 69), (1, 0, 1, 67), (1, 1, 1, 69), (1, 2, 2, 72), (2, 0, 1.5, 74), (2, 1.5, .5, 76), (2, 2, 2, 77),
              (3, 0, 1, 76), (3, 1, 1, 74), (3, 2, 2, 70), (4, 0, 1.5, 74), (4, 1.5, .5, 72), (4, 2, 1, 70), (4, 3, 1, 67), (5, 0, 2, 69), (5, 2, 2, 72),
              (6, 0, 1.5, 77), (6, 1.5, .5, 76), (6, 2, 2, 74), (7, 0, 3, 76), (7, 3, 1, 72)]
    tune_b = [(0, 0, 3, 77), (0, 3, 1, 74), (1, 0, 2, 79), (1, 2, 2, 76), (2, 0, 3, 81), (2, 3, 1, 77), (3, 0, 4, 72), (4, 0, 2, 74), (4, 2, 1, 77), (4, 3, 1, 79),
              (5, 0, 3, 79), (5, 3, 1, 76), (6, 0, 2, 77), (6, 2, 1, 74), (6, 3, 1, 70), (7, 0, 2, 74), (7, 2, 2, 73)]
    call = [(4, 0, 1.5, 74), (4, 1.5, .5, 72), (4, 2, 2, 70), (6, 0, 1.5, 77), (6, 1.5, .5, 76), (6, 2, 2, 74), (7, 0, 4, 72)]
    # blocks of 8 bars:  0 start  1 rolling  2 tune  3 tune, violins  4 second strain  5 piano  6 rising  7 tune, all  8 second strain, all  9 = 0
    groove = (0, 1, 2, 2, 2, 0, 1, 3, 3, 0)
    buses = {k: Bus() for k in "ost pad chords horns tune trumpets brass piano bass seq kick snare toms tops metal fx".split()}
    duck = np.ones(m.N)
    vc_s, vla_s, vln_s = (Sampled(f"Strings/{d}", sustained=False) for d in ("Cello Section/spic", "Viola Section/spic", "Violin Section/Spic"))
    vc, vla, vln = Sampled("Strings/Cello Section/susvib"), Sampled("Strings/Viola Section/susvib"), Sampled("Strings/Violin Section/susVib")
    horn, tbn, tpt = Sampled("Brass/F Horn/sus"), Sampled("Brass/Tenor Trombone/sus"), Sampled("Brass/Trumpet/sus")
    piano = Piano()
    D = "VSCO 1 Percussion/drums/"
    toms = [one_shot(D + f"tenor/tenor_lower/tenor_{f}.wav", 1.0) for f in ("ff_1", "ff_2", "f_1", "f_2")]
    soft = [one_shot(D + f"tenor/tenor_lower/tenor_{f}.wav", 1.0) for f in ("mf_1", "mf_2", "mf_3", "mp_1")]
    snares = [one_shot(D + f"snare/drum1/snare1_{f}.wav", 0.5) for f in ("f_1", "f_2", "f_3")]
    ghosts = [one_shot(D + f"snare/drum1/snare1_{f}.wav", 0.35) for f in ("mp_1", "mp_2", "p_1")]
    swell, crash = (one_shot(f"VSCO 1 Percussion/varMetal/Cymbals/susp/susp_hit_softmall_{f}.wav", n) for f, n in (("roll2_cresc", None), ("ff", 5.0)))
    top = np.argmax(m.uniform_filter1d(np.abs(swell).max(1), SR // 10)) / SR
    pick = lambda xs: xs[rng.integers(len(xs))]
    m_kick, clap_, H = m.kick(), m.clap(), hat(0.018)
    horn_s = Sampled("Brass/F Horn/stac", sustained=False)

    def line(bus, inst, notes, bar0, vel, gain, pan, up=0, players=1, skip=0.05):
        for k, (bar, beat, beats, note) in enumerate(notes):
            shape = [0.85, 1, 1, 0.85] if beats >= 2 else None
            for p in range(players):
                x = inst.hold(note + up, beats * m.BEAT + 0.04, vel * (1 if beat in (0, 2) else 0.9), shape, 0.05, 0.20, skip if k else 0, shift=p % 3)
                buses[bus].add(x, at(bar0 + bar, beat) - 0.025 + p * 0.010, gain / players ** 0.6, pan + (p - (players - 1) / 2) * 0.16, 1, 0.005)

    accents = {0: 1.0, 3: 0.85, 6: 0.9, 8: 0.95, 11: 0.85, 14: 0.9}
    for bar in range(m.BARS):
        block, in8 = bar // 8, bar % 8
        g = groove[block]
        quiet = block in (0, 9)                                          # the same in both, note for note
        full = block in (7, 8)
        # the engine of the piece: semiquavers, root against a tune inside the chord
        if block != 5 or in8 >= 4:
            amount = 0.50 if quiet else 0.55 if g == 1 else 0.42 if block == 5 else 0.66 if not full else 0.8
            for s in range(16):
                bass, v, _ = chord(bar, s / 4)
                r = bass if bass >= 41 else bass + 12
                inner = [v[1], v[2], v[3], v[2]]
                note = r if s not in accents else inner[(s * 3 // 4 + in8) % 4]
                while note - r > 19: note -= 12
                vel = accents.get(s, 0.48) * amount
                buses["ost"].add(vc_s.hit(note if note <= 69 else note - 12, vel, 0.17), at(bar, s / 4), 1, 0.35, 0.9, 0.003)
                buses["ost"].add(vla_s.hit(note + (12 if note < 58 else 0), vel * 0.9, 0.16), at(bar, s / 4), 0.8, 0.05, 0.9, 0.004)
                if s in accents and g >= 2: buses["ost"].add(vln_s.hit(v[(s // 3) % 4] + 12, vel * 0.85, 0.16), at(bar, s / 4), 0.6, -0.4, 0.9, 0.004)
        # electronic pulse and sequence, all the way through
        for e in range(16 if g >= 2 else 8):
            step = 0.25 if g >= 2 else 0.5
            beat = e * step
            bass = chord(bar, beat)[0]
            bass = bass - 12 if bass > 41 else bass
            v = 1.0 if beat in (0, 1.5, 3) else 0.62 if beat * 2 % 1 == 0 else 0.42
            cut = (380 if quiet or block == 5 else 600 if g == 1 else 950) * (1 + 0.25 * np.sin(2 * np.pi * bar / 8))
            buses["bass"].add(m.pulse_bass(bass, v, cut, step * m.BEAT * 0.82), at(bar, beat))
        v = chord(bar)[1]
        notes = [v[1] + 12, v[3] + 12, v[2] + 12, v[1] + 24, v[3] + 12, v[2] + 12]
        cut = 1500 if quiet else 1900 if g == 1 else 2600 if not full else 3400
        for s in range(16):
            x = glass(notes[(bar * 16 + s) % 6], cut, 0.22) * (1.0 if s % 4 == 0 else 0.62)
            for delay, k, pan in ((0, 1, 0.45), (0.75, 0.36, -0.6), (1.5, 0.15, 0.6)): buses["seq"].add(x, at(bar, s / 4 + delay), k, pan)
        # drums
        if g:
            for beat, k in {1: ((0, .9), (2, .8)), 2: ((0, 1), (1.5, .7), (2.5, .85)), 3: ((0, 1), (1, .7), (1.5, .7), (2.5, .9), (3, .6))}[g]:
                buses["kick"].add(m_kick, at(bar, beat), k); ducker(duck, at(bar, beat), 0.22 * k, 0.26)
            if g >= 2:
                for beat in (1, 3):
                    buses["snare"].add(pick(snares), at(bar, beat), 0.8, 0.05, 0.7, 0.002); buses["snare"].add(clap_, at(bar, beat), 0.6, 0, 1, 0.002)
                buses["snare"].add(pick(ghosts), at(bar, 1.75), 0.22, 0.1, 0.7, 0.003); buses["snare"].add(pick(ghosts), at(bar, 2.25), 0.18, 0.1, 0.7, 0.003)
            for s in range(16):
                buses["tops"].add(H, at(bar, s / 4), (0.9 if s % 4 == 2 else 0.5 if s % 2 == 0 else 0.28) * rng.uniform(0.85, 1.1), 0.3, 0.6, 0.002)
            pattern = ((0, .7), (.75, .5), (1.5, .6), (2.25, .45), (3, .55), (3.5, .45)) if in8 != 7 else ((0, .7), (.75, .5), (1.5, .6), *((2 + q / 4, .4 + .07 * q) for q in range(8)))
            for beat, k in pattern: buses["toms"].add(pick(toms if g >= 2 or in8 == 7 else soft), at(bar, beat), k, -0.4 + 0.8 * ((beat * 4) % 5) / 4, 0.8, 0.004)
        # chords: a pad under everything, violins and violas held from the tune on
        if bar % 2 == 0: buses["pad"].add(warm_pad([x - 12 for x in v[:2]] + v[1:], 2 * m.BAR if form[bar] == form[(bar + 1) % m.BARS] else m.BAR, 800, bar), at(bar) - 0.25)
        elif form[bar] != form[bar - 1]: buses["pad"].add(warm_pad([x - 12 for x in v[:2]] + v[1:], m.BAR, 800, bar), at(bar) - 0.25)
        for beat, beats in ((0, 4),) if isinstance(form[bar], str) else ((0, 2), (2, 2)):
            _, v, tri = chord(bar, beat)
            if 2 <= block <= 8:
                for k, note in enumerate(v):
                    inst = vc if k == 0 else vla if k < 3 else vln
                    buses["chords"].add(inst.hold(note, beats * m.BEAT + 0.15, 0.45 if block in (5, 6) else 0.6, [0.9, 1, 0.95, 0.9], 0.25, 0.5), at(bar, beat) - 0.08, 0.8, (0.4, 0.2, 0, -0.35)[k], 1, 0.008)
            if block in (3, 4, 7, 8):
                for k, note in enumerate(tri):
                    buses["brass"].add(tbn.hold(note, beats * m.BEAT * 0.95, 0.45 if not full else 0.62, [0.9, 0.85, 0.95, 0.8], 0.06, 0.25, shift=k % 2), at(bar, beat), 1, 0.3 - 0.15 * k, 0.8, 0.006)
        if full or block == 4:                                          # horns answer the kick, short
            for beat in (1.5, 2.5):
                for k, note in enumerate(tri[1:]): buses["brass"].add(horn_s.hit(note, 0.5, 0.25), at(bar, beat), 0.5, -0.3 + 0.1 * k, 0.8, 0.005)
    # the tune
    line("horns", horn, call, 8, 0.45, 0.8, -0.2, -12, 2)
    for block, notes, v in ((2, tune_a, 0.60), (3, tune_a, 0.66), (4, tune_b, 0.66), (7, tune_a, 0.80), (8, tune_b, 0.80)):
        line("horns", horn, notes, block * 8, v, 1.0, -0.2, -12, 4)
        if block >= 3: line("tune", vln, notes, block * 8, v, 1.0, -0.35)
        if block >= 7: line("tune", vln, notes, block * 8, v, 0.55, -0.2, 12); line("trumpets", tpt, notes, block * 8, 0.55, 1.0, 0.15, 0, 2)
    for bar, beat, beats, note in tune_a:
        for o, k in ((0, 0.6), (12, 0.45)): buses["piano"].add(piano.note(note + o, k, 2.5), at(40 + bar, beat), 1, 0.1, 0.8, 0.006)
    for bar in range(40, 48):
        b0, v, _ = chord(bar)
        for s, note in enumerate((b0 + 12, v[0], v[1], v[2], v[3], v[2], v[1], v[2])): buses["piano"].add(piano.note(note, 0.36, 2), at(bar, s / 2), 0.8, -0.2, 0.8, 0.007)
    # into the tune, and into its return
    for bar, k in ((16, 0.5), (56, 0.8)):
        buses["metal"].add(swell, (at(bar) - top) % (m.N / SR), k, -0.1); buses["metal"].add(crash, at(bar), k, 0.15)
        buses["fx"].add(m.riser(2 * m.BAR), at(bar - 2), k)
    for bar in (24, 32, 64, 72): buses["metal"].add(crash, at(bar), 0.4 if bar < 64 or bar == 72 else 0.6, 0.15)
    for k in range(32): buses["toms"].add(pick(soft if k < 16 else toms), at(54, k / 4), 0.12 + 0.5 * (k / 32) ** 1.5, 0.3 * (-1) ** k, 0.8, 0.003)
    mix = {
        "ost": (-22.5, -12, 110, 0.5), "pad": (-28.0, -9, 140, 1), "chords": (-26.5, -8, 180, 0.8), "horns": (-21.0, -7, 100, 0), "tune": (-21.5, -7, 190, 0), "trumpets": (-26.5, -7, 200, 0),
        "brass": (-27.0, -9, 80, 0.5), "piano": (-20.5, -8, 120, 0), "bass": (-22.5, -40, 34, 0.9), "seq": (-28.5, -10, 260, 0.5), "kick": (-23.5, -40, 32, 0), "snare": (-25.5, -12, 130, 0),
        "toms": (-25.5, -11, 60, 0), "tops": (-43.0, -18, 4000, 0), "metal": (-31.0, -10, 300, 0), "fx": (-33.0, -8, 250, 0)}
    return {k: v.x for k, v in buses.items()}, duck, mix, (2.0, 0.9, 0.02)


TRIM = {"parrilla": (3.5, 2.5, 0, -0.5, -0.5, 1.5, 2.5, -2.0, -2.0, 3.5)}


def render(name, out):
    parts, duck, mix, (low, high, pre) = {"paddock": paddock, "telemetria": telemetria, "parrilla": parrilla}[name]()
    dry, send = np.zeros((m.N, 2)), np.zeros((m.N, 2))
    for k, x in parts.items():
        level, wet, cut, ducks = mix[k]
        x = round_filter(x, cut, "high")
        x = x * db(level - m.active_level(x)) * (1 - (1 - duck) * ducks)[:, None]
        if os.environ.get("STEMS"): sf.write(f"/tmp/{name}_{k}.wav", x, SR)
        dry += x
        send += x * db(wet)
    x = round_filter(dry + m.hall(round_filter(send, 180, "high"), low, high, pre, 7), 30, "high")
    x = x - 0.14 * round_filter(round_filter(x, 220, "high", 1), 480, "low", 1) + 0.9 * round_filter(x, 2200, "high", 1)
    if name in TRIM:                                                     # a hand on the fader, 8 bars at a time
        ride = np.repeat(np.array(TRIM[name], float), len(x) // len(TRIM[name]) + 1)[:len(x)]
        k = int(1.2 * SR)
        x = x * db(m.uniform_filter1d(ride, k, mode="wrap"))[:, None]
    x = np.concatenate([x[-10 * SR:], x, x[:10 * SR]])
    drive = db(-15.2 - m.loudness(x))
    for _ in range(4): drive *= db(-15.2 - m.loudness(m.limit(x, drive)[10 * SR:-10 * SR]))
    y = m.limit(x, drive)[10 * SR:-10 * SR]
    sf.write(out, y, SR, subtype="PCM_16")
    print(name, f"{m.N / SR:.1f} s", "LUFS", round(m.loudness(y), 1), "limiter dB", round(float(20 * np.log10(np.abs(x * drive).max() / np.abs(y).max())), 1))
    for b in range(0, m.BARS, 8):
        p = y[int(b * m.BAR * SR):int((b + 8) * m.BAR * SR)]
        f, hz = np.abs(np.fft.rfft(p.mean(1))) ** 2, np.fft.rfftfreq(len(p), 1 / SR)
        print(f"  bars {b:2d}-{b + 8}: {m.loudness(p):6.1f} LUFS  " + " ".join(f"{10 * np.log10(f[(hz >= a) & (hz < c)].sum() / f.sum()):6.1f}" for a, c in ((30, 120), (120, 400), (400, 1500), (1500, 5000), (5000, 16000))))


if __name__ == "__main__":
    render(sys.argv[2], sys.argv[3] if len(sys.argv) > 3 else f"/tmp/{sys.argv[2]}.wav")
