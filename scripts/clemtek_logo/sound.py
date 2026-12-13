# /// script
# requires-python = ">=3.10"
# dependencies = ["numpy>=1.26"]
# ///
"""Sound for the Clemtek Softworks logo, fully synthesised (no samples, no licences).

Run:  uv run scripts/clemtek_logo/sound.py      -> renders/clemtek_logo.wav (44.1 kHz stereo 16-bit)

Times match the animation in build_blender.py (60 fps): the sword lands on frame 54.
"""
from __future__ import annotations

import wave
from pathlib import Path

import numpy as np

SR, FPS, DUR = 44100, 60, 252 / 60
IMPACT, TEXT = 54 / FPS, 144 / FPS
# (frame the letter locks, pan -1..1)
LOCKS = [(95, .25), (97, -.1), (106, .6), (109, -.35), (119, -.6), (129, -.9)]
OUT = Path(__file__).resolve().parent / "renders"
N = int(DUR * SR)
rng = np.random.default_rng(5)


def tspan(d):
    return np.arange(int(d * SR)) / SR


def swept_noise(d, f0, f1, width, curve=1.0):
    """Noise through a band whose centre glides f0 -> f1 (Hz); width in octaves."""
    n, win = int(d * SR), 1024
    x = rng.standard_normal(n + 2 * win)
    out, w = np.zeros_like(x), np.hanning(win)
    freqs = np.fft.rfftfreq(win, 1 / SR) + 1
    for i in range(0, n + win, win // 4):
        u = min(1, i / n) ** curve
        fc = f0 * (f1 / f0) ** u
        band = np.exp(-.5 * (np.log2(freqs / fc) / width) ** 2)
        out[i:i + win] += np.fft.irfft(np.fft.rfft(x[i:i + win] * w) * band) * w
    out = out[win // 2:win // 2 + n]
    return out / np.abs(out).max()


def metal(d, base, ratios, decay, bright=1.0):
    """Struck or scraped steel: inharmonic partial pairs that beat against each other."""
    t, out = tspan(d), 0
    for i, r in enumerate(ratios):
        f = base * r
        if f > 17000:
            continue
        env = np.exp(-t / (decay / (1 + .28 * i)))
        for det in (-.0012, .0012):
            out = out + env * np.sin(2 * np.pi * f * (1 + det) * t + rng.uniform(0, 6.28)) / (1 + i) ** (.7 / bright)
    return out / np.abs(out).max()


class Mix:
    def __init__(self):
        self.dry, self.wet = np.zeros((N, 2)), np.zeros((N, 2))

    def add(self, x, at, gain, pan=0.0, send=.3):
        i = int(at * SR)
        x = x[:N - i]
        pan = np.broadcast_to(pan, x.shape) if np.ndim(pan) == 0 else pan[:len(x)]
        a = (pan + 1) * np.pi / 4
        st = np.stack([np.cos(a), np.sin(a)], 1) * (x * gain)[:, None]
        self.dry[i:i + len(x)] += st
        self.wet[i:i + len(x)] += st * send


def reverb(x, d=1.9):
    t = tspan(d)
    n = 1 << (N + len(t)).bit_length()
    out = np.zeros_like(x)
    for c in range(2):
        ir = rng.standard_normal(len(t)) * np.exp(-t / .45)
        ir = np.convolve(ir, np.ones(5) / 5, "same")
        ir[:int(.012 * SR)] = 0
        ir /= np.sqrt((ir ** 2).sum())
        out[:, c] = np.fft.irfft(np.fft.rfft(x[:, c], n) * np.fft.rfft(ir, n), n)[:N]
    return out


def build():
    m = Mix()
    t = tspan(DUR)

    # Ambience: a low drone under everything, with a slow breath of air.
    swell = np.clip(t / .7, 0, 1) ** 1.5
    for f, g in ((36.7, .5), (73.4, .5), (73.9, .35), (110.1, .16)):
        m.add(np.sin(2 * np.pi * f * t) * swell, 0, .075 * g / .5, send=.1)
    m.add(swept_noise(DUR, 260, 520, .6) * swell, 0, .03, send=.5)

    # Swoop (with the sword, left to centre), then the drop.
    d = .62
    s = swept_noise(d, 280, 1500, .55, 1.3) * np.sin(np.pi * np.linspace(0, 1, int(d * SR)) ** 1.5) ** 2
    m.add(s, .06, .34, pan=np.linspace(-.8, .25, len(s)))
    d = IMPACT - .68
    s = swept_noise(d, 700, 3600, .5) * np.linspace(0, 1, int(d * SR)) ** 3
    m.add(s, .68, .30, pan=.25)

    # Landing: thud, strike, then the unsheathing "shiiing" - a rising scrape that blooms into a long ring.
    u = tspan(.8)
    m.add(np.sin(2 * np.pi * (40 * u + 4.2 * (1 - np.exp(-u / .05)))) * np.exp(-u / .2), IMPACT, .75, send=.15)
    m.add(swept_noise(.05, 3500, 1500, 1.2) * np.exp(-tspan(.05) / .010), IMPACT, .75, .15)
    blade = [1, 1.47, 1.93, 2.58, 3.31, 4.12, 5.37]
    m.add(metal(.5, 1480, blade, .10), IMPACT, .40, .15)
    d = .34
    e = np.linspace(0, 1, int(d * SR))
    grit = .65 + .35 * np.sign(np.sin(2 * np.pi * np.cumsum(90 + 170 * e) / SR))     # the edge chattering
    scrape = swept_noise(d, 2600, 8200, .30, .8) * np.convolve(grit, np.ones(60) / 60, "same")
    m.add(scrape * np.minimum(1, e * 14) * (1 - e) ** .8, IMPACT, .48, np.linspace(0, .3, len(e)), send=.5)
    ring = metal(3.2, 2310, blade, .95, 1.25)
    m.add(ring * np.minimum(1, tspan(3.2) / .16) ** 1.2, IMPACT + .04, .27, .15, send=.8)

    # Shards: a scatter of tiny chips, then a ping and soft clunk as each letter locks.
    for _ in range(46):
        at = IMPACT + .08 + rng.beta(1.6, 2.2) * 1.15
        m.add(metal(.12, rng.uniform(2400, 5200), [1, 1.6, 2.3], .022), at, rng.uniform(.015, .05),
              rng.uniform(-.9, .9), .6)
    for k, (f, pan) in enumerate(LOCKS):
        m.add(metal(.5, 880 * 2 ** (([0, 2, 4, 7, 9, 12][k]) / 12), [1, 2.01, 2.76, 4.1], .13), f / FPS, .13, pan, .6)
        v = tspan(.16)
        m.add(np.sin(2 * np.pi * 135 * v) * np.exp(-v / .035), f / FPS, .20, pan * .6, .2)

    # Pad: D add9, swelling as the letters form.
    v = tspan(DUR - IMPACT)
    env = smooth = np.clip(v / 1.5, 0, 1)
    env = smooth * smooth * (3 - 2 * smooth)
    for i, p in enumerate((38, 50, 57, 62, 64, 66, 69)):
        f = 440 * 2 ** ((p - 69) / 12)
        tone = sum(np.sin(2 * np.pi * f * h * (1 + dt) * v + rng.uniform(0, 6.28)) / h ** 1.9
                   for h in (1, 2, 3, 4) for dt in (-.0016, .0016))
        m.add(tone * env, IMPACT, .032, (-1) ** i * .5, .6)

    # "Softworks": a soft rising shimmer.
    for i, p in enumerate((86, 90, 93, 98, 102)):
        w = tspan(1.5)
        f = 440 * 2 ** ((p - 69) / 12)
        bell = (np.sin(2 * np.pi * f * w) + .25 * np.sin(2 * np.pi * f * 2.76 * w)) * np.exp(-w / .45)
        m.add(bell * np.minimum(1, w / .006), TEXT + i * .075, .055, -.5 + i * .25, .9)

    x = m.dry + reverb(m.wet)
    fade = np.clip((DUR - t) / .75, 0, 1) ** 1.5
    x *= fade[:, None]
    x = np.tanh(x / np.abs(x).max() * 1.35)
    return x * .89 / np.abs(x).max()


def main():
    x = build()
    OUT.mkdir(exist_ok=True)
    with wave.open(str(OUT / "clemtek_logo.wav"), "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((x * 32767).astype("<i2").tobytes())
    mono = np.abs(x).max(1)
    print(f"{len(x) / SR:.3f} s, peak {mono.max():.3f} at {mono.argmax() / SR:.4f} s (landing {IMPACT:.4f} s)")
    print("rms per 0.3 s:", [round(float(np.sqrt((x[i:i + SR * 3 // 10] ** 2).mean())), 3)
                             for i in range(0, N, SR * 3 // 10)])


if __name__ == "__main__":
    main()
