import math
import numpy as np

D = math.radians

# ---------- look ----------
SLEEVE = [0.12, 0.13, 0.30,   0.25, 0.29, 0.58,   0.42, 0.47, 0.80]
CUFF = [0.10, 0.11, 0.26,   0.21, 0.25, 0.52,   0.36, 0.41, 0.72]
COL = np.array([0.0] * 9 + SLEEVE + CUFF, dtype=np.float64)

# skin: blush radius, blush amount, crease amount, albedo(3), rosy(3), key strength, sss strength, exposure, sss colour(3)
SK = np.array([0.20, 0.45, 0.55,
               0.99, 0.72, 0.53,
               0.95, 0.60, 0.47,
               0.98, 0.30, 1.45,
               1.00, 0.50, 0.30], dtype=np.float64)

# ---------- rig ----------
W = np.array([0.0, -0.66, 0.0])
E = np.array([0.0, -3.70, 0.0])
PALM = np.array([0.0, -0.08, 0.0, 0.29, 0.25, 0.0, 0.25, 0.15, 0.10])
KS = np.array([0.16, 0.20, 0.17, 0.0, 0.20])
MOUNDS = np.array([
    [0.24, -0.32, 0.09, 0.23],     # thumb mound
    [-0.26, -0.30, 0.06, 0.20],    # heel on the pinky side
    [0.00, 0.20, 0.07, 0.19],      # soft pad under the fingers
])
CL = np.array([0.335, 0.010, 30.0, -0.60, -0.92, 0.05, -0.84, -4.5, 0.39, 0.50, 0.012])

# name, base x, base y, length, (fan open, fan fist), (r base, r tip), curls open (4), curls fist (4), flop
FINGERS = [
    ("index",  0.355, 0.27, 0.80, (7.5, 3.0),   (0.128, 0.110), (3, 4, 5, 4), (70, 72, 60, 45), 1.00),
    ("middle", 0.118, 0.30, 0.89, (1.5, 1.0),   (0.132, 0.113), (2, 4, 5, 4), (72, 74, 62, 46), 0.92),
    ("ring",  -0.118, 0.28, 0.83, (-5.0, -1.0), (0.128, 0.110), (3, 5, 5, 4), (72, 74, 62, 46), 1.06),
    ("pinky", -0.348, 0.21, 0.65, (-11.5, -4.0), (0.116, 0.100), (4, 6, 6, 5), (70, 72, 60, 45), 1.30),
]
SEG = (0.30, 0.27, 0.23, 0.20)
THUMB = dict(base=(0.25, -0.36, 0.04), length=0.72, radii=(0.155, 0.128),
             fan=(46.0, -32.0), curls=((5, 5, 4, 3), (26, 22, 16, 12)))

# ---------- timing (unchanged: you liked the motion) ----------
FPS = 45
P = 2.0 / 3.0
TILT = -4.0
AMP = 22.0
ARM_AMP = 5.0
ARM_LEAD = 0.08
TURN = 9.0
FOLLOW = 12.0
LAGS = ((0.030, 0.22), (0.050, 0.28), (0.070, 0.32), (0.090, 0.36))
N_TL = 2
T_CLOSE = P / 2 + N_TL * P
T_END = T_CLOSE + P / 2


def sw(tau):
    tau = min(max(tau, 0.0), T_END)
    x = 2 * math.pi * tau / P
    return -(math.cos(x) - 0.12 * math.cos(3 * x)) / 0.88


def swv(tau):
    h = 1e-4
    return (sw(tau + h) - sw(tau - h)) / (2 * h)


VMAX = max(abs(swv(P / 2 * 0.5 + k * 1e-3)) for k in range(400))


def back_out(x, s=1.9):
    x = min(max(x, 0.0), 1.0) - 1
    return 1 + x * x * ((s + 1) * x + s)


def ease_in_cubic(x):
    x = min(max(x, 0.0), 1.0)
    return x * x * x


def openness(tau):
    if tau < T_CLOSE:
        return back_out(tau / (0.85 * P / 2))
    return 1.0 - ease_in_cubic((tau - T_CLOSE) / (0.9 * P / 2))


def rodrigues(v, axis, ang):
    n = np.linalg.norm(axis)
    if n < 1e-9:
        return v
    axis = axis / n
    c, s = math.cos(ang), math.sin(ang)
    return v * c + np.cross(axis, v) * s + axis * np.dot(axis, v) * (1 - c)


def chain(base, fan_deg, length, r0, r1, curls, side_bends, group):
    """4 short segments with a continuous taper: bends smoothly, no knuckle bumps."""
    z = np.array([0.0, 0.0, 1.0])
    u = rodrigues(np.array([0.0, 1.0, 0.0]), z, D(-fan_deg))
    p = np.array(base, dtype=float)
    out = []
    acc = 0.0
    for k in range(4):
        u = rodrigues(u, z, side_bends[k])
        u = rodrigues(u, np.cross(u, z), D(curls[k]))
        q = p + u * (length * SEG[k])
        ra = r0 + (r1 - r0) * acc
        acc += SEG[k]
        rb = r0 + (r1 - r0) * acc
        out.append([*p, *q, ra, rb, group])
        p = q
    return out, p


def lerp(a, b, t):
    return a + (b - a) * t


def rot(theta, phi=0.0):
    cz, sz = math.cos(theta), math.sin(theta)
    cy, sy = math.cos(phi), math.sin(phi)
    Rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    Ry = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
    return Rz @ Ry


def build(tau):
    o = openness(tau)
    s = sw(tau)
    theta = D(TILT + AMP * s)
    phi = D(TURN * sw(tau - 0.05))
    alpha = D(ARM_AMP * sw(tau + ARM_LEAD))

    rows = []
    tips = []
    tf = lerp(THUMB['fan'][1], THUMB['fan'][0], o)
    tc = [lerp(THUMB['curls'][1][k], THUMB['curls'][0][k], o) for k in range(4)]
    tv = swv(tau - 0.05) / VMAX
    tb = [0.0, D(FOLLOW) * 0.15 * tv * o, D(FOLLOW) * 0.22 * tv * o, D(FOLLOW) * 0.28 * tv * o]
    th, ttip = chain(THUMB['base'], tf, THUMB['length'], *THUMB['radii'], tc, tb, 1)
    rows += th
    tips.append(ttip - (th[-1][3:6] - np.array(th[-1][0:3])) * 0.15)
    mid_tip = None
    for n, (name, bx, by, ln, fans, radii, c_open, c_fist, flop) in enumerate(FINGERS):
        fan = lerp(fans[1], fans[0], o)
        curls = [lerp(c_fist[k], c_open[k], o) for k in range(4)]
        bends = []
        for lag, amt in LAGS:
            v = swv(tau - lag) / VMAX
            bends.append(-D(FOLLOW) * amt * flop * v * min(o, 1.0))
        segs, tip = chain((bx, by, 0.0), fan, ln, radii[0], radii[1], curls, bends, 2 + n)
        rows += segs
        last = np.array(segs[-1])
        tips.append(tip - (last[3:6] - last[0:3]) * 0.25)
        if name == "middle":
            mid_tip = tip
    cones = np.ascontiguousarray(np.array(rows, dtype=np.float64))
    tips = np.ascontiguousarray(np.array(tips, dtype=np.float64))

    Rh = rot(theta, phi)
    Ra = rot(alpha)
    xf = np.zeros(24)
    xf[0:9] = Ra.T.reshape(-1)
    xf[9:12] = E
    xf[12:21] = Rh.T.reshape(-1)
    xf[21:24] = W
    pb = np.array([0.0, -0.42, -0.01])
    pb_arm = Rh @ (pb - W) + W
    wr = np.array([*pb_arm, 0.0, -0.86, -0.02, 0.27, 0.255])

    def to_world(p_hand):
        pa = Rh @ (np.asarray(p_hand) - W) + W
        return Ra @ (pa - E) + E
    info = dict(o=o, s=s, tip=to_world(mid_tip), wrist=to_world(W))
    return (xf, cones, MOUNDS.copy(), PALM.copy(), KS.copy(), CL.copy(), wr, COL, SK, tips), info
