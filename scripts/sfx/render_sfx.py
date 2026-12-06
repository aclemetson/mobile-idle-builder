# /// script
# requires-python = ">=3.10"
# dependencies = ["numpy>=1.26", "scipy>=1.11"]
# ///
"""Renders the game's sound effects from recipes.json into Assets/Resources/Sfx/<id>.wav.

The recipes are the sketches the owner reviewed in the Sound Review artifact (2026-12-05), kept as data:
each sound is a list of layers, the same model the review page played with Web Audio.

Layer fields (times in seconds, frequencies in Hz):
  t   "o" oscillator or "n" noise through a band-pass filter
  f   oscillator frequency; f2 = frequency at the end (exponential glide)
  w   waveform: sine (default), triangle, square, sawtooth
  lp  optional low-pass cutoff on an oscillator
  fc  noise band centre; fc2 = centre at the end (sweep); q = filter Q
  d   length; a = attack; v = peak level; at = start offset
  lfo optional slow amplitude wobble (Hz), loops only

One-shots: linear attack to v, then an exponential fall to silence at d (as Web Audio's ramps).
Loops ("loop": seconds): layers hold steady for the whole loop; optional "pulse" repeats the layers every
N seconds, "grains"/"bubbles" scatter tiny blips. The end is crossfaded into the start so the clip loops
without a click.

Run:  uv run scripts/sfx/render_sfx.py [--only ID ...] [--out DIR]
"""
from __future__ import annotations

import argparse
import json
import wave
from pathlib import Path

import numpy as np
from scipy.signal import lfilter

SR = 44100
ROOT = Path(__file__).resolve().parents[2]
RECIPES = Path(__file__).with_name("recipes.json")
OUT = ROOT / "Assets" / "Resources" / "Sfx"
PEAK = 0.89          # -1 dBFS; the game sets each sound's level (SfxCatalog)
TAIL = 0.06          # silence after the last layer ends
XFADE = 0.5          # loop crossfade


# ---------------------------------------------------------------- filters

def biquad_lowpass(fc: float, q: float = 0.707):
    w = 2 * np.pi * min(fc, SR * 0.45) / SR
    alpha = np.sin(w) / (2 * q)
    c = np.cos(w)
    b = np.array([(1 - c) / 2, 1 - c, (1 - c) / 2])
    a = np.array([1 + alpha, -2 * c, 1 - alpha])
    return b / a[0], a / a[0]


def biquad_bandpass(fc: float, q: float):
    w = 2 * np.pi * min(fc, SR * 0.45) / SR
    alpha = np.sin(w) / (2 * q)
    c = np.cos(w)
    b = np.array([alpha, 0.0, -alpha])
    a = np.array([1 + alpha, -2 * c, 1 - alpha])
    return b / a[0], a / a[0]


def bandpass_sweep(x: np.ndarray, fc: float, fc2: float | None, q: float, d: float) -> np.ndarray:
    """Band-pass whose centre glides exponentially from fc to fc2 over d (block-wise coefficients)."""
    if not fc2:
        b, a = biquad_bandpass(fc, q)
        return lfilter(b, a, x)
    out = np.empty_like(x)
    zi = np.zeros(2)
    block = 64
    for i in range(0, len(x), block):
        tt = min(i / SR, d)
        f = fc * (fc2 / fc) ** (tt / d)
        b, a = biquad_bandpass(f, q)
        out[i:i + block], zi = lfilter(b, a, x[i:i + block], zi=zi)
    return out


# ---------------------------------------------------------------- sources

def poly_blep(t: np.ndarray, dt: np.ndarray) -> np.ndarray:
    r = np.zeros_like(t)
    m = t < dt
    x = t[m] / dt[m]
    r[m] = x + x - x * x - 1
    m = t > 1 - dt
    x = (t[m] - 1) / dt[m]
    r[m] = x * x + x + x + 1
    return r


def oscillator(wave_: str, freq: np.ndarray) -> np.ndarray:
    dt = freq / SR
    phase = np.cumsum(dt) % 1.0
    if wave_ == "triangle":
        return 1 - 4 * np.abs(phase - 0.5)
    if wave_ == "sawtooth":
        return 2 * phase - 1 - poly_blep(phase, dt)
    if wave_ == "square":
        sq = np.where(phase < 0.5, 1.0, -1.0)
        return sq + poly_blep(phase, dt) - poly_blep((phase + 0.5) % 1.0, dt)
    return np.sin(2 * np.pi * phase)


def envelope(n: int, d: float, a: float, v: float) -> np.ndarray:
    t = np.arange(n) / SR
    a = min(a, d * 0.8)
    env = np.empty(n)
    rise = t < a
    env[rise] = v * t[rise] / a if a > 0 else v
    fall = ~rise
    env[fall] = v * (1e-4 / v) ** np.clip((t[fall] - a) / max(d - a, 1e-6), 0, 1)
    return env


def render_layer(layer: dict, n: int, rng: np.random.Generator, steady: bool = False) -> np.ndarray:
    d = layer.get("d", n / SR)
    t = np.arange(n) / SR
    if layer["t"] == "o":
        f, f2 = layer["f"], layer.get("f2")
        freq = f * (f2 / f) ** np.clip(t / d, 0, 1) if f2 else np.full(n, float(f))
        x = oscillator(layer.get("w", "sine"), freq)
        if layer.get("lp"):
            b, a = biquad_lowpass(layer["lp"])
            x = lfilter(b, a, x)
    else:
        x = bandpass_sweep(rng.uniform(-1, 1, n), layer["fc"], layer.get("fc2"), layer.get("q", 1.0), d)
        x *= 2.0     # a band of white noise is quiet; match the review page's level
    v = layer.get("v", 0.2)
    if steady:
        env = np.full(n, v)
        if layer.get("lfo"):
            env *= 0.75 + 0.25 * np.sin(2 * np.pi * layer["lfo"] * t)
    else:
        env = envelope(n, d, layer.get("a", 0.004), v)
    return x * env


def mix_at(buf: np.ndarray, x: np.ndarray, start: int):
    end = min(len(buf), start + len(x))
    if end > start:
        buf[start:end] += x[:end - start]


# ---------------------------------------------------------------- sounds

def render_oneshot(recipe: dict, rng) -> np.ndarray:
    layers = recipe["layers"]
    length = max(l.get("at", 0) + l["d"] for l in layers) + TAIL
    buf = np.zeros(int(length * SR))
    for l in layers:
        mix_at(buf, render_layer(l, int(l["d"] * SR), rng), int(l.get("at", 0) * SR))
    fade = int(0.005 * SR)
    buf[-fade:] *= np.linspace(1, 0, fade)
    return buf


def scatter(buf: np.ndarray, spec: dict, total: float, rng, bubble: bool):
    count = int(spec["rate"] * total)
    for _ in range(count):
        at = rng.uniform(0, total)
        f = spec["f"] + rng.uniform(0, spec["spread"]) if spec["spread"] else spec["f"]
        if spec.get("noise"):
            layer = {"t": "n", "fc": f, "d": spec["d"], "v": spec["v"], "q": 2}
        else:
            layer = {"t": "o", "f": f, "d": spec["d"], "v": spec["v"] * rng.uniform(0.6, 1.0)}
            if bubble:
                layer["f2"] = f * 1.8
        mix_at(buf, render_layer(layer, int(spec["d"] * SR), rng), int(at * SR))


def render_loop(recipe: dict, rng) -> np.ndarray:
    total = recipe["loop"] + XFADE
    n = int(total * SR)
    buf = np.zeros(n)
    pulse = recipe.get("pulse")
    for l in recipe["layers"]:
        if pulse:
            k = 0
            while k * pulse < total:
                mix_at(buf, render_layer(l, int(l["d"] * SR), rng), int((k * pulse + l.get("at", 0)) * SR))
                k += 1
        elif "d" in l:
            # A timed layer inside a loop (a heartbeat): repeats once per loop.
            for k in (0, 1):
                mix_at(buf, render_layer(l, int(l["d"] * SR), rng), int((k * recipe["loop"] + l.get("at", 0)) * SR))
        else:
            mix_at(buf, render_layer(l, n, rng, steady=True), 0)
    if "grains" in recipe:
        scatter(buf, recipe["grains"], total, rng, bubble=False)
    if "bubbles" in recipe:
        scatter(buf, recipe["bubbles"], total, rng, bubble=True)
    # Crossfade the extra tail into the head: the clip's end then runs straight into its start.
    loop_n = int(recipe["loop"] * SR)
    x = n - loop_n
    ramp = np.linspace(0, 1, x)
    out = buf[:loop_n].copy()
    out[:x] = out[:x] * ramp + buf[loop_n:] * (1 - ramp)
    return out


def normalise(x: np.ndarray) -> np.ndarray:
    x = np.tanh(x * 1.2) / np.tanh(1.2)          # soft limit like the review page's compressor
    peak = np.max(np.abs(x))
    return x * (PEAK / peak) if peak > 0 else x


def write_wav(path: Path, x: np.ndarray):
    pcm = (np.clip(x, -1, 1) * 32767).astype("<i2")
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", nargs="*")
    ap.add_argument("--out", type=Path, default=OUT)
    args = ap.parse_args()
    recipes = json.loads(RECIPES.read_text())
    args.out.mkdir(parents=True, exist_ok=True)
    for i, (sid, recipe) in enumerate(sorted(recipes.items())):
        if args.only and sid not in args.only:
            continue
        rng = np.random.default_rng(1000 + i)    # fixed seed: re-rendering gives the same file
        x = render_loop(recipe, rng) if "loop" in recipe else render_oneshot(recipe, rng)
        write_wav(args.out / f"{sid.replace('-', '_')}.wav", normalise(x))
        print(f"{sid:16s} {len(x) / SR:5.2f} s")


if __name__ == "__main__":
    main()
