# Renders the preview video from the engine's per-frame numbers (poses.csv), the fake desktop and the real hand frames.
import os, sys, math, subprocess, numpy as np, cv2
from PIL import Image, ImageDraw
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import scene

W, H = scene.W, scene.H
OUT_W, OUT_H = 1920, 1080
poses_file, out_file = sys.argv[1], sys.argv[2]
stills = [float(s) for s in sys.argv[3].split(',')] if len(sys.argv) > 3 else []

desk, wins, F = scene.build()
D = desk.astype(np.float32)
Dblur = cv2.GaussianBlur(cv2.resize(D, (W // 4, H // 4), interpolation=cv2.INTER_AREA), (0, 0), 4.0)
Dblur = cv2.resize(Dblur, (W, H), interpolation=cv2.INTER_LINEAR)
Ff = F.astype(np.float32)
hand = [np.array(Image.open(os.path.join(HERE, '..', '..', 'linux', 'frames', 'f%03d.png' % i)).convert('RGBA'), np.float32) for i in range(61)]
FW, FH = 482, 407

# mip levels of each window (1, 1/2, 1/4) for clean downscaling
mips = []
for im in wins:
    lv = [im.astype(np.float32)]
    for k in range(2):
        a = lv[-1]
        lv.append(cv2.resize(a, (max(1, a.shape[1] // 2), max(1, a.shape[0] // 2)), interpolation=cv2.INTER_AREA))
    mips.append(lv)

SH_SIGMA = 30.0
shadows = []
for im in wins:
    h0, w0 = im.shape[:2]
    pad = int(3 * SH_SIGMA / 4) + 2
    m = np.zeros((h0 // 4 + 2 * pad, w0 // 4 + 2 * pad), np.float32)
    cv2.rectangle(m, (pad, pad), (pad + w0 // 4, pad + h0 // 4), 1.0, -1)
    shadows.append((cv2.GaussianBlur(m, (0, 0), SH_SIGMA / 4), pad))

mask_cache = {}
def rmask(i, lvl, r):
    h, w = mips[i][lvl].shape[:2]
    r = int(round(max(0.0, r)))
    key = (i, lvl, r)
    if key not in mask_cache:
        ss = 3
        m = Image.new('L', (w * ss, h * ss), 0)
        ImageDraw.Draw(m).rounded_rectangle([0, 0, w * ss - 1, h * ss - 1], max(0, r) * ss, fill=255)
        mask_cache[key] = np.array(m.resize((w, h), Image.BOX), np.float32) / 255.0
    return mask_cache[key]

def card_matrix(p, w0, h0):
    # screen = T(R(K(S(local - centre))))
    s, k, a = p['scale'], math.radians(p['skew']), math.radians(p['angle'])
    S = np.array([[s, 0, 0], [0, s, 0], [0, 0, 1.0]])
    K = np.array([[1, math.tan(k), 0], [0, 1, 0], [0, 0, 1.0]])
    R = np.array([[math.cos(a), -math.sin(a), 0], [math.sin(a), math.cos(a), 0], [0, 0, 1.0]])
    T = np.array([[1, 0, p['x']], [0, 1, p['y']], [0, 0, 1.0]])
    C = np.array([[1, 0, -w0 / 2.0], [0, 1, -h0 / 2.0], [0, 0, 1.0]])
    return T @ R @ K @ S @ C

def blit(frame, src, alpha, M, opacity=1.0, color=None):
    """Warp src (h,w,3) with alpha (h,w) by forward 3x3 matrix M into frame, only inside its bounding box."""
    h, w = alpha.shape
    corners = M @ np.array([[0, w, w, 0], [0, 0, h, h], [1, 1, 1, 1.0]])
    x0, y0 = max(0, int(math.floor(corners[0].min())) - 2), max(0, int(math.floor(corners[1].min())) - 2)
    x1, y1 = min(W, int(math.ceil(corners[0].max())) + 2), min(H, int(math.ceil(corners[1].max())) + 2)
    if x1 <= x0 or y1 <= y0: return
    Mr = (np.array([[1, 0, -x0], [0, 1, -y0], [0, 0, 1.0]]) @ M)[:2]
    a = cv2.warpAffine(alpha, Mr, (x1 - x0, y1 - y0), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT, borderValue=0)[..., None] * opacity
    reg = frame[y0:y1, x0:x1]
    if color is not None:
        reg[:] = reg * (1 - a) + np.array(color, np.float32) * a
    else:
        c = cv2.warpAffine(src, Mr, (x1 - x0, y1 - y0), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
        reg[:] = reg * (1 - a) + c * a

# ---- read the engine output
meta, frames = None, []
for line in open(poses_file):
    parts = line.strip().split(',')
    if parts[0] == '#meta':
        meta = parts
    elif parts[0] == 'F':
        frames.append({'f': int(parts[1]), 't': float(parts[2]), 'hand': int(parts[3]), 'down': float(parts[4]),
                       'dim': float(parts[5]), 'blur': float(parts[6]), 'fade': float(parts[7]), 'cards': []})
    elif parts[0] == 'T':
        frames[-1].setdefault('trails', []).append(([float(v) for v in parts[2:7]] + [parts[7] == '1'], [float(v) for v in parts[8:13]] + [parts[13] == '1']))
    elif parts[0] == 'C':
        frames[-1]['cards'].append({'speed': float(parts[11]),'x': float(parts[2]), 'y': float(parts[3]), 'scale': float(parts[4]), 'angle': float(parts[5]),
                                    'skew': float(parts[6]), 'lift': float(parts[7]), 'darken': float(parts[8]),
                                    'radius': float(parts[9]), 'vis': parts[10] == '1'})
gather_start = float(sys.argv[4]) if len(sys.argv) > 4 else 0.8

def draw(fr):
    t = fr['t']
    if t < gather_start:
        frame = Ff.copy()
    else:
        frame = (D * (1 - fr['blur']) + Dblur * fr['blur']) * (1 - fr['dim'])
        for i, p in enumerate(fr['cards']):
            if not p['vis']: continue
            h0, w0 = wins[i].shape[:2]
            M = card_matrix(p, w0, h0)
            # shadow, offset down the screen as the card lifts
            sh, pad = shadows[i]
            dy = (10 + 46 * p['lift']) * p['scale']
            Ms = np.array([[1, 0, 0], [0, 1, dy], [0, 0, 1.0]]) @ M @ np.array([[4, 0, -4 * pad], [0, 4, -4 * pad], [0, 0, 1.0]])
            blit(frame, None, sh, Ms, opacity=0.30 + 0.30 * p['lift'], color=(0, 0, 0))
            lvl = 0
            while lvl < 2 and p['scale'] <= 0.5 ** (lvl + 1) * 1.05: lvl += 1
            m = 0.5 ** lvl
            src = mips[i][lvl]
            if p['darken'] > 0: src = src * (1 - p['darken'])
            r_local = p['radius'] / max(p['scale'], 1e-3) * m
            Mm = np.array([[1 / m, 0, 0], [0, 1 / m, 0], [0, 0, 1.0]])
            # motion trail: two faint copies a few milliseconds behind, only while moving fast
            k = min(1.0, max(0.0, (p['speed'] - 1200.0) / 1800.0))
            if k > 0 and 'trails' in fr:
                for (q, op) in ((fr['trails'][i][1], 0.20), (fr['trails'][i][0], 0.42)):
                    if not q[5]: continue
                    qp = dict(p); qp.update({'x': q[0], 'y': q[1], 'scale': q[2], 'angle': q[3], 'skew': q[4]})
                    blit(frame, src, rmask(i, lvl, r_local), card_matrix(qp, w0, h0) @ Mm, opacity=op * k)
            blit(frame, src, rmask(i, lvl, r_local), M @ Mm)
    hf = hand[fr['hand']]
    hx, hy = (W - FW) // 2, int(round(H - FH + fr['down'] * FH))
    if hy < H:
        y0, y1 = max(0, hy), min(H, hy + FH)
        sub = hf[y0 - hy:y1 - hy]
        a = sub[..., 3:4] / 255.0
        frame[y0:y1, hx:hx + FW] = frame[y0:y1, hx:hx + FW] * (1 - a) + sub[..., :3] * a
    if fr['fade'] > 0: frame *= (1 - fr['fade'])
    return np.clip(frame, 0, 255).astype(np.uint8)

if out_file.endswith('.mp4'):
    ff = subprocess.Popen(['ffmpeg', '-y', '-loglevel', 'error', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', '%dx%d' % (OUT_W, OUT_H), '-r', '60', '-i', '-',
                           '-c:v', 'libx264', '-preset', 'veryfast', '-crf', '18', '-pix_fmt', 'yuv420p', '-movflags', '+faststart', out_file], stdin=subprocess.PIPE)
    for fr in frames:
        img = cv2.resize(draw(fr), (OUT_W, OUT_H), interpolation=cv2.INTER_AREA)
        ff.stdin.write(img.tobytes())
    ff.stdin.close(); ff.wait()
    print('video', out_file, len(frames), 'frames')
else:
    sel = [min(frames, key=lambda fr: abs(fr['t'] - s)) for s in stills]
    tiles = [cv2.resize(draw(fr), (960, 540), interpolation=cv2.INTER_AREA) for fr in sel]
    rows = [np.concatenate(tiles[i:i + 2], axis=1) for i in range(0, len(tiles), 2)]
    if len(tiles) % 2: rows[-1] = np.concatenate([tiles[-1], np.zeros_like(tiles[-1])], axis=1)
    sheet = np.concatenate(rows, axis=0)
    for k, fr in enumerate(sel):
        cv2.putText(sheet, '%.2fs' % fr['t'], ((k % 2) * 960 + 12, (k // 2) * 540 + 30), cv2.FONT_HERSHEY_SIMPLEX, 0.8, (255, 255, 255), 2)
    Image.fromarray(sheet).save(out_file)
    print('stills', out_file)
