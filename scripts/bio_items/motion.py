"""SoftBody.shader's vertex motion in numpy, so the Blender review moves the way the game will (numpy only).

Keep in step with Assets/Shaders/SoftBody.shader `vert()`. Works in Unity object space (x right, y up, z forward/away);
`to_unity` / `from_unity` convert the baked item meshes (Blender axes, tiles) both ways, including the head-first turn of
"along" items.
"""
import math

import numpy as np

TAU = 2 * math.pi
RIPPLE = 2.6    # SoftBody _RippleScale on items (1 on buildings)


def to_unity(a, along):
    a = np.asarray(a, float)
    if along:                                  # head (+X) to +Y, which becomes Unity +Z
        a = np.stack([-a[:, 1], a[:, 0], a[:, 2]], 1)
    return a[:, [0, 2, 1]]


def from_unity(a, along):
    a = a[:, [0, 2, 1]]
    if along:
        a = np.stack([a[:, 1], -a[:, 0], a[:, 2]], 1)
    return a


def heartbeat(t, speed):
    f = (t * speed) % 1.0
    return np.exp(-((f - 0.08) ** 2) * 600) + 0.55 * np.exp(-((f - 0.26) ** 2) * 600)


def move(p, n, axis, s, anim, m, t, scale=1.0):
    """p, n, axis: (k, 3) Unity object space. s: along-part. anim: (k, 3) sway, phase, accent. m: Item.motion (unit
    space distances, multiplied by `scale`). t: the item's clock (time + its seed). Returns moved p and n."""
    p, c = p.copy(), axis.copy()
    ph = anim[:, 1]
    k = 1.0 + m["breathe"] * math.sin(t * 2.2) + m["beat"] * heartbeat(t, m["beatSpeed"])
    p, c = p * k, c * k

    if m["bands"] > 0:
        beads = s * m["bands"] - t * 0.9
        bead = (0.5 + 0.5 * np.cos(TAU * beads)) ** 5
        p += (p - c) * (bead * 1.1)[:, None]

    d = m["drift"] * scale
    p += d * np.stack([np.sin(t * 0.61 + ph * 17), np.sin(t * 0.47 + ph * 29), np.sin(t * 0.53 + ph * 41)], 1)
    a = t * m["swaySpeed"] + ph * TAU - s * 1.8
    w = np.array(m["shape"], float)
    p += (anim[:, 0] * m["sway"] * scale)[:, None] * np.stack([np.sin(a), 0.4 * np.sin(a * 1.31 + 1), np.cos(a * 0.87 + ph * 9)], 1) * w
    r = p * RIPPLE                             # items are small: tighten the ripple so it shows across one
    rip = np.sin(r[:, 0] * 9 + t * 1.3) + np.sin(r[:, 1] * 8 - t * 1.1) + np.sin(r[:, 2] * 10 + t * 0.9)
    p += n * (m["wobble"] * scale * rip / 3)[:, None]

    ang = t * m["spin"]
    cs, sn = math.cos(ang), math.sin(ang)
    rot = lambda v: np.stack([v[:, 0] * cs + v[:, 2] * sn, v[:, 1], -v[:, 0] * sn + v[:, 2] * cs], 1)
    return rot(p), rot(n)
