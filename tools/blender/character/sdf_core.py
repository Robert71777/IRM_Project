"""Small numpy signed-distance-field toolkit used to 'sculpt' the hiker procedurally.

Everything is deterministic. Distances are in metres, Blender world space (Z up, character
faces -Y).  Primitive .dist(x, y, z) accepts broadcastable float32 arrays (grid sub-boxes or
flat point lists) and returns an array of the broadcast shape.
"""
import math
import numpy as np

F32 = np.float32
FAR = 1.0  # "outside everything" distance used to initialise grids
DISP_BAND = 0.012  # displacement ops are only evaluated this close to the surface


def _f(v):
    return tuple(float(a) for a in v)


def norm(v):
    v = np.asarray(v, dtype=np.float64)
    return v / max(np.linalg.norm(v), 1e-12)


def frame_from_axis(axis, up_hint=(0.0, 0.0, 1.0)):
    """Rotation matrix (columns = local x, y, z in world) with local z along `axis`."""
    z = norm(axis)
    up = np.asarray(up_hint, dtype=np.float64)
    if abs(np.dot(up, z)) > 0.95:
        up = np.array([0.0, 1.0, 0.0]) if abs(z[1]) < 0.9 else np.array([1.0, 0.0, 0.0])
    x = norm(np.cross(up, z))
    y = np.cross(z, x)
    return np.stack([x, y, z], axis=1)


def rot_euler(rx=0.0, ry=0.0, rz=0.0):
    cx, sx = math.cos(rx), math.sin(rx)
    cy, sy = math.cos(ry), math.sin(ry)
    cz, sz = math.cos(rz), math.sin(rz)
    Rx = np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
    Ry = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
    Rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    return Rz @ Ry @ Rx


class Local:
    """World -> local transform helper (origin + rotation, columns are local axes)."""

    def __init__(self, origin, R=None):
        self.o = _f(origin)
        R = np.eye(3) if R is None else np.asarray(R, dtype=np.float64)
        self.R = [[float(R[i, j]) for j in range(3)] for i in range(3)]

    def to_local(self, x, y, z):
        o, R = self.o, self.R
        dx, dy, dz = x - o[0], y - o[1], z - o[2]
        lx = R[0][0] * dx + R[1][0] * dy + R[2][0] * dz
        ly = R[0][1] * dx + R[1][1] * dy + R[2][1] * dz
        lz = R[0][2] * dx + R[1][2] * dy + R[2][2] * dz
        return lx, ly, lz


def smin(a, b, k):
    if k <= 0:
        return np.minimum(a, b)
    h = np.clip(0.5 + 0.5 * (b - a) / k, 0.0, 1.0)
    return b + (a - b) * h - k * h * (1.0 - h)


def smax(a, b, k):
    return -smin(-a, -b, k)


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


# --------------------------------------------------------------------------------------
# Primitives
# --------------------------------------------------------------------------------------
class Prim:
    lo = (0.0, 0.0, 0.0)
    hi = (0.0, 0.0, 0.0)

    def dist(self, x, y, z):
        raise NotImplementedError


class Sphere(Prim):
    def __init__(self, c, r):
        self.c, self.r = _f(c), float(r)
        self.lo = tuple(a - self.r for a in self.c)
        self.hi = tuple(a + self.r for a in self.c)

    def dist(self, x, y, z):
        c = self.c
        return np.sqrt((x - c[0]) ** 2 + (y - c[1]) ** 2 + (z - c[2]) ** 2) - self.r


class Ellipsoid(Prim):
    def __init__(self, c, radii, R=None):
        self.L = Local(c, R)
        self.r = _f(radii)
        m = max(self.r)
        self.lo = tuple(a - m for a in _f(c))
        self.hi = tuple(a + m for a in _f(c))

    def dist(self, x, y, z):
        lx, ly, lz = self.L.to_local(x, y, z)
        rx, ry, rz = self.r
        k0 = np.sqrt((lx / rx) ** 2 + (ly / ry) ** 2 + (lz / rz) ** 2)
        k1 = np.sqrt((lx / (rx * rx)) ** 2 + (ly / (ry * ry)) ** 2 + (lz / (rz * rz)) ** 2)
        return k0 * (k0 - 1.0) / np.maximum(k1, 1e-9)


class Capsule(Prim):
    """Tapered capsule a->b with radii ra->rb. Optional oval section: sx, sy scale the
    two perpendicular axes (local x = perpendicular to axis and `up`, local y = other)."""

    def __init__(self, a, b, ra, rb=None, sx=1.0, sy=1.0, up=(0.0, 0.0, 1.0)):
        a = np.asarray(a, dtype=np.float64)
        b = np.asarray(b, dtype=np.float64)
        rb = ra if rb is None else rb
        self.a, self.b = _f(a), _f(b)
        self.ra, self.rb = float(ra), float(rb)
        self.len = float(np.linalg.norm(b - a))
        self.L = Local(a, frame_from_axis(b - a, up))
        self.sx, self.sy = float(sx), float(sy)
        m = max(ra, rb) * max(sx, sy, 1.0)
        self.lo = tuple(float(min(a[i], b[i]) - m) for i in range(3))
        self.hi = tuple(float(max(a[i], b[i]) + m) for i in range(3))

    def dist(self, x, y, z):
        lx, ly, lz = self.L.to_local(x, y, z)
        t = np.clip(lz / max(self.len, 1e-9), 0.0, 1.0)
        dz = lz - t * self.len
        if self.sx != 1.0 or self.sy != 1.0:
            s = min(self.sx, self.sy)
            lx = lx / self.sx * s
            ly = ly / self.sy * s
            r = (self.ra + (self.rb - self.ra) * t) * s
        else:
            r = self.ra + (self.rb - self.ra) * t
        return np.sqrt(lx * lx + ly * ly + dz * dz) - r


class RoundBox(Prim):
    def __init__(self, c, half, r=0.0, R=None):
        self.L = Local(c, R)
        self.h = _f(half)
        self.r = float(r)
        m = math.sqrt(sum(v * v for v in self.h)) + self.r
        self.lo = tuple(a - m for a in _f(c))
        self.hi = tuple(a + m for a in _f(c))

    def dist(self, x, y, z):
        lx, ly, lz = self.L.to_local(x, y, z)
        qx = np.abs(lx) - (self.h[0] - self.r)
        qy = np.abs(ly) - (self.h[1] - self.r)
        qz = np.abs(lz) - (self.h[2] - self.r)
        out = np.sqrt(np.maximum(qx, 0) ** 2 + np.maximum(qy, 0) ** 2 + np.maximum(qz, 0) ** 2)
        inn = np.minimum(np.maximum(qx, np.maximum(qy, qz)), 0.0)
        return out + inn - self.r


class Torus(Prim):
    """Torus around local z axis (axis given in world)."""

    def __init__(self, c, axis, R_major, r_minor, sz=1.0):
        self.L = Local(c, frame_from_axis(axis))
        self.Rm, self.rm, self.sz = float(R_major), float(r_minor), float(sz)
        m = self.Rm + self.rm * max(1.0, sz)
        self.lo = tuple(a - m for a in _f(c))
        self.hi = tuple(a + m for a in _f(c))

    def dist(self, x, y, z):
        lx, ly, lz = self.L.to_local(x, y, z)
        q = np.sqrt(lx * lx + ly * ly) - self.Rm
        return np.sqrt(q * q + (lz / self.sz) ** 2) - self.rm


class Func(Prim):
    """Arbitrary function prim with an explicit bbox."""

    def __init__(self, fn, lo, hi):
        self.fn = fn
        self.lo, self.hi = _f(lo), _f(hi)

    def dist(self, x, y, z):
        return self.fn(x, y, z)


class Group(Prim):
    """Evaluates a child op list in isolation (own blending), then optional post fn."""

    def __init__(self, ops, post=None, pad=0.0):
        self.ops = ops
        self.post = post
        lo = np.min([o[1].lo for o in ops if o[0] == 'add'], axis=0) - pad
        hi = np.max([o[1].hi for o in ops if o[0] == 'add'], axis=0) + pad
        self.lo, self.hi = _f(lo), _f(hi)

    def dist(self, x, y, z):
        shape = np.broadcast_shapes(np.shape(x), np.shape(y), np.shape(z))
        d = np.full(shape, FAR, dtype=F32)
        for op in self.ops:
            d = apply_op(d, op, x, y, z)
        if self.post is not None:
            d = self.post(d, x, y, z)
        return d


def apply_op(d, op, x, y, z):
    kind, prim, k = op[0], op[1], op[2]
    v = prim.dist(x, y, z)
    if kind == 'add':
        return smin(d, v, k)
    if kind == 'sub':
        return smax(d, -v, k)
    if kind == 'int':
        return smax(d, v, k)
    if kind == 'disp':
        return d + v
    raise ValueError(kind)


def op_bbox(op):
    kind, prim, k = op[0], op[1], op[2]
    pad = abs(k) + 1e-4
    return np.asarray(prim.lo) - pad, np.asarray(prim.hi) + pad


# --------------------------------------------------------------------------------------
# Evaluation
# --------------------------------------------------------------------------------------
def eval_points(ops, P, chunk=400000):
    """Evaluate op list at points P (N,3). Ops outside their bbox are skipped per point."""
    P = np.asarray(P, dtype=F32)
    out = np.full(len(P), FAR, dtype=F32)
    boxes = [op_bbox(op) for op in ops]
    for s in range(0, len(P), chunk):
        Q = P[s:s + chunk]
        d = np.full(len(Q), FAR, dtype=F32)
        for op, (lo, hi) in zip(ops, boxes):
            if op[0] == 'int':
                d = apply_op(d, op, Q[:, 0], Q[:, 1], Q[:, 2])
                continue
            m = np.all((Q >= lo) & (Q <= hi), axis=1)
            idx = np.nonzero(m)[0]
            if len(idx) == 0:
                continue
            if op[0] == 'disp':
                idx = idx[np.abs(d[idx]) < DISP_BAND]
                if len(idx) == 0:
                    continue
            q = Q[idx]
            d[idx] = apply_op(d[idx], op, q[:, 0], q[:, 1], q[:, 2]).astype(F32)
        out[s:s + chunk] = d
    return out


def eval_grid_slab(ops, origin, h, shape, k0, k1):
    """Evaluate z-layers [k0, k1) of a regular grid. Returns (nx, ny, k1-k0) float32."""
    nx, ny, nz = shape
    D = np.full((nx, ny, k1 - k0), FAR, dtype=F32)
    ox, oy, oz = origin
    for op in ops:
        lo, hi = op_bbox(op)
        i0 = max(0, int(math.floor((lo[0] - ox) / h)))
        i1 = min(nx, int(math.ceil((hi[0] - ox) / h)) + 1)
        j0 = max(0, int(math.floor((lo[1] - oy) / h)))
        j1 = min(ny, int(math.ceil((hi[1] - oy) / h)) + 1)
        g0 = max(k0, int(math.floor((lo[2] - oz) / h)))
        g1 = min(k1, int(math.ceil((hi[2] - oz) / h)) + 1)
        if op[0] == 'int':
            i0, i1, j0, j1, g0, g1 = 0, nx, 0, ny, k0, k1
        if i0 >= i1 or j0 >= j1 or g0 >= g1:
            continue
        x = (ox + h * np.arange(i0, i1, dtype=np.float64)).astype(F32)[:, None, None]
        y = (oy + h * np.arange(j0, j1, dtype=np.float64)).astype(F32)[None, :, None]
        z = (oz + h * np.arange(g0, g1, dtype=np.float64)).astype(F32)[None, None, :]
        sub = D[i0:i1, j0:j1, g0 - k0:g1 - k0]
        if op[0] == 'disp':
            m = np.abs(sub) < DISP_BAND
            if not m.any():
                continue
            X, Y, Z = np.broadcast_arrays(x, y, z)
            sub[m] += np.asarray(op[1].dist(X[m], Y[m], Z[m]), dtype=F32)
            continue
        D[i0:i1, j0:j1, g0 - k0:g1 - k0] = apply_op(sub, op, x, y, z).astype(F32)
    return D


def surface_nets(ops, lo, hi, h, slab=40, log=print):
    """Polygonise the zero level set of the op list inside box [lo, hi] at voxel size h.

    Returns (verts (V,3) float64, quads (Q,4) int64). Quads are wound CCW seen from outside.
    """
    lo = np.asarray(lo, dtype=np.float64)
    hi = np.asarray(hi, dtype=np.float64)
    shape = tuple(int(math.ceil((hi[i] - lo[i]) / h)) + 1 for i in range(3))
    nx, ny, nz = shape
    log(f"  surface nets grid {shape} = {nx*ny*nz/1e6:.1f}M points, h={h*1000:.2f}mm")
    cny, cnz = ny - 1, nz - 1

    def cid(i, j, k):
        return (i.astype(np.int64) * cny + j) * cnz + k

    cell_ids, cell_pos = [], []
    quads = []
    k0 = 0
    while k0 < nz - 1:
        k1 = min(nz, k0 + slab + 1)          # points layers [k0, k1)
        m = k1 - k0
        D = eval_grid_slab(ops, lo, h, shape, k0, k1)
        inside = D < 0
        own = m - 1                            # owned cell layers: local [0, m-2]
        # ---- edge crossings -> accumulate into cells
        acc_ids, acc_pts = [], []
        for axis in range(3):
            if axis == 0:
                a, b = D[:-1, :, :], D[1:, :, :]
            elif axis == 1:
                a, b = D[:, :-1, :], D[:, 1:, :]
            else:
                a, b = D[:, :, :-1], D[:, :, 1:]
            sc = (a < 0) != (b < 0)
            ii, jj, kk = np.nonzero(sc)
            if len(ii) == 0:
                continue
            da = a[ii, jj, kk].astype(np.float64)
            db = b[ii, jj, kk].astype(np.float64)
            t = da / (da - db)
            px = lo[0] + h * (ii + (t if axis == 0 else 0.0))
            py = lo[1] + h * (jj + (t if axis == 1 else 0.0))
            pz = lo[2] + h * (kk + k0 + (t if axis == 2 else 0.0))
            pts = np.stack([px, py, pz], axis=1)
            # adjacent cells (the two other axes take offsets -1 / 0)
            if axis == 0:
                offs = [(0, -1, -1), (0, 0, -1), (0, -1, 0), (0, 0, 0)]
            elif axis == 1:
                offs = [(-1, 0, -1), (0, 0, -1), (-1, 0, 0), (0, 0, 0)]
            else:
                offs = [(-1, -1, 0), (0, -1, 0), (-1, 0, 0), (0, 0, 0)]
            for oi, oj, ok in offs:
                ci, cj, ck = ii + oi, jj + oj, kk + ok
                valid = (ci >= 0) & (ci < nx - 1) & (cj >= 0) & (cj < ny - 1) & (ck >= 0) & (ck < own)
                if not valid.any():
                    continue
                acc_ids.append(cid(ci[valid], cj[valid], ck[valid] + k0))
                acc_pts.append(pts[valid])
            # ---- faces from this axis' edges
            if axis == 0:
                f = (jj >= 1) & (jj <= ny - 2) & (kk + k0 >= 1) & (kk + k0 <= nz - 2) & (kk < own)
                i_, j_, k_ = ii[f], jj[f], kk[f] + k0
                q = np.stack([cid(i_, j_ - 1, k_ - 1), cid(i_, j_, k_ - 1), cid(i_, j_, k_), cid(i_, j_ - 1, k_)], 1)
                flip = ~(a[ii[f], jj[f], kk[f]] < 0)
            elif axis == 1:
                f = (ii >= 1) & (ii <= nx - 2) & (kk + k0 >= 1) & (kk + k0 <= nz - 2) & (kk < own)
                i_, j_, k_ = ii[f], jj[f], kk[f] + k0
                q = np.stack([cid(i_ - 1, j_, k_ - 1), cid(i_ - 1, j_, k_), cid(i_, j_, k_), cid(i_, j_, k_ - 1)], 1)
                flip = ~(a[ii[f], jj[f], kk[f]] < 0)
            else:
                f = (ii >= 1) & (ii <= nx - 2) & (jj >= 1) & (jj <= ny - 2)
                i_, j_, k_ = ii[f], jj[f], kk[f] + k0
                q = np.stack([cid(i_ - 1, j_ - 1, k_), cid(i_, j_ - 1, k_), cid(i_, j_, k_), cid(i_ - 1, j_, k_)], 1)
                flip = ~(a[ii[f], jj[f], kk[f]] < 0)
            q[flip] = q[flip][:, ::-1]
            quads.append(q)
        if acc_ids:
            ids = np.concatenate(acc_ids)
            pts = np.concatenate(acc_pts)
            u, inv = np.unique(ids, return_inverse=True)
            cnt = np.bincount(inv, minlength=len(u)).astype(np.float64)
            pos = np.stack([np.bincount(inv, weights=pts[:, c], minlength=len(u)) for c in range(3)], 1) / cnt[:, None]
            cell_ids.append(u)
            cell_pos.append(pos)
        del D, inside
        k0 = k1 - 1
    ids = np.concatenate(cell_ids)
    pos = np.concatenate(cell_pos)
    order = np.argsort(ids)
    ids, pos = ids[order], pos[order]
    Q = np.concatenate(quads) if quads else np.zeros((0, 4), np.int64)
    Qi = np.searchsorted(ids, Q)
    Qi = np.clip(Qi, 0, len(ids) - 1)
    ok = np.all(ids[Qi] == Q, axis=1)
    if not ok.all():
        log(f"  warning: {np.count_nonzero(~ok)} quads reference missing cells (dropped)")
    return pos, Qi[ok]


def project_to_surface(ops, P, iters=3, eps=4e-4, max_step=0.004):
    """Newton-project points onto the zero level set (keeps surface-nets output crisp)."""
    P = np.asarray(P, dtype=np.float64).copy()
    for _ in range(iters):
        d = eval_points(ops, P).astype(np.float64)
        g = np.zeros_like(P)
        for c in range(3):
            e = np.zeros(3)
            e[c] = eps
            g[:, c] = (eval_points(ops, P + e) - eval_points(ops, P - e)) / (2 * eps)
        # conservative step along the unit gradient: inside wide smooth-union blends |grad| < 1 and the
        # full Newton step (d/|g|^2) overshoots, which used to leave ridges along the blend creases
        gl = np.maximum(np.sqrt((g * g).sum(1)), 1e-6)
        step = (d / gl)[:, None] * g * np.minimum(1.0, gl)[:, None]
        sl = np.linalg.norm(step, axis=1)
        sc = np.minimum(1.0, max_step / np.maximum(sl, 1e-12))
        P -= step * sc[:, None]
    return P


# --------------------------------------------------------------------------------------
# Noise (deterministic value noise)
# --------------------------------------------------------------------------------------
def _hash(ix, iy, iz, seed):
    h = (ix * 73856093) ^ (iy * 19349663) ^ (iz * 83492791) ^ (seed * 2654435761)
    h = (h ^ (h >> 13)) * 1274126177
    h = h ^ (h >> 16)
    return (h & 0xFFFF).astype(np.float32) / 65535.0


def vnoise(x, y, z, freq=1.0, seed=0):
    """Value noise in [-1, 1]."""
    x = np.asarray(x, dtype=np.float64) * freq
    y = np.asarray(y, dtype=np.float64) * freq
    z = np.asarray(z, dtype=np.float64) * freq
    x, y, z = np.broadcast_arrays(x, y, z)
    xi, yi, zi = np.floor(x), np.floor(y), np.floor(z)
    fx, fy, fz = x - xi, y - yi, z - zi
    ux, uy, uz = fx * fx * (3 - 2 * fx), fy * fy * (3 - 2 * fy), fz * fz * (3 - 2 * fz)
    xi, yi, zi = xi.astype(np.int64), yi.astype(np.int64), zi.astype(np.int64)
    out = 0.0
    for dx in (0, 1):
        wx = ux if dx else (1 - ux)
        for dy in (0, 1):
            wy = uy if dy else (1 - uy)
            for dz in (0, 1):
                wz = uz if dz else (1 - uz)
                out = out + wx * wy * wz * _hash(xi + dx, yi + dy, zi + dz, seed)
    return (out * 2.0 - 1.0).astype(np.float32)


def fbm(x, y, z, freq=1.0, octaves=3, seed=0):
    s, a, tot = 0.0, 1.0, 0.0
    for o in range(octaves):
        s = s + a * vnoise(x, y, z, freq * (2 ** o), seed + o * 17)
        tot += a
        a *= 0.5
    return s / tot
