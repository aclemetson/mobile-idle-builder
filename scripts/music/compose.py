# /// script
# requires-python = ">=3.10"
# dependencies = ["numpy>=1.26"]
# ///
"""Procedural music prototype for the game.

Each piece is defined as note data (chords, bass, drums, melody, generative "particle pings").
For every piece the script writes:
  * <name>.mid  - type-1 multi-track MIDI (one track per part, drums on channel 10 / GM map)
                  for import into Ableton
  * <name>.wav  - a rendered preview (44.1 kHz stereo 16-bit); loops are seamless
  * <name>_stem_<group>.wav - for pieces that define stems (tidal_lab): one seamless layer per
                  group at the full mix's gain, for adaptive layering in game

Run:  uv run scripts/music/compose.py [--out DIR] [--seed N] [--piece NAME ...]
"""
from __future__ import annotations

import argparse
import struct
import wave
from dataclasses import dataclass
from pathlib import Path

import numpy as np

SR = 44100


@dataclass
class Note:
    track: str
    pitch: int      # MIDI note number (GM drum map on the Drums track)
    start: float    # beats
    length: float   # beats
    vel: int        # 1..127


def mtof(p: float) -> float:
    return 440.0 * 2 ** ((p - 69) / 12)


# =========================================================================== pieces

# ---- quantum_field: D major / Lydian colour: Dmaj9 - Bm11 - Gmaj7#11 - Asus(add9)
QF_CHORDS = [
    (38, [50, 57, 61, 64, 66]),
    (35, [47, 54, 57, 62, 64]),
    (31, [43, 50, 54, 59, 61]),
    (33, [45, 52, 59, 62, 64]),
]


def quantum_field(rng: np.random.Generator) -> dict:
    """Ambient loop: slow pads, sub bass, sparse glassy particle pings."""
    bpm, bar, bars_per_chord, cycles = 72, 4, 2, 2
    notes: list[Note] = []
    beat = 0.0
    for cycle in range(cycles):
        density = 0.20 if cycle == 0 else 0.30
        for root, voicing in QF_CHORDS:
            span = bars_per_chord * bar
            notes += [Note("Pad", p, beat, span, 60) for p in voicing]
            notes.append(Note("Bass", root, beat, span, 72))
            pool = [p + 24 for p in voicing] + [p + 12 for p in voicing[2:]]
            for i in range(int(span * 2)):  # 8th-note grid
                if rng.random() < density:
                    notes.append(Note("Pings", int(rng.choice(pool)), beat + i * 0.5, 0.5,
                                      int(rng.integers(45, 95))))
            beat += span
    return dict(name="quantum_field_loop", bpm=bpm, length_beats=beat, notes=notes, loop=True,
                tracks=["Pad", "Bass", "Pings"])


def discovery(rng: np.random.Generator) -> dict:
    """Short stinger, e.g. research complete / new element discovered."""
    run = [62, 66, 69, 73, 76, 78, 81, 85]
    notes = [Note("Pings", p, i * 0.25, 0.5, 70 + i * 4) for i, p in enumerate(run)]
    notes += [Note("Pad", p, 0, 5, 58) for p in [50, 57, 61, 64, 66]]
    notes.append(Note("Bass", 38, 0, 5, 70))
    return dict(name="discovery_stinger", bpm=96, length_beats=6, notes=notes, loop=False,
                tracks=["Pad", "Bass", "Pings"])


# ---- lofi_lab: calm lo-fi electronica, 80 bpm, 36 bars (108 s), sectioned to avoid
#      feeling loopy: Intro(4) A(8) A-melody(8) B-bridge(8) A-return(8) -> wraps to Intro.

# (root for bass, electric-piano voicing). Rootless jazz voicings in the middle register.
PROG_A = [(38, [53, 57, 60, 64]),   # Dm9
          (43, [53, 57, 59, 64]),   # G13
          (36, [52, 55, 59, 62]),   # Cmaj9
          (45, [55, 59, 60, 64])]   # Am9
PROG_B = [(41, [57, 60, 64, 67]),   # Fmaj9
          (40, [55, 59, 62, 66]),   # Em9
          (38, [53, 57, 60, 64]),   # Dm9
          (39, [55, 58, 62, 65]),   # Ebmaj9 (borrowed colour)
          (41, [57, 60, 64, 67]),   # Fmaj9
          (40, [55, 59, 62, 66]),   # Em9
          (45, [55, 59, 60, 64]),   # Am9
          (43, [53, 57, 60, 64])]   # G13sus
MELODY_SCALE = [64, 67, 69, 72, 74, 76, 79, 81]   # C major pentatonic, E4..A5

KEYS_COMP = [[(0, 1.5), (2.5, 1.0)],
             [(0, 2.0), (3.5, 0.5)],
             [(0, 3.5)],
             [(0, 1.0), (1.5, 1.0), (3, 0.75)],
             [(0.5, 1.5), (2.5, 1.5)]]
KEYS_COMP_B = [[(0, 4.0)], [(0, 2.0), (2.5, 1.5)], [(0, 3.0), (3.5, 0.5)]]
BASS_PATTERNS = [[(0, 1.5, 0), (2.5, 1.0, 0)],
                 [(0, 1.0, 0), (1.5, 0.5, 7), (2, 1.5, 0)],
                 [(0, 2.5, 0), (3, 0.75, 12)],
                 [(0, 1.5, 0), (2.5, 0.5, 0), (3.5, 0.5, 7)]]

KICK, RIM, SNARE, HAT, OPEN_HAT = 36, 37, 38, 42, 46


def _phrase(rng, bars: int = 2) -> list[tuple[float, int, float]]:
    """A short melodic idea: (beat offset, scale index, length) on a swung 8th grid."""
    slots = sorted(rng.choice(np.arange(1, bars * 8 - 2), size=int(rng.integers(5, 8)), replace=False))
    idx = int(rng.integers(2, 6))
    out = []
    for i, s in enumerate(slots):
        idx = int(np.clip(idx + rng.choice([-2, -1, -1, 1, 1, 2]), 0, len(MELODY_SCALE) - 1))
        nxt = slots[i + 1] if i + 1 < len(slots) else bars * 8
        out.append((s * 0.5, idx, min(1.5, (nxt - s) * 0.5)))
    last_beat, last_idx, _ = out[-1]
    out[-1] = (last_beat, last_idx, bars * 4 - last_beat)  # let the last note ring
    return out


def _vary(rng, phrase):
    """Same rhythm, nudge the tail pitches - recognisable but not identical."""
    out = list(phrase)
    for j in range(max(0, len(out) - 2), len(out)):
        b, i, l = out[j]
        out[j] = (b, int(np.clip(i + rng.choice([-1, 1]), 0, len(MELODY_SCALE) - 1)), l)
    return out


def lofi_lab(rng: np.random.Generator) -> dict:
    notes: list[Note] = []
    sections = ([("intro", PROG_A)] + [("groove", PROG_A * 2)] + [("melody", PROG_A * 2)]
                + [("bridge", PROG_B)] + [("return", PROG_A * 2)])

    p, q = _phrase(rng), _phrase(rng)
    melody_plan = {"melody": [p, q, _vary(rng, p), None],
                   "return": [_vary(rng, q), p, _vary(rng, _vary(rng, p)), None]}

    bar_no = 0
    total_bars = sum(len(c) for _, c in sections)
    for name, chords in sections:
        for i, (root, voicing) in enumerate(chords):
            b0 = bar_no * 4
            last_bar = bar_no == total_bars - 1
            phrase_end = i % 4 == 3

            # --- electric piano
            comp = KEYS_COMP_B if name == "bridge" else KEYS_COMP
            pattern = comp[int(rng.integers(len(comp)))]
            if last_bar or (name == "intro" and i == 0):
                pattern = [(0, 4.0)]
            for off, ln in pattern:
                strum = rng.choice([-1, 1]) * 0.03
                vel = int(rng.integers(50, 70))
                for k, pitch in enumerate(voicing):
                    notes.append(Note("Keys", pitch, b0 + off + max(0, k * strum + (3 * 0.03 if strum < 0 else 0)),
                                      ln, vel + int(rng.integers(-5, 6))))

            # --- bass
            if not (name == "intro" and i < 2):
                if name == "bridge":
                    notes.append(Note("Bass", root, b0, 3.5, 78))
                else:
                    for off, ln, iv in BASS_PATTERNS[int(rng.integers(len(BASS_PATTERNS)))]:
                        notes.append(Note("Bass", root + iv, b0 + off, ln, int(rng.integers(70, 88))))

            # --- drums
            if name == "intro":
                if i >= 2:
                    notes += [Note("Drums", HAT, b0 + h, 0.25, int(rng.integers(28, 40))) for h in range(4)]
            elif name == "bridge" or last_bar:
                if not last_bar:
                    notes.append(Note("Drums", KICK, b0, 0.5, 90))
                    if rng.random() < 0.5:
                        notes.append(Note("Drums", KICK, b0 + 2.5, 0.5, 70))
                    notes.append(Note("Drums", RIM, b0 + 2, 0.25, 70))
                notes += [Note("Drums", HAT, b0 + h, 0.25, int(rng.integers(30, 45))) for h in range(4)]
            else:
                notes.append(Note("Drums", KICK, b0, 0.5, 100))
                notes.append(Note("Drums", KICK, b0 + 2.5, 0.5, 88))
                if rng.random() < 0.3:
                    notes.append(Note("Drums", KICK, b0 + 1.75, 0.5, 70))
                notes.append(Note("Drums", SNARE, b0 + 1, 0.5, int(rng.integers(78, 90))))
                notes.append(Note("Drums", SNARE, b0 + 3, 0.5, int(rng.integers(78, 90))))
                if rng.random() < 0.25:
                    notes.append(Note("Drums", SNARE, b0 + 2.75, 0.25, 34))
                for h in range(8):
                    if phrase_end and h == 7:
                        notes.append(Note("Drums", OPEN_HAT, b0 + 3.5, 0.5, 50))
                    elif rng.random() > 0.08:
                        notes.append(Note("Drums", HAT, b0 + h * 0.5, 0.25,
                                          int(rng.integers(50, 62) if h % 2 == 0 else rng.integers(32, 44))))

            # --- particle pings (ties the lo-fi track to the game's identity)
            if name in ("bridge", "return") and not last_bar:
                pool = [v + 24 for v in voicing]
                for s in range(8):
                    if rng.random() < (0.16 if name == "bridge" else 0.08):
                        notes.append(Note("Pings", int(rng.choice(pool)), b0 + s * 0.5, 0.5,
                                          int(rng.integers(45, 80))))
            bar_no += 1

        # --- lead melody, in 2-bar phrases
        if name in melody_plan:
            start_bar = bar_no - len(chords)
            for slot, ph in enumerate(melody_plan[name]):
                if ph is None:
                    continue
                for off, idx, ln in ph:
                    notes.append(Note("Lead", MELODY_SCALE[idx], (start_bar + slot * 2) * 4 + off, ln,
                                      int(rng.integers(60, 80))))

    return dict(name="lofi_lab_loop", bpm=80, length_beats=total_bars * 4, notes=notes, loop=True,
                tracks=["Keys", "Bass", "Lead", "Drums", "Pings"], swing=0.58, humanize=0.008,
                post=lofi_post, master_lowpass=7000)


# ---- biology (tidal): the BIOLOGY world theme (life starts in water; matches the BioSky
#      water concept). Calm, lush, melodic; in the spirit of 90s Rare / Nintendo water and
#      forest themes (wave-sequenced pads, harp and e-piano arpeggios,
#      a slow written melody, a turn to the relative minor). All material is original.
#      70 bpm, 44 bars (~151 s): Intro(4) A(8) A'(8, melody) B(8, C minor) Interlude(4)
#      A''(8, everything) Outro(4) -> wraps to Intro. Also exported as layer stems.

# (bass root, pad voicing). A = Eb Lydian (A natural), second half borrows Ab / Db colour.
TL_A = [(39, [51, 55, 58, 62, 65]),   # Ebmaj9
        (39, [53, 57, 60, 65, 67]),   # F(add9)/Eb - Lydian II over the tonic pedal
        (43, [55, 58, 62, 65, 69]),   # Gm9
        (36, [51, 55, 58, 62]),       # Cm9
        (44, [55, 58, 60, 63]),       # Abmaj9
        (41, [56, 60, 63, 67]),       # Fm9
        (37, [53, 56, 60, 63]),       # Dbmaj9 (bVII)
        (46, [56, 60, 63, 65, 67])]   # Bb13sus4 -> home
TL_B = [(36, [51, 55, 58, 62]),       # Cm9
        (44, [55, 58, 60, 63]),       # Abmaj9
        (46, [55, 58, 62, 65]),       # Ebmaj9/Bb
        (43, [53, 56, 60, 62]),       # G7sus4(b9)
        (36, [51, 55, 58, 62]),       # Cm9
        (44, [55, 58, 60, 63]),       # Abmaj9
        (41, [56, 60, 63, 67]),       # Fm9
        (46, [56, 60, 63, 65, 67])]   # Bb13sus4
TL_HOME = [TL_A[0], TL_A[1], TL_A[0], TL_A[7]]
TL_INTERLUDE = [TL_A[0], TL_A[1], TL_A[4], TL_A[7]]

# Written melodies: (bar, beat, pitch, length in beats). Bar -1 = pickup in the bar before.
# Rhythm vocabulary on purpose: dotted notes, 16th turns, triplets, syncopated long notes
# that land off the beat, pickups, and rests - never a run of even quarters.
T3 = 1 / 3
TL_MEL_A = [(-1, 3.5, 74, 0.5),                                            # pickup
            (0, 0, 79, 1.5), (0, 1.5, 77, 0.25), (0, 1.75, 75, 0.25), (0, 2, 74, 2),
            (1, 0.5, 72, 0.5), (1, 1, 74, 0.5), (1, 1.5, 81, 2.5),        # rest, then syncopated lift
            (2, 0, 79, 2), (2, 2, 81, 2 * T3), (2, 2 + 2 * T3, 79, 2 * T3), (2, 2 + 4 * T3, 77, 2 * T3),
            (3, 0, 75, 2.5), (3, 3, 79, 0.5), (3, 3.5, 82, 0.5),          # long, rest, pickup
            (4, 0, 84, 1), (4, 1, 82, 0.5), (4, 1.5, 79, 2.5),
            (5, 0, 80, 0.75), (5, 0.75, 79, 0.25), (5, 1, 77, 1.5), (5, 2.5, 75, 0.5), (5, 3, 72, 1),
            (6, 0, 77, 1.5), (6, 1.5, 80, 1), (6, 2.5, 79, 1.5),
            (7, 0, 77, 3)]                                                  # breathe
# Return: same opening, climbs higher in bar 3, and finally resolves home in bar 8.
TL_MEL_A3 = [(-1, 3.5, 74, 0.5),
             (0, 0, 79, 1.5), (0, 1.5, 77, 0.25), (0, 1.75, 75, 0.25), (0, 2, 74, 2),
             (1, 0.5, 72, 0.5), (1, 1, 74, 0.5), (1, 1.5, 81, 2.5),
             (2, 0, 82, 1.5), (2, 1.5, 81, 0.5), (2, 2, 79, 1),
             (2, 3, 77, T3), (2, 3 + T3, 79, T3), (2, 3 + 2 * T3, 77, T3),
             (3, 0, 79, 2.5), (3, 2.5, 77, 0.5), (3, 3, 79, 0.5), (3, 3.5, 82, 0.5),
             (4, 0, 84, 1), (4, 1, 82, 0.5), (4, 1.5, 79, 2.5),
             (5, 0, 80, 0.75), (5, 0.75, 79, 0.25), (5, 1, 77, 1.5), (5, 2.5, 75, 0.5), (5, 3, 72, 1),
             (6, 0, 77, 1.5), (6, 1.5, 80, 1), (6, 2.5, 79, 1.5),
             (7, 0, 77, 1.5), (7, 1.5, 79, 0.25), (7, 1.75, 77, 0.25), (7, 2, 75, 2)]
# Bridge: a counter-line over the minor turn, looser and more spacious.
TL_MEL_B = [(0, 0, 79, 1.5), (0, 1.5, 75, 0.5), (0, 2, 74, 2),
            (1, 0, 72, 3), (1, 3, 75, 0.5), (1, 3.5, 77, 0.5),
            (2, 0, 79, 1), (2, 1, 77, 0.5), (2, 1.5, 74, 2.5),
            (3, 1, 72, 0.5), (3, 1.5, 74, 0.5), (3, 2, 77, 1.5), (3, 3.5, 79, 0.5),
            (4, 0, 79, 2.5), (4, 2.5, 77, 0.25), (4, 2.75, 75, 0.25), (4, 3, 74, 1),
            (5, 0, 75, 1.5), (5, 1.5, 72, 2.5),
            (6, 0, 80, 0.75), (6, 0.75, 79, 0.25), (6, 1, 77, 1), (6, 2, 72, 0.5), (6, 2.5, 75, 1.5),
            (7, 0, 77, 3)]
# Harp tunes for the intro (foreshadows the melody's G-F-D opening) and the outro (an echo
# that slows down and settles, so the wrap back to the intro feels like a breath).
TL_HARP_INTRO = [(0, 0, 70, 0.5), (0, 0.5, 74, 0.5), (0, 1, 79, 2.5), (0, 3.5, 77, 0.5),
                 (1, 0, 77, 1), (1, 1, 72, 0.5), (1, 1.5, 81, 2.5),
                 (2, 0, 79, 0.75), (2, 0.75, 77, 0.25), (2, 1, 74, 1.5), (2, 2.5, 70, 0.5), (2, 3, 74, 1),
                 (3, 0, 72, 1.5), (3, 1.5, 75, 0.5), (3, 2, 77, 2)]
TL_HARP_OUTRO = [(0, 0, 79, 2), (0, 2, 77, 0.5), (0, 2.5, 74, 1.5),
                 (1, 0.5, 72, 0.5), (1, 1, 74, 0.5), (1, 1.5, 81, 2.5),
                 (2, 0, 79, 3),
                 (3, 0, 77, 4)]
# Flowing-but-uneven harp rhythm cells (offset, length) for the interlude arpeggios.
TL_HARP_CELLS = [[(0, 0.5), (0.5, 0.5), (1, 1), (2, 0.5), (2.5, 1.5)],
                 [(0, 1.5), (1.5, 0.5), (2, 0.5), (2.5, 0.5), (3, 1)],
                 [(0, 0.75), (0.75, 0.25), (1, 0.5), (1.5, 2.5)],
                 [(0, 0.5), (0.5, 0.5), (1, 0.5), (1.5, 0.5), (2, 2)]]
TL_LINES = {"a2": ("Lead", TL_MEL_A, 74), "b": ("Lead", TL_MEL_B, 58), "a3": ("Lead", TL_MEL_A3, 74),
            "intro": ("Harp", TL_HARP_INTRO, 64), "outro": ("Harp", TL_HARP_OUTRO, 60)}

TL_BASS_A = [[(0, 2.5, 0), (2.5, 0.5, 7), (3, 1.0, 12)],
             [(0, 3.5, 0), (3.5, 0.5, 7)],
             [(0, 1.5, 0), (1.5, 1.0, 12), (2.5, 1.5, 7)]]
TL_BASS_B = [(0, 1.0, 0), (1.5, 0.5, 12), (2, 1.0, 7), (3, 0.5, 12), (3.5, 0.5, 7)]

TIDAL_STEMS = {"pads": ["WavePad"], "arps": ["Harp", "EPiano", "Arp", "Pings"],
               "bass": ["Bass"], "melody": ["Lead"], "drums": ["Drums"]}


def _updown(pool: list[int]) -> list[int]:
    return pool + pool[-2:0:-1] if len(pool) > 2 else pool


def _line_notes(rng, track: str, line, sec_start: int, base_vel: int, grace: bool = False) -> list[Note]:
    """Place a written line (bar, beat, pitch, length) at a section start."""
    out, prev = [], None
    for bar, beat, pitch, ln in line:
        start = (sec_start + bar) * 4 + beat
        # light seeded variation on a repeat: a grace note from the previous pitch
        if grace and prev is not None and ln >= 1 and prev != pitch and rng.random() < 0.3:
            out.append(Note(track, prev, start - 0.125, 0.125, base_vel - 14))
        # accent the downbeats a little more than off-beat notes, for phrasing
        accent = 4 if beat % 1 == 0 else -4
        out.append(Note(track, pitch, start, ln, base_vel + accent + int(rng.integers(-4, 5))))
        prev = pitch
    return out


def tidal_lab(rng: np.random.Generator) -> dict:
    bpm = 70
    spb = 60 / bpm
    sections = [("intro", TL_HOME, {"pad", "harplow"}),
                ("a", TL_A, {"pad", "bass", "ep", "harp2"}),
                ("a2", TL_A, {"pad", "bass", "ep", "harp2"}),
                ("b", TL_B, {"pad", "bass", "arp", "drums", "pings"}),
                ("interlude", TL_INTERLUDE, {"pad", "harpcells", "pings"}),
                ("a3", TL_A, {"pad", "bass", "ep", "arp", "drums", "harp2"}),
                ("outro", TL_HOME, {"pad", "harplow"})]
    notes: list[Note] = []
    bar_no = 0
    for name, chords, parts in sections:
        sec_start = bar_no
        for i, (root, voicing) in enumerate(chords):
            b0 = bar_no * 4
            last_of_sec = i == len(chords) - 1

            if "pad" in parts:
                vel = 48 if name in ("intro", "outro") else 56
                notes += [Note("WavePad", p, b0, 4, vel) for p in voicing]

            if "harplow" in parts:                  # soft low plucks under the harp tune
                notes.append(Note("Harp", root + 12, b0, 2, int(rng.integers(40, 48))))
                notes.append(Note("Harp", root + 19, b0 + 2.5, 1.5, int(rng.integers(32, 40))))
            if "harpcells" in parts:
                pool = _updown(sorted({root + 24} | {v + 12 for v in voicing}))
                start = int(rng.integers(len(pool)))
                for s, (off, ln) in enumerate(TL_HARP_CELLS[int(rng.integers(len(TL_HARP_CELLS)))]):
                    notes.append(Note("Harp", pool[(start + s) % len(pool)], b0 + off, ln,
                                      int(rng.integers(48, 58)) + (10 if off == 0 else 0)))
            if "harp2" in parts:
                top = sorted(v + 12 for v in voicing)
                notes.append(Note("Harp", top[-1], b0, 1, int(rng.integers(42, 52))))
                notes.append(Note("Harp", top[len(top) // 2], b0 + 2, 1, int(rng.integers(36, 46))))

            if "ep" in parts:                      # rolling triplet arpeggio
                seq = _updown(sorted(voicing))
                for s in range(12):
                    notes.append(Note("EPiano", seq[(s + i * 12) % len(seq)], b0 + s / 3, 1.0,
                                      int(rng.integers(38, 50)) + (8 if s % 3 == 0 else 0)))

            if "arp" in parts:                     # steady 16th ostinato
                pool = sorted(v + 12 for v in voicing)
                steps = [0, 2, 1, 3, 2, 1, 3, 2]
                soft = 10 if name == "a3" else 0
                for s in range(16):
                    notes.append(Note("Arp", pool[steps[s % 8] % len(pool)], b0 + s * 0.25, 0.3,
                                      48 - soft + (14 if s % 4 == 0 else 0) + int(rng.integers(-4, 5))))

            if "bass" in parts:
                pattern = TL_BASS_B if name == "b" else TL_BASS_A[int(rng.integers(len(TL_BASS_A)))]
                if last_of_sec and name != "b":
                    pattern = [(0, 4.0, 0)]
                for off, ln, iv in pattern:
                    notes.append(Note("Bass", root + iv, b0 + off, ln, int(rng.integers(72, 86))))

            if "drums" in parts:
                notes.append(Note("Drums", KICK, b0, 0.5, 72))
                if not last_of_sec:
                    notes.append(Note("Drums", KICK, b0 + 2.5, 0.5, 55))
                notes.append(Note("Drums", RIM, b0 + 1, 0.25, 44))
                notes.append(Note("Drums", RIM, b0 + 3, 0.25, 50))
                accents = [34, 18, 26, 18]
                for s in range(16):
                    if i % 4 == 3 and s == 14:
                        notes.append(Note("Drums", OPEN_HAT, b0 + 3.5, 0.5, 34))
                    elif s < 14 or i % 4 != 3:
                        if rng.random() > 0.1:
                            notes.append(Note("Drums", HAT, b0 + s * 0.25, 0.2,
                                              accents[s % 4] + int(rng.integers(-3, 4))))

            if "pings" in parts:
                pool = [v + 24 for v in voicing]
                for s in range(8):
                    if rng.random() < (0.10 if name == "b" else 0.16):
                        notes.append(Note("Pings", int(rng.choice(pool)), b0 + s * 0.5, 0.5,
                                          int(rng.integers(40, 72))))
            bar_no += 1

        if name in TL_LINES:
            track, line, base_vel = TL_LINES[name]
            notes += _line_notes(rng, track, line, sec_start, base_vel, grace=name == "a3")

    loop_len = int(bar_no * 4 * spb * SR)
    bus_fx = {"WavePad": lambda b: chorus(lowpass(b, 2400), loop_len, depth=0.003, mix=0.6),
              "EPiano": lambda b: chorus(b, loop_len, rate=0.4, depth=0.0018, mix=0.45),
              "Lead": lambda b: pingpong(b, 0.75 * spb, fb=0.45, mix=0.3),
              "Arp": lambda b: pingpong(lowpass(b, 5000), 0.75 * spb, fb=0.35, mix=0.25)}
    return dict(name="biology_tidal_loop", bpm=bpm, length_beats=bar_no * 4, notes=notes, loop=True,
                tracks=["WavePad", "Harp", "EPiano", "Arp", "Bass", "Lead", "Drums", "Pings"],
                instruments=TIDAL_INSTRUMENTS, bus_fx=bus_fx, stems=TIDAL_STEMS,
                reverb_send={"WavePad": 0.6, "Harp": 0.5, "EPiano": 0.45, "Arp": 0.35, "Bass": 0.08,
                             "Lead": 0.5, "Drums": 0.12, "Pings": 0.75},
                pan={"Bass": 0.5, "Lead": 0.55, "Drums": 0.5},
                rt60=5.5, reverb_length=7.0, tail=12.0, master_lowpass=10000)


# ---- physics (drift): the PHYSICS world theme - the first music every player hears.
#      Spacey but calming, to match the space sky: E Lydian (the bright raised 4th, A#),
#      66 bpm, no drums. Wave pad + high shimmer, glass-bell "orbit" arpeggios on a dotted-8th
#      pulse with cascading echoes, pure sub bass, a breathy lead with long echoes, particle
#      pings. The bridge lifts to borrowed C and D major (bVI / bVII) for a sense of awe.
#      44 bars (~160 s): Intro(4) A(8) A'(8, melody) B(8) Interlude(4) A''(8) Outro(4).

PH_A = [(40, [56, 59, 63, 66]),       # Emaj9
        (40, [58, 61, 66, 68]),       # F#(add9)/E - Lydian II over the tonic pedal
        (40, [56, 59, 63, 66]),       # Emaj9
        (40, [58, 61, 66, 68]),       # F#/E
        (37, [52, 56, 59, 63]),       # C#m9
        (44, [54, 59, 63, 68]),       # G#m7
        (45, [56, 59, 61, 64]),       # Amaj9 (borrowed natural 4th, a moment of warmth)
        (47, [54, 59, 61, 64])]       # Bsus4(add9) -> home
PH_B = [(36, [52, 55, 59, 62]),       # Cmaj9 (bVI)
        (38, [54, 57, 61, 64]),       # Dmaj9 (bVII)
        (44, [56, 59, 63, 66]),       # Emaj9/G#
        (37, [52, 56, 59, 63]),       # C#m9
        (36, [55, 59, 62, 66]),       # Cmaj9#11
        (38, [54, 57, 61, 64]),       # Dmaj9
        (45, [56, 59, 61, 64]),       # Amaj9
        (47, [54, 59, 61, 64])]       # Bsus4(add9)
PH_INTRO = [PH_A[0], PH_A[1], PH_A[4], PH_A[7]]
PH_INTERLUDE = [PH_A[0], PH_A[1], PH_B[0], PH_A[7]]
PH_OUTRO = [PH_A[0], PH_A[1], PH_A[0], PH_A[1]]          # hovers, then the intro lands on E

PH_MEL_A = [(-1, 3.5, 71, 0.5),
            (0, 0, 83, 2.5), (0, 2.5, 80, 0.5), (0, 3, 78, 1),               # leap up a 6th
            (1, 0, 82, 1.5), (1, 1.5, 80, 0.25), (1, 1.75, 78, 0.25), (1, 2, 73, 2),   # the #4
            (2, 0.5, 75, 0.5), (2, 1, 78, 0.5), (2, 1.5, 83, 2.5),
            (3, 0, 85, 1), (3, 1, 82, 2),
            (4, 0, 80, 1.5), (4, 1.5, 83, 0.5), (4, 2, 88, 2),                # peak
            (5, 0, 87, 0.75), (5, 0.75, 85, 0.25), (5, 1, 83, 1.5), (5, 2.5, 78, 1.5),
            (6, 0, 80, 2 * T3), (6, 2 * T3, 83, 2 * T3), (6, 4 * T3, 85, 2 * T3), (6, 2, 83, 2),
            (7, 0, 78, 3)]
PH_MEL_A3 = (PH_MEL_A[:8]
             + [(2, 0.5, 78, 0.5), (2, 1, 83, 0.5), (2, 1.5, 88, 2.5),        # climbs higher
                (3, 0, 87, 1), (3, 1, 85, 0.5), (3, 1.5, 82, 2)]
             + PH_MEL_A[13:24]
             + [(7, 0, 78, 1.5), (7, 1.5, 80, 0.25), (7, 1.75, 78, 0.25), (7, 2, 76, 2)])  # home
PH_MEL_B = [(0, 0, 83, 1.5), (0, 1.5, 79, 0.5), (0, 2, 76, 2),
            (1, 0.5, 78, 0.5), (1, 1, 81, 0.5), (1, 1.5, 85, 2.5),
            (2, 0, 83, 3), (2, 3.5, 80, 0.5),
            (3, 0, 76, 1.5), (3, 1.5, 75, 0.5), (3, 2, 80, 2),
            (4, 0, 78, 1), (4, 1, 79, 0.5), (4, 1.5, 83, 2.5),                # F# = the #11
            (5, 0, 81, 0.75), (5, 0.75, 78, 0.25), (5, 1, 76, 1.5), (5, 2.5, 85, 1.5),
            (6, 0, 83, 2), (6, 2, 80, 0.5), (6, 2.5, 76, 1.5),
            (7, 0, 78, 3)]
PH_BELL_INTRO = [(0, 0, 83, 1.5), (0, 1.5, 80, 0.5), (0, 2, 78, 2),
                 (1, 1, 82, 1.5), (1, 2.5, 85, 1.5),
                 (2, 0, 83, 0.75), (2, 0.75, 80, 0.25), (2, 1, 76, 3),
                 (3, 0.5, 78, 0.5), (3, 1, 83, 1), (3, 2, 78, 2)]
PH_BELL_OUTRO = [(0, 0, 83, 2), (0, 2, 80, 0.5), (0, 2.5, 78, 1.5),
                 (1, 0.5, 82, 3.5),
                 (2, 0, 80, 3),
                 (3, 0, 78, 4)]
PH_LINES = {"a2": ("Lead", PH_MEL_A, 72), "b": ("Lead", PH_MEL_B, 62), "a3": ("Lead", PH_MEL_A3, 72),
            "intro": ("Bells", PH_BELL_INTRO, 62), "outro": ("Bells", PH_BELL_OUTRO, 58)}
PH_ORBIT = [0, 0.75, 1.5, 2.25, 3]                       # dotted-8th pulse, resets each bar
PHYSICS_STEMS = {"pads": ["WavePad", "Shimmer"], "bells": ["Bells", "Pings"], "bass": ["Bass"],
                 "melody": ["Lead"], "pulse": ["Pulse"]}


def physics_drift(rng: np.random.Generator) -> dict:
    bpm = 66
    spb = 60 / bpm
    sections = [("intro", PH_INTRO, {"pad", "shimmer"}),
                ("a", PH_A, {"pad", "bass", "orbit"}),
                ("a2", PH_A, {"pad", "shimmer", "bass", "orbit"}),
                ("b", PH_B, {"pad", "shimmer", "bass", "pulse", "pings"}),
                ("interlude", PH_INTERLUDE, {"pad", "shimmer", "pings"}),
                ("a3", PH_A, {"pad", "shimmer", "bass", "orbit", "pulse", "pings"}),
                ("outro", PH_OUTRO, {"pad", "shimmer"})]
    notes: list[Note] = []
    bar_no = 0
    for name, chords, parts in sections:
        sec_start = bar_no
        for i, (root, voicing) in enumerate(chords):
            b0 = bar_no * 4
            if "pad" in parts:
                vel = 50 if name in ("intro", "outro", "interlude") else 56
                notes += [Note("WavePad", p, b0, 4, vel) for p in voicing]
            if "shimmer" in parts:                 # airy octaves above the pad
                notes += [Note("Shimmer", p + 24, b0, 4, 30) for p in sorted(voicing)[-2:]]
            if "bass" in parts:
                notes.append(Note("Bass", root, b0, 4, int(rng.integers(66, 76))))
            if "orbit" in parts:
                pool = _updown(sorted(v + 12 for v in voicing))
                start = int(rng.integers(len(pool)))
                for s, off in enumerate(PH_ORBIT):
                    notes.append(Note("Bells", pool[(start + s) % len(pool)], b0 + off, 0.75,
                                      int(rng.integers(34, 44)) + (8 if s == 0 else 0)))
            if "pulse" in parts:                   # a faint pulsar shimmer of 16ths
                pool = sorted(v + 12 for v in voicing)
                steps = [0, 2, 1, 3, 2, 1, 3, 2]
                for s in range(16):
                    notes.append(Note("Pulse", pool[steps[s % 8] % len(pool)], b0 + s * 0.25, 0.3,
                                      30 + (10 if s % 4 == 0 else 0) + int(rng.integers(-3, 4))))
            if "pings" in parts:
                pool = [v + 24 for v in voicing]
                for s in range(8):
                    if rng.random() < (0.14 if name == "interlude" else 0.08):
                        notes.append(Note("Pings", int(rng.choice(pool)), b0 + s * 0.5, 0.5,
                                          int(rng.integers(38, 66))))
            bar_no += 1
        if name in PH_LINES:
            track, line, base_vel = PH_LINES[name]
            notes += _line_notes(rng, track, line, sec_start, base_vel, grace=name == "a3")

    loop_len = int(bar_no * 4 * spb * SR)
    bus_fx = {"WavePad": lambda b: chorus(lowpass(b, 2000), loop_len, depth=0.0035, mix=0.6),
              "Shimmer": lambda b: chorus(lowpass(b, 6000), loop_len, rate=0.15, depth=0.004, mix=0.7),
              "Bells": lambda b: pingpong(b, 0.75 * spb, fb=0.5, mix=0.4, taps=6),
              "Lead": lambda b: pingpong(chorus(b, loop_len, rate=0.3, depth=0.0015, mix=0.3),
                                         1.5 * spb, fb=0.5, mix=0.35, taps=5),
              "Pulse": lambda b: lowpass(b, 3000)}
    return dict(name="physics_drift_loop", bpm=bpm, length_beats=bar_no * 4, notes=notes, loop=True,
                tracks=["WavePad", "Shimmer", "Bells", "Pulse", "Bass", "Lead", "Pings"],
                instruments=PHYSICS_INSTRUMENTS, bus_fx=bus_fx, stems=PHYSICS_STEMS,
                reverb_send={"WavePad": 0.65, "Shimmer": 1.0, "Bells": 0.6, "Pulse": 0.5, "Bass": 0.05,
                             "Lead": 0.6, "Pings": 0.8},
                pan={"Bass": 0.5, "Lead": 0.5},
                rt60=7.0, reverb_length=9.0, tail=14.0, master_lowpass=11000)


# ---- chemistry (storm): the CHEMISTRY world theme - storm sky and growing crystals.
#      Stickerbush-style but calm: D Dorian (minor with a warm raised 6th), 80 bpm, a steady
#      16th synth arpeggio whose filter slowly opens and closes, a dreamy soft lead, a light
#      half-time beat, crystal-mallet "growth" flourishes, and a soft rain + distant thunder bed.
#      48 bars (144 s): Intro(8, filter opening) A(8) A'(8, melody) B(8, relative-major lift)
#      Interlude(4) A''(8) Outro(4).

CH_A = [(38, [53, 57, 60, 64]),       # Dm9
        (43, [53, 57, 59, 64]),       # G13 - the Dorian major IV (B natural)
        (38, [53, 57, 60, 64]),       # Dm9
        (43, [53, 57, 59, 64]),       # G13
        (41, [57, 60, 64, 67]),       # Fmaj9
        (36, [55, 60, 62, 64]),       # C(add9)
        (46, [57, 60, 62, 65]),       # Bbmaj9 (borrowed bVI)
        (45, [55, 59, 62, 64])]       # A7sus4(9) -> home
CH_B = [(41, [57, 60, 64, 67]),       # Fmaj9
        (40, [55, 59, 62, 64]),       # Em7(11)
        (38, [53, 57, 60, 64]),       # Dm9
        (36, [52, 55, 59, 62]),       # Cmaj9
        (46, [57, 60, 62, 65]),       # Bbmaj9
        (45, [55, 59, 60, 64]),       # Am9
        (43, [53, 57, 58, 62]),       # Gm9 (borrowed minor iv - bittersweet)
        (45, [55, 59, 62, 64])]       # A7sus4(9)
CH_INTRO = [CH_A[0], CH_A[1]] * 4
CH_INTERLUDE = [CH_A[4], CH_A[5], CH_A[6], CH_A[7]]
CH_OUTRO = [CH_A[0], CH_A[1], CH_A[0], CH_A[7]]

CH_MEL_A = [(-1, 3, 69, 0.5), (-1, 3.5, 74, 0.5),
            (0, 0, 81, 2.5), (0, 2.5, 79, 0.5), (0, 3, 77, 1),
            (1, 0, 76, 1.5), (1, 1.5, 74, 0.25), (1, 1.75, 76, 0.25), (1, 2, 83, 2),     # the Dorian B
            (2, 0.5, 81, 0.5), (2, 1, 84, 0.5), (2, 1.5, 81, 2.5),
            (3, 0, 79, 2 * T3), (3, 2 * T3, 81, 2 * T3), (3, 4 * T3, 83, 2 * T3), (3, 2, 81, 1.5), (3, 3.5, 84, 0.5),
            (4, 0, 84, 1), (4, 1, 81, 0.5), (4, 1.5, 79, 2.5),
            (5, 0, 79, 0.75), (5, 0.75, 76, 0.25), (5, 1, 74, 1.5), (5, 2.5, 76, 0.5), (5, 3, 79, 1),
            (6, 0, 81, 2), (6, 2, 77, 0.5), (6, 2.5, 74, 1.5),
            (7, 0, 76, 3)]
CH_MEL_A3 = (CH_MEL_A[:9]
             + [(2, 0.5, 84, 0.5), (2, 1, 86, 0.5), (2, 1.5, 84, 1.5), (2, 3, 81, 1),        # climbs higher
                (3, 0, 83, 1.5), (3, 1.5, 81, 0.25), (3, 1.75, 79, 0.25), (3, 2, 81, 1.5), (3, 3.5, 84, 0.5)]
             + CH_MEL_A[17:28]
             + [(7, 0, 76, 1.5), (7, 1.5, 79, 0.25), (7, 1.75, 76, 0.25), (7, 2, 74, 2)])    # home
CH_MEL_B = [(0, 0, 84, 1.5), (0, 1.5, 81, 0.5), (0, 2, 79, 2),
            (1, 0.5, 76, 0.5), (1, 1, 79, 0.5), (1, 1.5, 83, 2.5),
            (2, 0, 81, 1), (2, 1, 77, 0.5), (2, 1.5, 76, 2.5),
            (3, 0.5, 74, 0.5), (3, 1, 76, 0.5), (3, 1.5, 79, 1), (3, 2.5, 83, 1.5),
            (4, 0, 86, 1.5), (4, 1.5, 84, 0.5), (4, 2, 81, 2),                               # peak
            (5, 0, 83, 0.75), (5, 0.75, 81, 0.25), (5, 1, 79, 1.5), (5, 2.5, 76, 1.5),
            (6, 0, 74, 2 * T3), (6, 2 * T3, 77, 2 * T3), (6, 4 * T3, 81, 2 * T3), (6, 2, 82, 2),  # Bb
            (7, 0, 81, 3)]
CH_MALLET_INTRO = [(4, 0, 81, 1.5), (4, 1.5, 79, 0.5), (4, 2, 77, 2),
                   (5, 1, 76, 1), (5, 2, 83, 2),
                   (6, 0, 81, 0.75), (6, 0.75, 79, 0.25), (6, 1, 74, 3),
                   (7, 0.5, 76, 0.5), (7, 1, 77, 1), (7, 2, 79, 2)]
CH_MALLET_OUTRO = [(0, 0, 81, 2), (0, 2, 79, 0.5), (0, 2.5, 77, 1.5),
                   (1, 0.5, 83, 3.5), (2, 0, 81, 3), (3, 0, 76, 4)]
CH_LINES = {"a2": ("Lead", CH_MEL_A, 70), "b": ("Lead", CH_MEL_B, 70), "a3": ("Lead", CH_MEL_A3, 70),
            "intro": ("Mallet", CH_MALLET_INTRO, 64), "outro": ("Mallet", CH_MALLET_OUTRO, 60)}
CH_BASS = [[(0, 1.5, 0), (1.5, 0.5, 12), (2, 1.0, 0), (3, 0.5, 7), (3.5, 0.5, 12)],
           [(0, 2.5, 0), (2.5, 0.5, 7), (3, 1.0, 12)],
           [(0, 1.0, 0), (1.5, 1.0, 0), (2.5, 0.5, 12), (3, 1.0, 7)]]
CHEMISTRY_STEMS = {"pads": ["WavePad"], "arp": ["Arp"], "crystals": ["Mallet"], "bass": ["Bass"],
                   "melody": ["Lead"], "drums": ["Drums"], "rain": ["Rain"]}


def rain_texture(loop_len: int, rng) -> np.ndarray:
    """Soft rain bed + droplets + a few distant thunder rolls. Built circularly (FFT filters
    wrap, thunder tails are rolled around) so it loops without a seam."""
    n = loop_len
    bed = np.stack([_band(rng.standard_normal(n), 500, 8000) for _ in range(2)], axis=1)
    bed = bed / np.abs(bed).max() * 0.05
    drops = np.zeros((n, 2))
    for c in range(2):
        pos = rng.integers(0, n, int(n / SR * 35))
        drops[pos, c] = rng.exponential(1.0, len(pos)) * rng.choice([-1, 1], len(pos))
        drops[:, c] = _band(drops[:, c], 2000, 7000)
    drops = drops / np.abs(drops).max() * 0.08
    thunder = np.zeros(n)
    for _ in range(3):
        ln = int(6 * SR)
        t = np.arange(ln) / SR
        roll = _band(rng.standard_normal(ln), 30, 180) * np.minimum(1, t / 0.6) * np.exp(-t / 1.8)
        roll *= 1 + 0.6 * np.sin(2 * np.pi * rng.uniform(1.5, 3) * t)       # rumble flutter
        seg = np.zeros(n)
        seg[:ln] = roll / (np.abs(roll).max() + 1e-9) * rng.uniform(0.12, 0.2)
        thunder += np.roll(seg, int(rng.integers(0, n)))
    return bed + drops + np.stack([thunder * 0.9, thunder], axis=1)


def sweep(x: np.ndarray, loop_len: int, lo: float, hi: float, cycles: int) -> np.ndarray:
    """Slow filter sweep (crossfade between a dark and a bright lowpass). Whole LFO cycles
    over the loop, starting dark, so the loop opens up from its first bar and stays seamless."""
    a = 0.5 - 0.5 * np.cos(2 * np.pi * cycles * np.arange(x.shape[0]) / loop_len)
    return lowpass(x, lo) * (1 - a)[:, None] + lowpass(x, hi) * a[:, None]


def chemistry_storm(rng: np.random.Generator) -> dict:
    bpm = 80
    spb = 60 / bpm
    sections = [("intro", CH_INTRO, {"pad", "arp"}),
                ("a", CH_A, {"pad", "arp", "bass", "crystals"}),
                ("a2", CH_A, {"pad", "arp", "bass", "drums", "crystals"}),
                ("b", CH_B, {"pad", "arp", "bass", "drums", "crystals"}),
                ("interlude", CH_INTERLUDE, {"pad", "arp", "crystals"}),
                ("a3", CH_A, {"pad", "arp", "bass", "drums", "crystals"}),
                ("outro", CH_OUTRO, {"pad", "arp"})]
    notes: list[Note] = []
    bar_no = 0
    for name, chords, parts in sections:
        sec_start = bar_no
        for i, (root, voicing) in enumerate(chords):
            b0 = bar_no * 4
            last_of_sec = i == len(chords) - 1
            if "pad" in parts:
                vel = 46 if name in ("intro", "outro", "interlude") else 54
                notes += [Note("WavePad", p, b0, 4, vel) for p in voicing]
            if "arp" in parts:
                pool = sorted(v + 12 for v in voicing)
                steps = [0, 2, 1, 3, 2, 1, 3, 2]
                soft = 8 if name in ("intro", "interlude", "outro") else 0
                for s in range(16):
                    notes.append(Note("Arp", pool[steps[s % 8] % len(pool)], b0 + s * 0.25, 0.3,
                                      50 - soft + (14 if s % 4 == 0 else 0) + int(rng.integers(-4, 5))))
            if "bass" in parts:
                pattern = CH_BASS[int(rng.integers(len(CH_BASS)))]
                if name == "b":
                    pattern = [(0, 3.0, 0), (3, 1.0, 7)]
                for off, ln, iv in pattern:
                    notes.append(Note("Bass", root + iv, b0 + off, ln, int(rng.integers(70, 84))))
            if "drums" in parts:                   # light half-time beat
                notes.append(Note("Drums", KICK, b0, 0.5, 64))
                if not last_of_sec:
                    notes.append(Note("Drums", KICK, b0 + 2.5, 0.5, 50))
                if rng.random() < 0.3:
                    notes.append(Note("Drums", KICK, b0 + 1.75, 0.5, 40))
                notes.append(Note("Drums", SNARE, b0 + 2, 0.5, 46))
                if rng.random() < 0.3:
                    notes.append(Note("Drums", SNARE, b0 + 3.75, 0.25, 20))
                accents = [30, 16, 22, 16]
                for s in range(16):
                    if last_of_sec and s == 14:
                        notes.append(Note("Drums", OPEN_HAT, b0 + 3.5, 0.5, 30))
                    elif not (last_of_sec and s == 15) and rng.random() > 0.12:
                        notes.append(Note("Drums", HAT, b0 + s * 0.25, 0.2, accents[s % 4] + int(rng.integers(-3, 4))))
            if "crystals" in parts and rng.random() < (0.5 if name == "interlude" else 0.3):
                # a crystal "growing": a quick rising figure through the chord, high up
                pool = sorted({v + 24 for v in voicing} | {v + 12 for v in voicing[-2:]})
                k = int(rng.integers(3, 5))
                at = b0 + float(rng.choice([0.5, 1.5, 2.5]))
                first = int(rng.integers(0, max(1, len(pool) - k)))
                for j in range(k):
                    notes.append(Note("Mallet", pool[min(first + j, len(pool) - 1)], at + j * 0.25, 0.5,
                                      int(rng.integers(36, 50)) + j * 4))
            bar_no += 1
        if name in CH_LINES:
            track, line, base_vel = CH_LINES[name]
            notes += _line_notes(rng, track, line, sec_start, base_vel, grace=name == "a3")

    loop_len = int(bar_no * 4 * spb * SR)
    bus_fx = {"WavePad": lambda b: chorus(lowpass(b, 2200), loop_len, depth=0.003, mix=0.55),
              "Arp": lambda b: pingpong(sweep(b, loop_len, 700, 6000, 3), 0.75 * spb, fb=0.35, mix=0.25),
              "Lead": lambda b: pingpong(chorus(b, loop_len, rate=0.35, depth=0.002, mix=0.4),
                                         0.75 * spb, fb=0.45, mix=0.3),
              "Mallet": lambda b: pingpong(b, 0.5 * spb, fb=0.4, mix=0.3)}
    return dict(name="chemistry_storm_loop", bpm=bpm, length_beats=bar_no * 4, notes=notes, loop=True,
                tracks=["WavePad", "Arp", "Mallet", "Bass", "Lead", "Drums"],
                textures={"Rain": rain_texture},
                instruments=CHEMISTRY_INSTRUMENTS, bus_fx=bus_fx, stems=CHEMISTRY_STEMS,
                reverb_send={"WavePad": 0.6, "Arp": 0.35, "Mallet": 0.6, "Bass": 0.06, "Lead": 0.5,
                             "Drums": 0.15, "Rain": 0.2},
                pan={"Bass": 0.5, "Lead": 0.5, "Drums": 0.5},
                rt60=5.0, reverb_length=7.0, tail=12.0, master_lowpass=11000)


# ---- engineering (quarry): the ENGINEERING world theme - the crew world, a quarry where hired
#      workers mine ore, smelt metal and build up to a Dyson Sphere. Dark, echoing and deep
#      underground but warm: G Aeolian, 70 bpm, soft wave pads over a cavernous drone, a gentle
#      syncopated pluck pulse, a lonely singing (vowel-formant) lead with long echoes, a vibraphone-
#      like metal mallet, distant pick / hammer clinks, and a cave bed (rumble, far machinery chug,
#      water drips). The bridge lifts to the relative major side (Eb - F - Bb) and a bright #11.
#      All material is original. 44 bars (~151 s): Intro(4) A(8) A'(8, melody) B(8, lift)
#      Interlude(4) A''(8) Outro(4) -> wraps to Intro. Also exported as layer stems.

EN_A = [(43, [50, 53, 57, 58, 62]),   # Gm9
        (39, [51, 55, 58, 62, 65]),   # Ebmaj9
        (36, [51, 55, 58, 62, 65]),   # Cm11 (9)
        (38, [55, 57, 60, 65]),       # Dm7(11) - the Aeolian minor v, no leading tone yet
        (46, [50, 53, 57, 60]),       # Bbmaj9
        (41, [57, 60, 65, 67]),       # F6/9
        (39, [55, 58, 62, 65]),       # Ebmaj9
        (38, [55, 57, 60, 63])]       # D7sus4(b9) -> home
EN_B = [(39, [55, 58, 62, 65]),       # Ebmaj9
        (41, [57, 60, 62, 67]),       # F6/9
        (46, [57, 60, 62, 65]),       # Bbmaj9
        (43, [53, 57, 58, 62]),       # Gm9
        (36, [51, 55, 58, 62]),       # Cm9
        (41, [55, 58, 60, 63]),       # F7sus4(9)
        (39, [55, 57, 58, 62]),       # Ebmaj9#11 - the lift
        (38, [55, 57, 60, 63])]       # D7sus4(b9)
EN_INTRO = [EN_A[0], EN_A[1], EN_A[0], EN_A[7]]
EN_INTERLUDE = [EN_A[4], EN_A[5], EN_A[6], EN_A[7]]
EN_OUTRO = [EN_A[0], EN_A[1], EN_B[4], EN_A[7]]

EN_MEL_A = [(-1, 3.5, 69, 0.5),                                                     # pickup
            (0, 0, 74, 1.5), (0, 1.5, 77, 0.5), (0, 2, 79, 2),                       # D . F G -
            (1, 0, 79, 0.75), (1, 0.75, 77, 0.25), (1, 1, 75, 2), (1, 3.5, 74, 0.5),
            (2, 0, 72, 2.5), (2, 2.5, 70, 0.5), (2, 3, 72, T3), (2, 3 + T3, 74, T3), (2, 3 + 2 * T3, 75, T3),
            (3, 0, 77, 3), (3, 3.5, 74, 0.5),                                          # long, breathe, pickup
            (4, 0, 81, 1.5), (4, 1.5, 79, 0.5), (4, 2, 77, 1.5), (4, 3.5, 79, 0.5),
            (5, 0, 81, 0.5), (5, 0.5, 84, 2), (5, 2.5, 81, 0.25), (5, 2.75, 79, 0.25), (5, 3, 77, 1),
            (6, 0, 79, 2 * T3), (6, 2 * T3, 77, 2 * T3), (6, 4 * T3, 75, 2 * T3), (6, 2, 74, 1.5), (6, 3.5, 75, 0.5),
            (7, 0, 74, 3)]                                                             # hangs on the dominant
# Return: same opening, climbs to the high D in bar 5, and settles on G at the end.
EN_MEL_A3 = (EN_MEL_A[:15]
             + [(4, 0, 82, 1.5), (4, 1.5, 81, 0.5), (4, 2, 86, 2),
                (5, 0, 84, 0.75), (5, 0.75, 82, 0.25), (5, 1, 81, 1.5), (5, 2.5, 77, 0.5), (5, 3, 79, 1)]
             + EN_MEL_A[24:29]
             + [(7, 0, 74, 1.5), (7, 1.5, 72, 0.25), (7, 1.75, 70, 0.25), (7, 2, 67, 2)])
EN_MEL_B = [(0, 0, 79, 1.5), (0, 1.5, 82, 0.5), (0, 2, 86, 2),                     # lift to the maj7
            (1, 0.5, 84, 0.5), (1, 1, 81, 0.5), (1, 1.5, 79, 2.5),
            (2, 0, 77, 1), (2, 1, 81, 0.5), (2, 1.5, 82, 2.5),
            (3, 0, 81, 0.75), (3, 0.75, 79, 0.25), (3, 1, 74, 3),
            (4, 0, 75, 1.5), (4, 1.5, 79, 0.5), (4, 2, 84, 2),
            (5, 0, 82, 2 * T3), (5, 2 * T3, 84, 2 * T3), (5, 4 * T3, 82, 2 * T3), (5, 2, 79, 1.5), (5, 3.5, 77, 0.5),
            (6, 0, 81, 2.5), (6, 2.5, 79, 0.5), (6, 3, 81, 0.5), (6, 3.5, 82, 0.5),  # the bright #11
            (7, 0, 81, 3)]
EN_MALLET_INTRO = [(0, 0.5, 74, 1), (0, 1.5, 77, 0.5), (0, 2, 79, 2),
                   (1, 0, 77, 0.75), (1, 0.75, 75, 0.25), (1, 1, 74, 3),
                   (2, 0.5, 70, 0.5), (2, 1, 72, 0.5), (2, 1.5, 74, 2.5),
                   (3, 0, 72, 1.5), (3, 1.5, 69, 2.5)]
EN_MALLET_OUTRO = [(0, 0, 79, 2), (0, 2, 77, 0.5), (0, 2.5, 74, 1.5),
                   (1, 0.5, 75, 3.5),
                   (2, 0, 74, 1.5), (2, 1.5, 72, 0.5), (2, 2, 70, 2),
                   (3, 0, 69, 4)]
EN_LINES = {"a2": ("Lead", EN_MEL_A, 72), "b": ("Lead", EN_MEL_B, 70), "a3": ("Lead", EN_MEL_A3, 72),
            "intro": ("Mallet", EN_MALLET_INTRO, 60), "outro": ("Mallet", EN_MALLET_OUTRO, 56)}
# Gentle pulse: a syncopated pluck figure (offset, length, chord-pool index) - never even quarters.
EN_PULSE = [[(0, 0.5, 0), (0.75, 0.25, 2), (1.5, 0.5, 1), (2.5, 0.5, 0), (3, 0.25, 2), (3.5, 0.5, 3)],
            [(0, 0.75, 0), (0.75, 0.5, 1), (1.5, 0.5, 2), (2.5, 0.25, 1), (2.75, 0.5, 3), (3.5, 0.5, 2)]]
EN_BASS = [[(0, 2.5, 0), (2.5, 0.5, 7), (3, 1.0, 0)],
           [(0, 3.5, 0), (3.5, 0.5, -5)],
           [(0, 1.5, 0), (2, 0.5, 12), (2.5, 1.5, 7)]]
# Distant pick / hammer strikes: (offset) cells; some strikes drop out at random.
EN_CLINK_CELLS = [[0, 1.5], [0.5, 2, 2.75], [0, 0.75, 2.5], [1, 3.5]]
ENGINEERING_STEMS = {"pads": ["WavePad", "Shimmer", "Drone"], "mallet": ["Mallet"], "pulse": ["Pulse"],
                     "bass": ["Bass"], "melody": ["Lead"], "perc": ["Drums", "Clink"], "cave": ["Cave"]}


def cave_texture(loop_len: int, rng) -> np.ndarray:
    """Underground bed: deep rumble that swells, a far-off machinery chug, faint room tone and
    water drips. Built circularly (FFT filters wrap, LFOs make whole cycles over the loop, drips
    wrap around the end), so it loops without a seam."""
    n = loop_len
    secs = n / SR
    i = np.arange(n)
    swell = 1 + 0.35 * np.sin(2 * np.pi * 3 * i / n)
    rumble = np.stack([_band(rng.standard_normal(n), 25, 110) for _ in range(2)], axis=1)
    rumble = rumble / np.abs(rumble).max() * 0.09 * swell[:, None]
    room = np.stack([_band(rng.standard_normal(n), 150, 900) for _ in range(2)], axis=1)
    room = room / np.abs(room).max() * 0.012
    chug_f = max(1, round(1.4 * secs)) / secs           # slow, irregular-feeling mechanical chug
    chug = 0.5 + 0.5 * np.sin(2 * np.pi * chug_f * i / SR)
    chug = chug ** 6 * (0.6 + 0.4 * np.sin(2 * np.pi * max(1, round(0.07 * secs)) / secs * i / SR))
    machine = _band(rng.standard_normal(n), 180, 600)
    machine = machine / np.abs(machine).max() * 0.03 * chug
    drips = np.zeros((n, 2))
    ln = int(0.15 * SR)
    t = np.arange(ln) / SR
    for _ in range(int(secs / 2.2)):
        f0 = rng.uniform(900, 2200)
        freq = f0 * (1 + 0.8 * (1 - np.exp(-t / 0.012)))  # the rising "plip" of a water drop
        drop = np.sin(2 * np.pi * np.cumsum(freq) / SR) * np.exp(-t / 0.03) * np.minimum(1, t / 0.001)
        idx = (int(rng.integers(0, n)) + np.arange(ln)) % n
        pan, amp = rng.uniform(0.1, 0.9), rng.uniform(0.02, 0.06)
        drips[idx, 0] += drop * amp * np.sqrt(1 - pan)
        drips[idx, 1] += drop * amp * np.sqrt(pan)
    return rumble + room + np.stack([machine * 0.8, machine], axis=1) + drips


def engineering_quarry(rng: np.random.Generator) -> dict:
    bpm = 70
    spb = 60 / bpm
    sections = [("intro", EN_INTRO, {"pad", "drone", "clink"}),
                ("a", EN_A, {"pad", "drone", "bass", "pulse", "clink", "mtones"}),
                ("a2", EN_A, {"pad", "bass", "pulse", "drums", "clink"}),
                ("b", EN_B, {"pad", "shimmer", "bass", "pulse", "drums"}),
                ("interlude", EN_INTERLUDE, {"pad", "drone", "mcells", "clink"}),
                ("a3", EN_A, {"pad", "shimmer", "bass", "pulse", "drums", "clink", "mtones"}),
                ("outro", EN_OUTRO, {"pad", "drone"})]
    notes: list[Note] = []
    bar_no = 0
    for name, chords, parts in sections:
        sec_start = bar_no
        if "drone" in parts:                       # cavernous tonic + fifth under the whole section
            span = len(chords) * 4
            notes += [Note("Drone", 31, bar_no * 4, span, 70), Note("Drone", 38, bar_no * 4, span, 54)]
        for i, (root, voicing) in enumerate(chords):
            b0 = bar_no * 4
            last_of_sec = i == len(chords) - 1
            if "pad" in parts:
                vel = 46 if name in ("intro", "outro", "interlude") else 54
                notes += [Note("WavePad", p, b0, 4, vel) for p in voicing]
            if "shimmer" in parts:
                notes += [Note("Shimmer", p + 24, b0, 4, 28) for p in sorted(voicing)[-2:]]
            if "bass" in parts:
                pattern = EN_BASS[int(rng.integers(len(EN_BASS)))]
                if name == "b":
                    pattern = [(0, 3.0, 0), (3, 1.0, 7)]
                if last_of_sec:
                    pattern = [(0, 4.0, 0)]
                for off, ln, iv in pattern:
                    notes.append(Note("Bass", root + iv, b0 + off, ln, int(rng.integers(70, 82))))
            if "pulse" in parts:
                pool = sorted(voicing)
                soft = 8 if name == "a" else 0
                for off, ln, k in EN_PULSE[i % 2]:
                    notes.append(Note("Pulse", pool[k % len(pool)], b0 + off, ln,
                                      46 - soft + (10 if off == 0 else 0) + int(rng.integers(-4, 5))))
            if "drums" in parts:                   # distant hammer: soft thump + a dull tick
                notes.append(Note("Drums", KICK, b0, 0.5, 58))
                if not last_of_sec and rng.random() < 0.7:
                    notes.append(Note("Drums", KICK, b0 + 2.5, 0.5, 40))
                notes.append(Note("Drums", RIM, b0 + 2, 0.25, 30 + int(rng.integers(-3, 4))))
                if rng.random() < 0.3:
                    notes.append(Note("Drums", RIM, b0 + 3.75, 0.25, 18))
            if "clink" in parts:
                for off in EN_CLINK_CELLS[int(rng.integers(len(EN_CLINK_CELLS)))]:
                    if rng.random() < 0.6:
                        notes.append(Note("Clink", int(rng.choice([86, 88, 91, 93])), b0 + off, 0.25,
                                          int(rng.integers(30, 52))))
            if "mtones" in parts and rng.random() < 0.6:   # sparse chord tones on the mallet
                top = sorted(v + 12 for v in voicing)
                notes.append(Note("Mallet", top[-1], b0 + 0.5, 1.5, int(rng.integers(36, 46))))
                notes.append(Note("Mallet", top[len(top) // 2], b0 + 2.5, 1.5, int(rng.integers(30, 40))))
            if "mcells" in parts:
                pool = _updown(sorted({root + 24} | {v + 12 for v in voicing}))
                start = int(rng.integers(len(pool)))
                for s, (off, ln) in enumerate(TL_HARP_CELLS[int(rng.integers(len(TL_HARP_CELLS)))]):
                    notes.append(Note("Mallet", pool[(start + s) % len(pool)], b0 + off, ln,
                                      int(rng.integers(40, 50)) + (8 if off == 0 else 0)))
            bar_no += 1
        if name in EN_LINES:
            track, line, base_vel = EN_LINES[name]
            notes += _line_notes(rng, track, line, sec_start, base_vel, grace=name == "a3")

    loop_len = int(bar_no * 4 * spb * SR)
    bus_fx = {"WavePad": lambda b: chorus(lowpass(b, 1800), loop_len, depth=0.0035, mix=0.6),
              "Shimmer": lambda b: chorus(lowpass(b, 5000), loop_len, rate=0.15, depth=0.004, mix=0.7),
              "Drone": lambda b: lowpass(b, 400),
              "Pulse": lambda b: pingpong(1.8 * lowpass(b, 1800), 0.75 * spb, fb=0.45, mix=0.35, taps=5),
              "Lead": lambda b: pingpong(chorus(b, loop_len, rate=0.3, depth=0.0015, mix=0.3),
                                         0.75 * spb, fb=0.5, mix=0.38, taps=6),
              "Mallet": lambda b: pingpong(b, 1.5 * spb, fb=0.45, mix=0.35, taps=4),
              "Clink": lambda b: pingpong(1.6 * lowpass(b, 3500), 1.0 * spb, fb=0.5, mix=0.45, taps=5),
              "Drums": lambda b: lowpass(b, 2500),
              "Bass": lambda b: lowpass(b, 700)}
    return dict(name="engineering_quarry_loop", bpm=bpm, length_beats=bar_no * 4, notes=notes, loop=True,
                tracks=["WavePad", "Shimmer", "Drone", "Pulse", "Mallet", "Bass", "Lead", "Drums", "Clink"],
                textures={"Cave": cave_texture},
                instruments=ENGINEERING_INSTRUMENTS, bus_fx=bus_fx, stems=ENGINEERING_STEMS,
                random_pan=("Clink",),
                reverb_send={"WavePad": 0.7, "Shimmer": 1.0, "Drone": 0.2, "Pulse": 0.5, "Mallet": 0.7,
                             "Bass": 0.06, "Lead": 0.65, "Drums": 0.35, "Clink": 1.0, "Cave": 0.4},
                pan={"Bass": 0.5, "Lead": 0.5, "Drums": 0.5, "Drone": 0.5},
                rt60=8.0, reverb_length=10.0, tail=15.0, master_lowpass=9000)


PIECES = {"quantum_field": quantum_field, "discovery": discovery, "lofi_lab": lofi_lab,
          "biology": tidal_lab, "physics": physics_drift, "chemistry": chemistry_storm,
          "engineering": engineering_quarry}


# =========================================================================== instruments
# Signature: (pitch, duration_seconds, velocity, rng) -> mono float array

def _hold_release(n: int, hold: float, rel: float) -> np.ndarray:
    env = np.ones(n)
    nh = int(hold * SR)
    if nh < n:
        env[nh:] = np.exp(-np.arange(n - nh) / (rel * SR / 4.6))
    return env


def _attack(n: int, a: float) -> np.ndarray:
    env = np.ones(n)
    na = min(n, max(1, int(a * SR)))
    env[:na] = np.linspace(0, 1, na) ** 2
    return env


def pad(pitch, dur, vel, rng):
    f, rel = mtof(pitch), 2.5
    n = int((dur + rel) * SR)
    t = np.arange(n) / SR
    out = np.zeros(n)
    for cents in (-7, 7):
        ff = f * 2 ** (cents / 1200)
        for k in range(1, 9):
            if ff * k > 6000:
                break
            out += np.sin(2 * np.pi * ff * k * t + rng.random() * 6.283) / k ** 1.3
    out *= 1 + 0.15 * np.sin(2 * np.pi * 0.13 * t + rng.random() * 6.283)
    return out * _attack(n, 1.8) * _hold_release(n, dur, rel) * (vel / 127) * 0.035


def sub_bass(pitch, dur, vel, rng):
    f, rel = mtof(pitch), 1.5
    n = int((dur + rel) * SR)
    t = np.arange(n) / SR
    out = np.sin(2 * np.pi * f * t) + 0.25 * np.sin(4 * np.pi * f * t)
    return out * _attack(n, 0.6) * _hold_release(n, dur, rel) * (vel / 127) * 0.22


def ping(pitch, dur, vel, rng):
    f = mtof(pitch)
    n = int(4.0 * SR)
    t = np.arange(n) / SR
    index = 2.2 * np.exp(-t / 0.25)                       # bright strike, then pure tone
    out = np.sin(2 * np.pi * f * t + np.sin(2 * np.pi * f * 3.5 * t) * index)
    env = np.exp(-t / 0.8) * np.minimum(1, t / 0.003)
    return out * env * (vel / 127) * 0.07


def epiano(pitch, dur, vel, rng):
    """Rhodes-ish FM: 1:1 modulator for the bark, quick high 'tine', slow tremolo."""
    f, rel = mtof(pitch), 0.35
    n = int((dur + rel) * SR)
    t = np.arange(n) / SR
    index = (0.6 + 1.4 * vel / 127) * np.exp(-t / 0.3) + 0.12
    out = np.sin(2 * np.pi * f * t + index * np.sin(2 * np.pi * f * t))
    out += 0.10 * np.sin(2 * np.pi * f * 14 * t) * np.exp(-t / 0.02)
    out *= 1 + 0.12 * np.sin(2 * np.pi * 4.2 * t)
    env = _attack(n, 0.004) * np.exp(-t / 2.2) * _hold_release(n, dur, rel)
    return out * env * (vel / 127) * 0.09


def lofi_bass(pitch, dur, vel, rng):
    f, rel = mtof(pitch), 0.15
    n = int((dur + rel) * SR)
    t = np.arange(n) / SR
    out = np.tanh(1.6 * (np.sin(2 * np.pi * f * t) + 0.3 * np.sin(4 * np.pi * f * t)))
    env = _attack(n, 0.01) * np.exp(-t / 1.5) * _hold_release(n, dur, rel)
    return out * env * (vel / 127) * 0.2


def lead(pitch, dur, vel, rng):
    """Soft triangle-ish lead with delayed vibrato."""
    f, rel = mtof(pitch), 0.45
    n = int((dur + rel) * SR)
    t = np.arange(n) / SR
    vib = 1 + 0.004 * np.sin(2 * np.pi * 5 * t) * np.clip((t - 0.3) / 0.4, 0, 1)
    phase = 2 * np.pi * np.cumsum(f * vib) / SR
    out = sum(((-1) ** ((k - 1) // 2)) * np.sin(k * phase) / k ** 2 for k in (1, 3, 5, 7))
    env = _attack(n, 0.03) * _hold_release(n, dur, rel)
    return out * env * (vel / 127) * 0.11


def _band(x: np.ndarray, lo: float, hi: float) -> np.ndarray:
    spec = np.fft.rfft(x)
    fr = np.fft.rfftfreq(len(x), 1 / SR)
    spec *= (fr >= lo) & (fr <= hi)
    return np.fft.irfft(spec, n=len(x))


def drums(pitch, dur, vel, rng):
    v = vel / 127
    if pitch == KICK:
        n = int(0.5 * SR)
        t = np.arange(n) / SR
        freq = 46 + 70 * np.exp(-t / 0.035)
        out = np.sin(2 * np.pi * np.cumsum(freq) / SR) * np.exp(-t / 0.26)
        out[: int(0.002 * SR)] += 0.3
        return np.tanh(out * 1.3) * v * 0.3
    if pitch == SNARE:
        n = int(0.32 * SR)
        t = np.arange(n) / SR
        noise = _band(rng.standard_normal(n), 900, 7000) * np.exp(-t / 0.11)
        body = np.sin(2 * np.pi * 185 * t) * np.exp(-t / 0.05)
        return (0.55 * noise / (np.abs(noise).max() + 1e-9) + 0.5 * body) * v * 0.14
    if pitch == RIM:
        n = int(0.08 * SR)
        t = np.arange(n) / SR
        out = _band(rng.standard_normal(n), 1200, 3500) * np.exp(-t / 0.012)
        out += np.sin(2 * np.pi * 820 * t) * np.exp(-t / 0.015)
        return out / (np.abs(out).max() + 1e-9) * v * 0.1
    # hats
    tau, length = (0.16, 0.6) if pitch == OPEN_HAT else (0.022, 0.12)
    n = int(length * SR)
    t = np.arange(n) / SR
    out = _band(rng.standard_normal(n), 6500, 14000) * np.exp(-t / tau)
    return out / (np.abs(out).max() + 1e-9) * v * 0.045


def _make_spectra() -> np.ndarray:
    """Harmonic amplitude tables (10 partials) for wave sequencing, each summing to 1."""
    k = np.arange(1, 11, dtype=float)
    s = np.array([1 / k,
                  np.where(k % 2 == 1, 1 / k, 0.0),
                  1 / k ** 2,
                  np.exp(-((k - 4) / 1.6) ** 2) + 0.6 / k,          # vowel-like bump
                  np.where(k % 2 == 0, 0.7 / k, 0.25 / k) + (k == 1),
                  (1 + 0.5 * np.cos(k)) / k ** 1.5])
    return s / s.sum(axis=1, keepdims=True)


WAVE_SPECTRA = _make_spectra()


def _smooth(a: np.ndarray, w: int) -> np.ndarray:
    c = np.cumsum(np.concatenate([[0.0], a]))
    out = (c[w:] - c[:-w]) / w
    return np.concatenate([out, np.full(len(a) - len(out), out[-1])])


def wave_pad(pitch, dur, vel, rng):
    """Wave-sequenced pad: crossfades slowly through the spectra tables (Wavestation idea)."""
    f, rel = mtof(pitch), 3.0
    n = int((dur + rel) * SR)
    t = np.arange(n) / SR
    m = len(WAVE_SPECTRA)
    pos = rng.random() * m + t / 1.6
    i0 = np.floor(pos).astype(int) % m
    i1 = (i0 + 1) % m
    w = 0.5 - 0.5 * np.cos(np.pi * (pos - np.floor(pos)))
    out = np.zeros(n)
    for cents in (-6, 6):
        ff = f * 2 ** (cents / 1200)
        for k in range(1, 11):
            if ff * k > 7000:
                break
            amp = WAVE_SPECTRA[i0, k - 1] * (1 - w) + WAVE_SPECTRA[i1, k - 1] * w
            out += amp * np.sin(2 * np.pi * ff * k * t + rng.random() * 6.283)
    return out * _attack(n, 1.5) * _hold_release(n, dur, rel) * (vel / 127) * 0.09


def seq_bass(pitch, dur, vel, rng):
    """Round bass whose upper partials step through the spectra tables every 70 ms."""
    f, rel = mtof(pitch), 0.4
    n = int((dur + rel) * SR)
    t = np.arange(n) / SR
    idx = (np.floor(t / 0.07).astype(int) + int(rng.integers(len(WAVE_SPECTRA)))) % len(WAVE_SPECTRA)
    out = np.sin(2 * np.pi * f * t)
    for k in range(2, 7):
        amp = _smooth(WAVE_SPECTRA[idx, k - 1], int(0.01 * SR))
        out += 1.6 * amp * np.sin(2 * np.pi * f * k * t)
    out = np.tanh(1.3 * out)
    env = _attack(n, 0.015) * np.exp(-t / 1.8) * _hold_release(n, dur, rel)
    return out * env * (vel / 127) * 0.2


def harp(pitch, dur, vel, rng):
    """Plucked string (additive): pluck-position spectrum, higher partials die first."""
    f = mtof(pitch)
    tau = float(np.clip(1.6 * (261.6 / f) ** 0.4, 0.5, 2.5))
    n = int(min(6.0, 5 * tau) * SR)
    t = np.arange(n) / SR
    out = np.zeros(n)
    for k in range(1, 13):
        fk = f * k * np.sqrt(1 + 0.00008 * k * k)
        if fk > 9000:
            break
        a = abs(np.sin(np.pi * k * 0.18)) / k ** 1.1
        out += a * np.sin(2 * np.pi * fk * t + rng.random() * 6.283) * np.exp(-t / (tau / (1 + 0.35 * (k - 1))))
    return out * _attack(n, 0.002) * (vel / 127) * 0.12


def arp_synth(pitch, dur, vel, rng):
    """Soft square/saw pluck with a closing 'filter' (high partials decay faster)."""
    f = mtof(pitch)
    n = int((dur + 0.3) * SR)
    t = np.arange(n) / SR
    out = np.zeros(n)
    for k in range(1, 17):
        if f * k > 8000:
            break
        a = 0.6 * (k % 2) / k + 0.4 / k
        out += a * np.sin(2 * np.pi * f * k * t) * np.exp(-t * (1.5 + 0.9 * k))
    return out * _attack(n, 0.003) * _hold_release(n, dur, 0.15) * (vel / 127) * 0.06


def glass_bell(pitch, dur, vel, rng):
    """Celesta / glass bar: inharmonic free-bar modes, upper modes fade fast."""
    f = mtof(pitch)
    n = int(4.0 * SR)
    t = np.arange(n) / SR
    scale = (440 / f) ** 0.3
    out = np.zeros(n)
    for ratio, amp, tau in ((1.0, 1.0, 2.5), (2.756, 0.35, 0.8), (5.404, 0.15, 0.35), (8.933, 0.06, 0.15)):
        if f * ratio > 12000:
            break
        out += amp * np.sin(2 * np.pi * f * ratio * t + rng.random() * 6.283) * np.exp(-t / (tau * scale))
    return out * _attack(n, 0.001) * (vel / 127) * 0.1


def air_lead(pitch, dur, vel, rng):
    """Breathy, flute-like lead: soft attack, a little breath noise, delayed vibrato."""
    f, rel = mtof(pitch), 0.8
    n = int((dur + rel) * SR)
    t = np.arange(n) / SR
    vib = 1 + 0.005 * np.sin(2 * np.pi * 4.5 * t) * np.clip((t - 0.4) / 0.5, 0, 1)
    phase = 2 * np.pi * np.cumsum(f * vib) / SR
    out = np.sin(phase) + 0.25 * np.sin(2 * phase) + 0.08 * np.sin(3 * phase)
    breath = _band(rng.standard_normal(n), f * 1.5, f * 6)
    breath /= np.abs(breath).max() + 1e-9
    out += 0.12 * breath * (0.4 + 0.6 * np.exp(-t / 0.15))
    env = _attack(n, 0.12) * _hold_release(n, dur, rel)
    return out * env * (vel / 127) * 0.11


def crystal_mallet(pitch, dur, vel, rng):
    """Struck crystal: marimba-like modes (1 : 3.93 : 9.54) plus a glassy 2nd partial."""
    f = mtof(pitch)
    n = int(3.0 * SR)
    t = np.arange(n) / SR
    out = np.zeros(n)
    for ratio, amp, tau in ((1.0, 1.0, 1.1), (2.0, 0.25, 0.6), (3.93, 0.4, 0.3), (9.54, 0.12, 0.08)):
        if f * ratio > 12000:
            break
        out += amp * np.sin(2 * np.pi * f * ratio * t + rng.random() * 6.283) * np.exp(-t / tau)
    return out * _attack(n, 0.001) * (vel / 127) * 0.11


def dream_lead(pitch, dur, vel, rng):
    """Dreamy soft synth lead: two detuned, softly rolled-off saws, slow attack, vibrato."""
    f, rel = mtof(pitch), 0.6
    n = int((dur + rel) * SR)
    t = np.arange(n) / SR
    vib = 1 + 0.004 * np.sin(2 * np.pi * 5 * t) * np.clip((t - 0.35) / 0.4, 0, 1)
    out = np.zeros(n)
    for cents in (-7, 7):
        phase = 2 * np.pi * np.cumsum(f * 2 ** (cents / 1200) * vib) / SR + rng.random() * 6.283
        out += sum(np.sin(k * phase) / k ** 1.6 for k in range(1, 7))
    env = _attack(n, 0.06) * _hold_release(n, dur, rel)
    return out * env * (vel / 127) * 0.07


def cave_lead(pitch, dur, vel, rng):
    """Lonely singing lead: harmonics shaped by vowel formants (between 'oo' and 'ah'), a slow
    attack, a touch of breath and a wide, late vibrato."""
    f, rel = mtof(pitch), 0.9
    n = int((dur + rel) * SR)
    t = np.arange(n) / SR
    vib = 1 + 0.006 * np.sin(2 * np.pi * 5.0 * t + rng.random() * 6.283) * np.clip((t - 0.25) / 0.5, 0, 1)
    phase = 2 * np.pi * np.cumsum(f * vib) / SR
    out, total = np.zeros(n), 0.0
    for k in range(1, 13):
        fk = f * k
        if fk > 5000:
            break
        a = (np.exp(-((fk - 450) / 250) ** 2) + 0.6 * np.exp(-((fk - 950) / 300) ** 2)
             + 0.15 * np.exp(-((fk - 2600) / 500) ** 2) + 0.05) / k ** 0.5
        out += a * np.sin(k * phase)
        total += a
    out /= total
    breath = _band(rng.standard_normal(n), f * 2, f * 8)
    out += 0.05 * breath / (np.abs(breath).max() + 1e-9)
    env = _attack(n, 0.1) * _hold_release(n, dur, rel)
    return out * env * (vel / 127) * 0.16


def metal_mallet(pitch, dur, vel, rng):
    """Vibraphone-like metal bar: tuned modes (1 : 4 : 10) with a slow motor tremolo."""
    f = mtof(pitch)
    n = int(4.5 * SR)
    t = np.arange(n) / SR
    out = np.zeros(n)
    for ratio, amp, tau in ((1.0, 1.0, 2.6), (4.0, 0.3, 0.6), (10.0, 0.08, 0.15)):
        if f * ratio > 12000:
            break
        out += amp * np.sin(2 * np.pi * f * ratio * t + rng.random() * 6.283) * np.exp(-t / tau)
    out *= 1 + 0.2 * np.sin(2 * np.pi * 4.5 * t + rng.random() * 6.283)
    return out * _attack(n, 0.002) * (vel / 127) * 0.1


def anvil_clink(pitch, dur, vel, rng):
    """Distant pick / hammer on rock and metal: short inharmonic ring plus a click."""
    f = mtof(pitch)
    n = int(1.2 * SR)
    t = np.arange(n) / SR
    out = np.zeros(n)
    for ratio, amp, tau in ((1.0, 1.0, 0.3), (2.32, 0.6, 0.2), (4.25, 0.35, 0.1), (6.63, 0.2, 0.05)):
        r = ratio * rng.uniform(0.99, 1.01)
        if f * r > 14000:
            break
        out += amp * np.sin(2 * np.pi * f * r * t + rng.random() * 6.283) * np.exp(-t / tau)
    click = _band(rng.standard_normal(n), 1500, 6000) * np.exp(-t / 0.004)
    out += 0.8 * click / (np.abs(click).max() + 1e-9)
    return out * _attack(n, 0.0005) * (vel / 127) * 0.06


def cave_drone(pitch, dur, vel, rng):
    """Low cavernous drone: slowly beating detuned partials that swell in and out."""
    f, rel = mtof(pitch), 4.0
    n = int((dur + rel) * SR)
    t = np.arange(n) / SR
    out = np.zeros(n)
    for k, amp in ((1, 1.0), (2, 0.45), (3, 0.2), (4, 0.08)):
        for cents in (-4, 4):
            out += amp * np.sin(2 * np.pi * f * k * 2 ** (cents / 1200) * t + rng.random() * 6.283)
    out *= 1 + 0.25 * np.sin(2 * np.pi * 0.09 * t + rng.random() * 6.283)
    return out * _attack(n, 3.0) * _hold_release(n, dur, rel) * (vel / 127) * 0.05


ENGINEERING_INSTRUMENTS = {"WavePad": wave_pad, "Shimmer": wave_pad, "Drone": cave_drone, "Pulse": arp_synth,
                           "Mallet": metal_mallet, "Bass": lofi_bass, "Lead": cave_lead, "Drums": drums,
                           "Clink": anvil_clink}
INSTRUMENTS = {"Pad": pad, "Bass": sub_bass, "Pings": ping}
CHEMISTRY_INSTRUMENTS = {"WavePad": wave_pad, "Arp": arp_synth, "Mallet": crystal_mallet, "Bass": lofi_bass,
                         "Lead": dream_lead, "Drums": drums}
PHYSICS_INSTRUMENTS = {"WavePad": wave_pad, "Shimmer": wave_pad, "Bells": glass_bell, "Pulse": arp_synth,
                       "Bass": sub_bass, "Lead": air_lead, "Pings": ping}
TIDAL_INSTRUMENTS = {"WavePad": wave_pad, "Harp": harp, "EPiano": epiano, "Arp": arp_synth,
                     "Bass": seq_bass, "Lead": lead, "Drums": drums, "Pings": ping}
LOFI_INSTRUMENTS = {"Keys": epiano, "Bass": lofi_bass, "Lead": lead, "Drums": drums, "Pings": ping}
REVERB_SEND = {"Pad": 0.55, "Bass": 0.08, "Pings": 0.75, "Keys": 0.3, "Lead": 0.4, "Drums": 0.08}
PAN = {"Lead": 0.6, "Bass": 0.5, "Drums": 0.5}


# =========================================================================== dsp helpers

def lowpass(x: np.ndarray, fc: float) -> np.ndarray:
    """Zero-phase steep lowpass in the frequency domain (per channel)."""
    spec = np.fft.rfft(x, axis=0)
    freqs = np.fft.rfftfreq(x.shape[0], 1 / SR)
    spec *= (1 / np.sqrt(1 + (freqs / fc) ** 8))[:, None]
    return np.fft.irfft(spec, n=x.shape[0], axis=0)


def make_ir(rng, rt60: float = 4.5, length: float = 6.0) -> np.ndarray:
    n = int(length * SR)
    t = np.arange(n) / SR
    ir = rng.standard_normal((n, 2)) * np.exp(-6.9 * t / rt60)[:, None]
    ir[: int(0.03 * SR)] = 0                              # pre-delay
    ir = lowpass(ir, 5000)
    ir /= np.sqrt((ir ** 2).sum(axis=0))
    return ir


def convolve(x: np.ndarray, ir: np.ndarray) -> np.ndarray:
    size = 1 << int(np.ceil(np.log2(x.shape[0] + ir.shape[0])))
    out = np.fft.irfft(np.fft.rfft(x, size, axis=0) * np.fft.rfft(ir, size, axis=0), size, axis=0)
    return out[: x.shape[0]]


def reverb(x: np.ndarray, rng, rt60: float = 4.5, length: float = 6.0) -> np.ndarray:
    return convolve(x, make_ir(rng, rt60, length))


def chorus(x: np.ndarray, loop_len: int, rate: float = 0.25, depth: float = 0.0025,
           base: float = 0.014, mix: float = 0.5) -> np.ndarray:
    """Stereo chorus: one modulated delay per side, opposite LFO phase. The LFO makes whole
    cycles over loop_len, so the effect is identical across the loop seam."""
    n = x.shape[0]
    t = np.arange(n) / SR
    secs = loop_len / SR
    f = max(1, round(rate * secs)) / secs
    mono = x.mean(axis=1)
    out = x * (1 - 0.4 * mix)
    for c, ph in ((0, 0.0), (1, np.pi)):
        read = np.arange(n) - (base + depth * np.sin(2 * np.pi * f * t + ph)) * SR
        out[:, c] += mix * np.interp(read, np.arange(n), mono, left=0.0)
    return out


def pingpong(x: np.ndarray, delay_s: float, fb: float = 0.45, mix: float = 0.3, taps: int = 5) -> np.ndarray:
    """Echoes alternating left/right, each quieter and darker (FIR approximation of feedback)."""
    d = int(delay_s * SR)
    out = x.copy()
    src = x.mean(axis=1)
    for k in range(1, taps + 1):
        if k * d >= len(src):
            break
        src = lowpass(src[:, None], 6000 / k ** 0.5)[:, 0] if k > 1 else src
        out[k * d:, k % 2] += mix * fb ** (k - 1) * src[: len(src) - k * d]
    return out


def lofi_post(x: np.ndarray, rng) -> np.ndarray:
    """Tape wow/flutter + vinyl crackle/hiss. LFOs complete whole cycles over the
    buffer and the read wraps around, so a looping buffer stays seamless."""
    n = x.shape[0]
    secs = n / SR
    t = np.arange(n) / SR
    wow_f = max(1, round(0.35 * secs)) / secs
    flutter_f = max(1, round(5.5 * secs)) / secs
    delay = 0.0018 * np.sin(2 * np.pi * wow_f * t) + 0.00025 * np.sin(2 * np.pi * flutter_f * t)
    read = np.arange(n) - delay * SR
    out = np.stack([np.interp(read, np.arange(n), x[:, c], period=n) for c in range(2)], axis=1)

    crackle = np.zeros((n, 2))
    for c in range(2):
        pos = rng.integers(0, n, int(secs * 9))
        crackle[pos, c] = rng.choice([-1, 1], len(pos)) * rng.exponential(0.012, len(pos))
    crackle = lowpass(crackle, 4500)
    hiss = lowpass(rng.standard_normal((n, 2)), 5000) * 0.0012
    return out + crackle + hiss


# =========================================================================== render

def render(piece: dict, rng) -> np.ndarray:
    spb = 60 / piece["bpm"]
    tracks = piece["tracks"]
    instruments = piece.get("instruments") or (LOFI_INSTRUMENTS if "Keys" in tracks else INSTRUMENTS)
    send_map, pan_map = piece.get("reverb_send", REVERB_SEND), piece.get("pan", PAN)
    swing, humanize = piece.get("swing", 0.5), piece.get("humanize", 0.0)
    loop_len = int(piece["length_beats"] * spb * SR)
    tail = int(piece.get("tail", 8.0) * SR)
    total = loop_len + tail
    buses = {name: np.zeros((total, 2)) for name in tracks}

    for note in piece["notes"]:
        start_beat = note.start
        if abs((start_beat % 1) - 0.5) < 1e-6:
            start_beat += swing - 0.5
        start_s = start_beat * spb + (rng.uniform(-humanize, humanize) if humanize else 0)
        audio = instruments[note.track](note.pitch, note.length * spb, note.vel, rng)
        start = max(0, int(start_s * SR))
        end = min(total, start + len(audio))
        audio = audio[: end - start]
        if note.track == "Pings" or note.track in piece.get("random_pan", ()):
            pan = rng.uniform(0.15, 0.85)
        elif note.track == "Drums":
            pan = 0.62 if note.pitch in (HAT, OPEN_HAT) else 0.5
        elif note.track in pan_map:
            pan = pan_map[note.track]
        else:
            pan = 0.5 + np.clip((note.pitch - 55) / 40, -0.25, 0.25)
        buses[note.track][start:end, 0] += audio * np.sqrt(1 - pan)
        buses[note.track][start:end, 1] += audio * np.sqrt(pan)

    for name, make in piece.get("textures", {}).items():   # non-note layers (e.g. rain)
        buses[name] = np.zeros((total, 2))
        buses[name][:loop_len] = make(loop_len, rng)
    if "Pad" in buses:
        buses["Pad"] = lowpass(buses["Pad"], 1800)
    for name, fx in piece.get("bus_fx", {}).items():
        buses[name] = fx(buses[name])
    rt60 = piece.get("rt60", 4.5 if "Pad" in tracks else 2.2)
    ir = make_ir(rng, rt60, piece.get("reverb_length", 6.0))

    def finish(names: list[str]) -> np.ndarray:
        dry = sum(buses[k] for k in names)
        send = sum(buses[k] * send_map[k] for k in names)
        mix = dry + 0.9 * convolve(send, ir)
        if piece["loop"]:
            out = mix[:loop_len].copy()
            out[:tail] += mix[loop_len:]                  # wrap tail -> seamless loop
        else:
            out = mix
            fade = int(0.5 * SR)
            out[-fade:] *= np.linspace(1, 0, fade)[:, None]
        if "post" in piece:
            out = piece["post"](out, rng)
        if "master_lowpass" in piece:
            out = lowpass(out, piece["master_lowpass"])
        return out

    out = finish(list(buses))
    out = np.tanh(out * 1.2) / 1.2                        # gentle soft clip
    piece["_bus_rms_db"] = {k: 20 * np.log10(np.sqrt((b ** 2).mean()) + 1e-12) for k, b in buses.items()}
    gain = 0.89 / np.max(np.abs(out))                     # -1 dBFS peak
    # Stems for adaptive layering: same gain as the full mix (unclipped), so they sum to ~the mix.
    piece["_stems"] = {g: np.clip(finish(names) * gain, -1, 1)
                       for g, names in piece.get("stems", {}).items()}
    return out * gain


def write_wav(path: Path, audio: np.ndarray) -> None:
    pcm = (np.clip(audio, -1, 1) * 32767).astype("<i2")
    with wave.open(str(path), "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


# =========================================================================== midi

def _vlq(n: int) -> bytes:
    out = [n & 0x7F]
    n >>= 7
    while n:
        out.append((n & 0x7F) | 0x80)
        n >>= 7
    return bytes(reversed(out))


def write_midi(path: Path, piece: dict, tpq: int = 480) -> None:
    tempo = int(60_000_000 / piece["bpm"])
    chunks = [_vlq(0) + b"\xff\x51\x03" + tempo.to_bytes(3, "big")
              + _vlq(0) + b"\xff\x58\x04\x04\x02\x18\x08"
              + _vlq(0) + b"\xff\x2f\x00"]
    for i, name in enumerate(piece["tracks"]):
        ch = 9 if name == "Drums" else i
        events = []
        for n in piece["notes"]:
            if n.track != name:
                continue
            on, off = round(n.start * tpq), round((n.start + n.length) * tpq)
            events.append((on, 1, bytes([0x90 | ch, n.pitch, n.vel])))
            events.append((off, 0, bytes([0x80 | ch, n.pitch, 0])))
        events.sort(key=lambda e: (e[0], e[1]))          # note-offs before note-ons
        data = _vlq(0) + b"\xff\x03" + _vlq(len(name)) + name.encode()
        last = 0
        for tick, _, msg in events:
            data += _vlq(tick - last) + msg
            last = tick
        data += _vlq(0) + b"\xff\x2f\x00"
        chunks.append(data)
    with open(path, "wb") as f:
        f.write(b"MThd" + struct.pack(">IHHH", 6, 1, len(chunks), tpq))
        for c in chunks:
            f.write(b"MTrk" + struct.pack(">I", len(c)) + c)


# =========================================================================== main

def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", type=Path, default=Path(__file__).parent / "out")
    ap.add_argument("--seed", type=int, default=7)
    ap.add_argument("--piece", nargs="*", choices=sorted(PIECES), default=sorted(PIECES))
    args = ap.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)

    for key in args.piece:
        rng = np.random.default_rng(args.seed)
        piece = PIECES[key](rng)
        write_midi(args.out / f"{piece['name']}.mid", piece)
        audio = render(piece, rng)
        write_wav(args.out / f"{piece['name']}.wav", audio)
        for group, stem in piece["_stems"].items():
            write_wav(args.out / f"{piece['name']}_stem_{group}.wav", stem)
        levels = ", ".join(f"{k} {v:.0f}dB" for k, v in piece["_bus_rms_db"].items())
        print(f"{piece['name']}: {len(audio) / SR:.1f}s, {len(piece['notes'])} notes -> {args.out}  [{levels}]")


if __name__ == "__main__":
    main()
