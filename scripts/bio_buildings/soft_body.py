"""Soft bodies for the Biology concepts: blobs and limbs that melt into one mesh (numpy only, no bpy).

A body is a list of parts, each a limb (a polyline with a radius and colour at every point) or an ellipsoid. They are
joined with a smooth union and meshed with surface nets. Colours blend where parts meet, and the creases are shaded
into the vertex colours, so one unlit shader draws everything. build_meshes.py bakes the game's meshes with this.

Every vertex also carries what the shader needs to move it (see ATTRS): the nearest point on its part's centre line, how
far along the part it is, how much it sways, the part's own phase, and how much of the field's colour it takes.
"""
import numpy as np


def rgb(h):
    c = np.array([int(h[i:i + 2], 16) / 255 for i in (1, 3, 5)])
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


ATTRS = ["r", "g", "b", "ax", "ay", "az", "s", "sway", "phase", "accent"]


def limb(pts, r, col, col2=None, k=None, sway=(0, 0), phase=0.0, accent=(0, 0)):
    """pts: polyline. r: (start, end) or one radius per point. The colour, sway and accent run from start to end."""
    pts = np.array(pts, float)
    n = len(pts)
    r = np.interp(np.linspace(0, 1, n), np.linspace(0, 1, len(r)), r)
    t = np.linspace(0, 1, n)[:, None]
    c = rgb(col) * (1 - t) + rgb(col2 or col) * t
    ramp = lambda v: v[0] + (v[1] - v[0]) * t
    return ("limb", pts, r, np.concatenate([c, pts, t, ramp(sway), 0 * t + phase, ramp(accent)], 1), k)


def ball(c, r, col, rot=0.0, k=None, sway=0.0, phase=0.0, accent=0.0, s=0.0):
    """Ellipsoid; r is one radius or three, rot turns it about Z."""
    r = np.array([r] * 3 if np.isscalar(r) else r, float)
    return ("ball", np.array(c, float), r, np.array([*rgb(col), *c, s, sway, phase, accent]), k, rot)


def _part(part, p):
    """Distance and attributes of one part at points p (n, 3)."""
    if part[0] == "ball":
        _, c, r, col, _, rot = part
        q = p - c
        if rot:
            cs, sn = np.cos(-rot), np.sin(-rot)
            q = np.stack([q[:, 0] * cs - q[:, 1] * sn, q[:, 0] * sn + q[:, 1] * cs, q[:, 2]], 1)
        k0, k1 = np.linalg.norm(q / r, axis=1), np.linalg.norm(q / r ** 2, axis=1)
        d = np.where(k1 > 1e-6, k0 * (k0 - 1) / np.maximum(k1, 1e-6), -r.min())
        return d, np.broadcast_to(col, (len(p), len(ATTRS)))
    _, pts, r, c, _ = part
    best = np.full(len(p), 1e9)
    col = np.zeros((len(p), len(ATTRS)))
    for i in range(len(pts) - 1):
        a, ab = pts[i], pts[i + 1] - pts[i]
        t = np.clip((p - a) @ ab / max(ab @ ab, 1e-12), 0, 1)
        d = np.linalg.norm(p - a - t[:, None] * ab, axis=1) - (r[i] + (r[i + 1] - r[i]) * t)
        m = d < best
        best[m] = d[m]
        col[m] = (c[i] + (c[i + 1] - c[i]) * t[:, None])[m]
    return best, col


def field(parts, p, k):
    """Smooth union distance and blended attributes."""
    d, col = _part(parts[0], p)
    col = np.array(col)
    for part in parts[1:]:
        d2, c2 = _part(part, p)
        kk = part[4] or k
        h = np.clip(0.5 + 0.5 * (d - d2) / kk, 0, 1)
        d = d * (1 - h) + d2 * h - kk * h * (1 - h)
        col = col * (1 - h[:, None]) + c2 * h[:, None]
    return d, col


def mesh(parts, k=0.05, cell=0.022, pad=0.06, ao=0.1, floor=True):
    """Returns vertices, quads, normals and colours (rgb = colour, a = how open the spot is: 0 in a crease)."""
    lo, hi = np.full(3, 1e9), np.full(3, -1e9)
    for q in parts:
        pts, r = (q[1][None], q[2].max()) if q[0] == "ball" else (q[1], q[2].max())
        lo, hi = np.minimum(lo, pts.min(0) - r), np.maximum(hi, pts.max(0) + r)
    lo, hi = lo - pad, hi + pad
    n = np.ceil((hi - lo) / cell).astype(int) + 1
    ax = [lo[i] + cell * np.arange(n[i]) for i in range(3)]
    grid = np.stack(np.meshgrid(*ax, indexing="ij"), -1)
    f = field(parts, grid.reshape(-1, 3), k)[0].reshape(n)

    inside = f < 0
    acc, cnt = np.zeros((*(n - 1), 3)), np.zeros(n - 1)
    corners = [(i, j, l) for i in (0, 1) for j in (0, 1) for l in (0, 1)]
    at = lambda a, o: a[o[0]:n[0] - 1 + o[0], o[1]:n[1] - 1 + o[1], o[2]:n[2] - 1 + o[2]]
    for a in corners:
        for x in range(3):
            if a[x]:
                continue
            b = tuple(v + (i == x) for i, v in enumerate(a))
            fa, fb = at(f, a), at(f, b)
            m = (fa < 0) != (fb < 0)
            t = np.where(m, fa / np.where(m, fa - fb, 1), 0)
            e = np.zeros((*m.shape, 3)) + np.array(a)
            e[..., x] += t
            acc += e * m[..., None]
            cnt += m
    has = cnt > 0
    idx = np.full(has.shape, -1)
    idx[has] = np.arange(has.sum())
    v = lo + cell * (np.argwhere(has) + acc[has] / cnt[has][:, None])

    quads = []
    for x in range(3):
        u, w = (x + 1) % 3, (x + 2) % 3
        s0 = [slice(None)] * 3
        s1 = [slice(None)] * 3
        s0[x], s1[x] = slice(0, -1), slice(1, None)
        e = np.argwhere(inside[tuple(s0)] != inside[tuple(s1)])
        e = e[(e[:, u] > 0) & (e[:, w] > 0) & (e[:, u] < n[u] - 1) & (e[:, w] < n[w] - 1)]
        du, dw = np.eye(3, dtype=int)[u], np.eye(3, dtype=int)[w]
        q = np.stack([idx[tuple((e - o).T)] for o in (du + dw, dw, 0 * du, du)], 1)
        flip = ~inside[tuple(e.T)]
        q[flip] = q[flip][:, ::-1]
        quads.append(q)
    quads = np.concatenate(quads)

    for _ in range(2):   # pull the vertices onto the true surface
        v = v - np.clip(field(parts, v, k)[0], -cell, cell)[:, None] * grad(parts, v, k) * 0.8
    nrm = grad(parts, v, k)
    col, anim = shade(parts, v, nrm, k, ao, floor)
    return v, quads, nrm, col, anim


def grad(parts, p, k, h=0.004):
    e = h * np.eye(3)
    g = np.stack([field(parts, p + e[i], k)[0] - field(parts, p - e[i], k)[0] for i in range(3)], 1)
    return g / np.maximum(np.linalg.norm(g, axis=1, keepdims=True), 1e-9)


def shade(parts, v, nrm, k, ao=0.1, floor=True):
    at = field(parts, v, k)[1]
    open_ = np.ones(len(v))
    for s in (0.35, 1.0):
        open_ *= np.clip(field(parts, v + nrm * ao * s, k)[0] / (ao * s), 0.0, 1) ** 0.6
    if floor:
        open_ *= np.clip(0.45 + v[:, 2] / 0.22, 0, 1)
    return np.concatenate([at[:, :3], open_[:, None]], 1), at[:, 3:]


def tube(part, parts=None, k=0.05, sides=6, rings=14, floor=True, caps=True):
    """A thin limb as a plain tube: far fewer triangles than a grid needs. Shaded as a part of `parts`, so the join is soft."""
    _, pts, rad, at, _ = part
    u = np.linspace(0, len(pts) - 1, rings)
    if caps:   # two extra rings round each end
        u = np.concatenate([[0, 0], u, [len(pts) - 1] * 2])
    pick = lambda a: np.stack([np.interp(u, np.arange(len(pts)), a[:, i]) for i in range(a.shape[1])], 1)
    c, rr = pick(pts), np.interp(u, np.arange(len(pts)), rad)
    middle = np.concatenate([c, u[:, None] / (len(pts) - 1)], 1)
    d = np.gradient(pick(pts) if not caps else pick(pts)[2:-2], axis=0)
    d /= np.maximum(np.linalg.norm(d, axis=1, keepdims=True), 1e-9)
    if caps:
        d = np.concatenate([d[:1]] * 2 + [d] + [d[-1:]] * 2)
        for i, (push, shrink) in ((0, (-1.0, 0.02)), (1, (-0.7, 0.7)), (-2, (0.7, 0.7)), (-1, (1.0, 0.02))):
            c[i] = c[i] + d[i] * rr[i] * push
            rr[i] *= shrink
    side = np.cross(d[0], [0, 0, 1] if abs(d[0][2]) < 0.9 else [1, 0, 0])
    v = []
    for i in range(len(c)):   # carry the frame along, so the tube doesn't twist
        side = side - d[i] * (side @ d[i])
        side /= np.linalg.norm(side)
        up = np.cross(d[i], side)
        for j in range(sides):
            a = 2 * np.pi * j / sides
            v.append(c[i] + rr[i] * (np.cos(a) * side + np.sin(a) * up))
    v = np.array(v)
    n = np.arange(len(c) - 1)[:, None] * sides + np.arange(sides)
    m = np.arange(len(c) - 1)[:, None] * sides + (np.arange(sides) + 1) % sides
    quads = np.stack([n, m, m + sides, n + sides], -1).reshape(-1, 4)
    parts = parts or [part]
    nrm = grad(parts, v, k)
    col, anim = shade(parts, v, nrm, k, floor=floor)
    anim[:, :4] = np.repeat(middle, sides, 0)   # exact, so a part that hasn't grown yet shrinks to nothing
    return v, quads, nrm, col, anim


def join(*meshes):
    out, base = [[] for _ in range(5)], 0
    for me in meshes:
        for i, a in enumerate(me):
            out[i].append(a + base if i == 1 else a)
        base += len(me[0])
    return tuple(np.concatenate(a) for a in out)


def sphere(part, rings=8, seg=12, floor=False):
    """A ball part as a plain sphere."""
    _, c, r, _, _, rot = part
    v = [(np.sin(np.pi * i / rings) * np.cos(2 * np.pi * j / seg), np.sin(np.pi * i / rings) * np.sin(2 * np.pi * j / seg),
          np.cos(np.pi * i / rings)) for i in range(rings + 1) for j in range(seg)]
    v = np.array(v) * r
    cs, sn = np.cos(rot), np.sin(rot)
    v = np.stack([v[:, 0] * cs - v[:, 1] * sn, v[:, 0] * sn + v[:, 1] * cs, v[:, 2]], 1) + c
    i = np.arange(rings)[:, None] * seg + np.arange(seg)
    j = np.arange(rings)[:, None] * seg + (np.arange(seg) + 1) % seg
    quads = np.stack([i, i + seg, j + seg, j], -1).reshape(-1, 4)
    nrm = grad([part], v, 0.01)
    col, anim = shade([part], v, nrm, 0.01, floor=floor)
    return v, quads, nrm, col, anim
