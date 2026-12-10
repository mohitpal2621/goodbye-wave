"""Render the full wave sequence: open (once) + loop (repeatable) + close (once), with motion arcs."""
import sys, time, math, json, os
import numpy as np
from PIL import Image, ImageDraw
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from render import render
from pose import build, P, T_CLOSE, FPS, sw

VIEW = (-1.92, 2.10, -1.75, 1.64)


def frame_taus():
    n_half = round(FPS * P / 2)          # 15
    n_full = round(FPS * P)              # 30
    open_ = [k / FPS for k in range(n_half)]
    loop = [P / 2 + k / FPS for k in range(n_full)]
    close = [T_CLOSE + k / FPS for k in range(n_half + 1)]
    return open_, loop, close


# extremes where arcs pop: end of the opening swing through the start of closing
EVENTS = []
k = 0
while P / 2 + k * P / 2 <= T_CLOSE + 1e-6:
    te = P / 2 + k * P / 2
    EVENTS.append((te, 1.0 if sw(te) > 0 else -1.0))
    k += 1


def arcs_overlay(tau, info, Wp, Hp, scale, ss=3):
    x0, x1, y0, y1 = VIEW
    big = Image.new('RGBA', (Wp * ss, Hp * ss), (0, 0, 0, 0))
    dr = ImageDraw.Draw(big)
    C = info['wrist']; T = info['tip']
    dx, dy = T[0] - C[0], T[1] - C[1]
    R0 = math.hypot(dx, dy)
    a_tip = math.atan2(dy, dx)
    drew = False
    for te, side in EVENTS:
        I = math.exp(-((tau - te - 0.035) / 0.085) ** 2)
        # each event's arcs are only drawn on its own side
        if I < 0.02:
            continue
        I *= min(info['o'], 1.0)
        grow = 0.06 * (1.0 - I)
        a_c = a_tip + side * 0.34
        for ri, (dR, span, wid) in enumerate(((0.10, 0.17, 0.050), (0.28, 0.12, 0.044))):
            R = (R0 + dR + grow) * scale * ss
            cx = (C[0] - x0) * scale * ss
            cy = (y1 - C[1]) * scale * ss
            a0, a1 = a_c - span, a_c + span
            w = max(1, int(wid * scale * ss))
            col = (255, 255, 255, int(235 * I))
            box = [cx - R, cy - R, cx + R, cy + R]
            dr.arc(box, start=-math.degrees(a1), end=-math.degrees(a0), fill=col, width=w)
            for a in (a0, a1):  # round caps
                ex = cx + (R - w / 2) * math.cos(a); ey = cy - (R - w / 2) * math.sin(a)
                dr.ellipse([ex - w / 2, ey - w / 2, ex + w / 2, ey + w / 2], fill=col)
            drew = True
    if not drew:
        return None
    return big.resize((Wp, Hp), Image.LANCZOS)


def render_tau(tau, scale, ss):
    x0, x1, y0, y1 = VIEW
    Wp = int(round((x1 - x0) * scale)); Hp = int(round((y1 - y0) * scale))
    args, info = build(tau)
    img = render(Wp, Hp, x0, y1, float(scale), ss, *args)
    im = Image.fromarray((np.clip(img, 0, 1) * 255 + 0.5).astype(np.uint8), 'RGBA')
    ov = arcs_overlay(tau, info, Wp, Hp, scale)
    if ov is not None:
        im = Image.alpha_composite(im, ov)
    return im


if __name__ == '__main__':
    scale = float(sys.argv[1]); ss = int(sys.argv[2]); outdir = sys.argv[3]
    os.makedirs(outdir, exist_ok=True)
    o_, l_, c_ = frame_taus()
    seq = [('open', t) for t in o_] + [('loop', t) for t in l_] + [('close', t) for t in c_]
    t0 = time.time()
    for i, (part, tau) in enumerate(seq):
        render_tau(tau, scale, ss).save(f'{outdir}/f{i:03d}.png')
        if i % 10 == 0:
            print(i, part, round(time.time() - t0, 1), flush=True)
    json.dump(dict(n_open=len(o_), n_loop=len(l_), n_close=len(c_), fps=FPS), open(f'{outdir}/meta.json', 'w'))
    print('done', len(seq), round(time.time() - t0, 1))
