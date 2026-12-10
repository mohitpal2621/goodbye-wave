import math
import numpy as np
from numba import njit, prange


@njit(inline='always', fastmath=True)
def sd_round_cone(px, py, pz, ax, ay, az, bx, by, bz, r1, r2):
    bax = bx - ax; bay = by - ay; baz = bz - az
    l2 = bax * bax + bay * bay + baz * baz
    rr = r1 - r2
    a2 = l2 - rr * rr
    il2 = 1.0 / l2
    pax = px - ax; pay = py - ay; paz = pz - az
    y = pax * bax + pay * bay + paz * baz
    z = y - l2
    vx = pax * l2 - bax * y; vy = pay * l2 - bay * y; vz = paz * l2 - baz * y
    x2 = vx * vx + vy * vy + vz * vz
    y2 = y * y * l2
    z2 = z * z * l2
    srr = 1.0 if rr > 0 else (-1.0 if rr < 0 else 0.0)
    k = srr * rr * rr * x2
    sz = 1.0 if z > 0 else (-1.0 if z < 0 else 0.0)
    sy = 1.0 if y > 0 else (-1.0 if y < 0 else 0.0)
    if sz * a2 * z2 > k:
        return math.sqrt(x2 + z2) * il2 - r2
    if sy * a2 * y2 < k:
        return math.sqrt(x2 + y2) * il2 - r1
    return (math.sqrt(max(x2 * a2 * il2, 0.0)) + y * rr) * il2 - r1


@njit(inline='always', fastmath=True)
def sd_round_box(px, py, pz, bx, by, bz, r):
    qx = abs(px) - bx; qy = abs(py) - by; qz = abs(pz) - bz
    mx = max(qx, 0.0); my = max(qy, 0.0); mz = max(qz, 0.0)
    return math.sqrt(mx * mx + my * my + mz * mz) + min(max(qx, max(qy, qz)), 0.0) - r


@njit(inline='always', fastmath=True)
def smin(a, b, k):
    h = max(k - abs(a - b), 0.0) / k
    return min(a, b) - h * h * k * 0.25


@njit(inline='always', fastmath=True)
def cone_d(px, py, pz, c, i):
    return sd_round_cone(px, py, pz, c[i, 0], c[i, 1], c[i, 2], c[i, 3], c[i, 4], c[i, 5], c[i, 6], c[i, 7])


@njit(inline='always', fastmath=True)
def capped_cyl(rho, py, R, yc, h, rr):
    dx = rho - (R - rr)
    dy = abs(py - yc) - (h - rr)
    mx = max(dx, 0.0); my = max(dy, 0.0)
    return min(max(dx, dy), 0.0) + math.sqrt(mx * mx + my * my) - rr


@njit(inline='always', fastmath=True)
def to_arm(wx, wy, wz, xf):
    ex = wx - xf[9]; ey = wy - xf[10]; ez = wz - xf[11]
    return (xf[0] * ex + xf[1] * ey + xf[2] * ez + xf[9],
            xf[3] * ex + xf[4] * ey + xf[5] * ez + xf[10],
            xf[6] * ex + xf[7] * ey + xf[8] * ez + xf[11])


@njit(inline='always', fastmath=True)
def to_hand(px, py, pz, xf):
    hx = px - xf[21]; hy = py - xf[22]; hz = pz - xf[23]
    return (xf[12] * hx + xf[13] * hy + xf[14] * hz + xf[21],
            xf[15] * hx + xf[16] * hy + xf[17] * hz + xf[22],
            xf[18] * hx + xf[19] * hy + xf[20] * hz + xf[23])


@njit(fastmath=True)
def scene(wx, wy, wz, xf, cones, mounds, palm, ks, cl, wr):
    px, py, pz = to_arm(wx, wy, wz, xf)
    rho = math.sqrt(px * px + pz * pz)
    ang = math.atan2(pz, px)
    Rc = cl[0] + cl[1] * math.cos(cl[2] * ang)
    yc = 0.5 * (cl[3] + cl[4]); hc = 0.5 * (cl[3] - cl[4])
    d_cuff = capped_cyl(rho, py, Rc, yc, hc, cl[5]) * 0.85
    u = (cl[6] - py) / (cl[6] - cl[7])
    u = min(max(u, 0.0), 1.0)
    Rs = cl[8] + (cl[9] - cl[8]) * u + cl[10] * (math.sin(3.0 * ang + 4.0 * py) * 0.6 + math.sin(5.0 * ang - 3.0 * py) * 0.4)
    ys = 0.5 * (cl[6] + cl[7]); hs = 0.5 * (cl[6] - cl[7])
    d_sleeve = capped_cyl(rho, py, Rs, ys, hs, 0.10) * 0.85
    d_wr = sd_round_cone(px, py, pz, wr[0], wr[1], wr[2], wr[3], wr[4], wr[5], wr[6], wr[7])

    qx, qy, qz = to_hand(px, py, pz, xf)
    ax = qx - palm[0]; ay = qy - palm[1]; az = qz - palm[2]
    taper = 1.0 + palm[7] * ay
    ax = ax / taper
    az = (az + palm[8] * ax * ax) * 1.5
    base = sd_round_box(ax, ay, az, palm[3], palm[4], palm[5], palm[6]) / 1.5 * 0.9
    for m in range(mounds.shape[0]):
        mx = qx - mounds[m, 0]; my = qy - mounds[m, 1]; mz = qz - mounds[m, 2]
        base = smin(base, math.sqrt(mx * mx + my * my + mz * mz) - mounds[m, 3], ks[4])
    base = smin(base, d_wr, ks[0])

    n = cones.shape[0]
    thumb = 1e9
    for i in range(n):
        if cones[i, 8] == 1.0:
            thumb = min(thumb, cone_d(qx, qy, qz, cones, i))
    if thumb < 1e8:
        base = smin(base, thumb, ks[1])

    skin = base
    cur = 1e9
    curg = -1.0
    for i in range(n):
        g = cones[i, 8]
        if g < 2.0:
            continue
        d = cone_d(qx, qy, qz, cones, i)
        if g != curg:
            if curg >= 2.0:
                skin = min(skin, smin(base, cur, ks[2]))
            cur = d
            curg = g
        else:
            cur = min(cur, d)          # smooth radii at joints: no knuckle bumps
    if curg >= 2.0:
        skin = min(skin, smin(base, cur, ks[2]))

    cloth = smin(d_cuff, d_sleeve, 0.05)
    if cloth < skin:
        if d_cuff < d_sleeve:
            return cloth, 1.0
        return cloth, 2.0
    return skin, 0.0


@njit(inline='always', fastmath=True)
def sdist(x, y, z, xf, cones, mounds, palm, ks, cl, wr):
    d, m = scene(x, y, z, xf, cones, mounds, palm, ks, cl, wr)
    return d


@njit(fastmath=True)
def normal_at(x, y, z, xf, cones, mounds, palm, ks, cl, wr):
    e = 0.0012
    a = sdist(x + e, y - e, z - e, xf, cones, mounds, palm, ks, cl, wr)
    b = sdist(x - e, y - e, z + e, xf, cones, mounds, palm, ks, cl, wr)
    c = sdist(x - e, y + e, z - e, xf, cones, mounds, palm, ks, cl, wr)
    d = sdist(x + e, y + e, z + e, xf, cones, mounds, palm, ks, cl, wr)
    nx = a - b - c + d; ny = -a - b + c + d; nz = -a + b - c + d
    l = math.sqrt(nx * nx + ny * ny + nz * nz) + 1e-12
    return nx / l, ny / l, nz / l


@njit(inline='always', fastmath=True)
def ramp(L, col, o):
    if L < 0.55:
        u = L / 0.55
        u = u * u * (3.0 - 2.0 * u)
        return (col[o] + (col[o + 3] - col[o]) * u,
                col[o + 1] + (col[o + 4] - col[o + 1]) * u,
                col[o + 2] + (col[o + 5] - col[o + 2]) * u)
    u = (L - 0.55) / 0.45
    u = u * u * (3.0 - 2.0 * u)
    return (col[o + 3] + (col[o + 6] - col[o + 3]) * u,
            col[o + 4] + (col[o + 7] - col[o + 4]) * u,
            col[o + 5] + (col[o + 8] - col[o + 5]) * u)


@njit(inline='always', fastmath=True)
def wrapd(ndl, w):
    return max((ndl + w) / (1.0 + w), 0.0)


@njit(inline='always', fastmath=True)
def tone(c):
    # gentle filmic shoulder so highlights stay creamy instead of clipping to white
    return 1.0 - math.exp(-1.35 * max(c, 0.0))


# col: [0:9] unused skin ramp | [9:18] sleeve ramp | [18:27] cuff ramp
# skin: albedo(3) rosy(3) sss(3) strength params in sk
@njit(fastmath=True)
def shade(x, y, z, mat, xf, cones, mounds, palm, ks, cl, wr, col, sk, tips):
    nx, ny, nz = normal_at(x, y, z, xf, cones, mounds, palm, ks, cl, wr)
    occ = 0.0
    sca = 1.0
    for i in range(6):
        h = 0.02 + 0.07 * i
        d = sdist(x + nx * h, y + ny * h, z + nz * h, xf, cones, mounds, palm, ks, cl, wr)
        occ += (h - d) * sca
        sca *= 0.75
    ao = min(max(1.0 - 1.5 * occ, 0.0), 1.0)

    lx, ly, lz = -0.46, 0.60, 0.65
    ll = math.sqrt(lx * lx + ly * ly + lz * lz)
    lx /= ll; ly /= ll; lz /= ll
    ndl = nx * lx + ny * ly + nz * lz
    sh = 1.0
    if ndl > -0.4:
        t = 0.04
        for i in range(36):
            d = sdist(x + lx * t, y + ly * t, z + lz * t, xf, cones, mounds, palm, ks, cl, wr)
            sh = min(sh, 4.0 * d / t)
            if sh < 0.001 or t > 2.5:
                break
            t += max(d, 0.03)
        sh = min(max(sh, 0.0), 1.0)
        sh = sh * sh * (3.0 - 2.0 * sh)

    fres = 1.0 - max(nz, 0.0)

    if mat == 0.0:
        # ---- skin: per-channel wrap (red light bleeds deeper), warm shadows, translucency
        dr = wrapd(ndl, 0.62); dg = wrapd(ndl, 0.48); db = wrapd(ndl, 0.38)
        shr = sh ** 0.62; shg = sh ** 0.82; shb = sh
        aor = ao ** 0.65; aog = ao ** 0.88; aob = ao

        # thickness: how quickly we exit the body when stepping inward -> thin parts glow
        thin = 0.0
        wsum = 0.0
        for i in range(1, 6):
            h = 0.045 * i
            d = sdist(x - nx * h, y - ny * h, z - nz * h, xf, cones, mounds, palm, ks, cl, wr)
            thin += (h + d) / h
            wsum += 1.0
        thin = min(max(thin / wsum, 0.0), 1.0)
        trans = thin * (0.55 + 0.45 * (1.0 - max(ndl, 0.0)))

        # rosy blush on fingertip pads and in creases
        qa, qb, qc = to_arm(x, y, z, xf)
        hx, hy, hz = to_hand(qa, qb, qc, xf)
        blush = 0.0
        for k in range(tips.shape[0]):
            ex = hx - tips[k, 0]; ey = hy - tips[k, 1]; ez = hz - tips[k, 2]
            dd = math.sqrt(ex * ex + ey * ey + ez * ez)
            blush = max(blush, 1.0 - min(dd / sk[0], 1.0))
        blush = blush * blush * (3.0 - 2.0 * blush)
        crease = 1.0 - ao
        mixr = min(blush * sk[1] + crease * sk[2], 1.0)
        ar = sk[3] + (sk[6] - sk[3]) * mixr
        ag = sk[4] + (sk[7] - sk[4]) * mixr
        ab = sk[5] + (sk[8] - sk[5]) * mixr

        # fill from the right (cool sky), warm bounce from below
        fx, fy, fz = 0.80, -0.05, 0.60
        fl = math.sqrt(fx * fx + fy * fy + fz * fz)
        fill = max((nx * fx + ny * fy + nz * fz) / fl, 0.0)
        up = 0.5 + 0.5 * ny

        kr = 1.00 * dr * shr; kg = 0.95 * dg * shg; kb = 0.88 * db * shb
        amr = (0.30 + 0.10 * up) * aor; amg = (0.24 + 0.10 * up) * aog; amb = (0.24 + 0.12 * up) * aob
        r = ar * (kr * sk[9] + amr + 0.10 * fill)
        g = ag * (kg * sk[9] + amg + 0.11 * fill)
        b = ab * (kb * sk[9] + amb + 0.09 * fill)
        # translucency glow
        r += trans * sk[10] * sk[12]
        g += trans * sk[10] * sk[13]
        b += trans * sk[10] * sk[14]
        # soft skin sheen + gentle warm rim
        hx2 = lx; hy2 = ly; hz2 = lz + 1.0
        hl = math.sqrt(hx2 * hx2 + hy2 * hy2 + hz2 * hz2)
        ndh = max((nx * hx2 + ny * hy2 + nz * hz2) / hl, 0.0)
        sheen = ((ndh ** 16) * 0.06 + (ndh ** 70) * 0.05) * sh
        rim = fres * fres * fres
        r += sheen + rim * 0.10; g += sheen * 0.90 + rim * 0.08; b += sheen * 0.78 + rim * 0.05
        r = tone(r * sk[11]); g = tone(g * sk[11]); b = tone(b * sk[11])
        return r, g, b

    # ---- fabric
    rim = fres * fres
    wrap = 0.5
    dif = wrapd(ndl, wrap)
    fx, fy, fz = 0.78, -0.10, 0.62
    fl = math.sqrt(fx * fx + fy * fy + fz * fz)
    fill = max((nx * fx + ny * fy + nz * fz) / fl, 0.0)
    key = dif * (0.35 + 0.65 * sh)
    L = 0.10 + 0.92 * key + 0.10 * fill
    L = min(L * (0.55 + 0.45 * ao), 1.0)
    o = 9 if mat == 2.0 else 18
    r, g, b = ramp(L, col, o)
    r += rim * 0.10; g += rim * 0.11; b += rim * 0.16
    return min(max(r, 0.0), 1.0), min(max(g, 0.0), 1.0), min(max(b, 0.0), 1.0)


@njit(parallel=True, fastmath=True)
def render(W, H, x0, y1, scale, ss, xf, cones, mounds, palm, ks, cl, wr, col, sk, tips):
    out = np.zeros((H, W, 4), dtype=np.float32)
    inv = 1.0 / (scale * ss)
    for i in prange(H):
        for j in range(W):
            ar = 0.0; ag = 0.0; ab = 0.0; hits = 0.0
            for si in range(ss):
                for sj in range(ss):
                    x = x0 + (j * ss + sj + 0.5) * inv
                    y = y1 - (i * ss + si + 0.5) * inv
                    z = 2.6
                    t = 0.0
                    hit = False
                    mat = 0.0
                    for k in range(200):
                        d, mat = scene(x, y, z - t, xf, cones, mounds, palm, ks, cl, wr)
                        if d < 0.0008:
                            hit = True
                            break
                        t += d * 0.8
                        if t > 5.2:
                            break
                    if hit:
                        r, g, b = shade(x, y, z - t, mat, xf, cones, mounds, palm, ks, cl, wr, col, sk, tips)
                        ar += r; ag += g; ab += b; hits += 1.0
            if hits > 0.0:
                out[i, j, 0] = ar / hits
                out[i, j, 1] = ag / hits
                out[i, j, 2] = ab / hits
                out[i, j, 3] = hits / (ss * ss)
    return out
