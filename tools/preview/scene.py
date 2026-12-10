# Builds a believable fake desktop (wallpaper, taskbar, six app windows) for the preview.
import numpy as np, cv2
from PIL import Image, ImageDraw, ImageFont, ImageFilter

W, H = 2560, 1440
FONT = '/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf'
FONTB = '/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf'
FONTM = '/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf'

def font(size, kind='r'):
    return ImageFont.truetype({'r': FONT, 'b': FONTB, 'm': FONTM}[kind], size)

def wallpaper():
    rng = np.random.default_rng(3)
    y, x = np.mgrid[0:H, 0:W].astype(np.float32)
    top = np.array([30, 40, 78], np.float32); bot = np.array([12, 18, 40], np.float32)
    img = top[None, None, :] * (1 - y[..., None] / H) + bot[None, None, :] * (y[..., None] / H)
    def blob(cx, cy, rx, ry, col, a):
        d = ((x - cx) / rx) ** 2 + ((y - cy) / ry) ** 2
        m = np.exp(-d * 1.6)[..., None] * a
        return m * np.array(col, np.float32)[None, None, :]
    img += blob(700, 1250, 900, 420, (40, 190, 170), 0.55)
    img += blob(1900, 300, 900, 520, (130, 90, 255), 0.55)
    img += blob(1500, 900, 700, 300, (255, 130, 100), 0.35)
    img += blob(300, 200, 600, 400, (60, 120, 255), 0.30)
    # a soft ribbon of light across the middle
    ribbon = np.exp(-((y - (760 + 220 * np.sin(x / 520.0))) / 70.0) ** 2)[..., None]
    img += ribbon * np.array([90, 140, 255], np.float32) * 0.25
    img += rng.normal(0, 1.6, img.shape).astype(np.float32)
    return np.clip(img, 0, 255).astype(np.uint8)

def taskbar(img):
    pil = Image.fromarray(img); d = ImageDraw.Draw(pil, 'RGBA')
    d.rectangle([0, H - 48, W, H], fill=(28, 32, 44, 225))
    d.line([0, H - 48, W, H - 48], fill=(255, 255, 255, 30))
    cols = [(90, 140, 255), (255, 190, 70), (70, 200, 150), (240, 110, 120), (150, 120, 255), (90, 200, 240), (230, 230, 240)]
    n = len(cols); x0 = W // 2 - n * 26
    for i, c in enumerate(cols):
        cx = x0 + i * 52 + 26
        d.rounded_rectangle([cx - 16, H - 40, cx + 16, H - 8], 7, fill=c + (255,))
        d.rounded_rectangle([cx - 9, H - 31, cx + 9, H - 17], 3, fill=(255, 255, 255, 120))
        if i < 6: d.rounded_rectangle([cx - 5, H - 5, cx + 5, H - 3], 1, fill=(255, 255, 255, 160))
    d.text((W - 110, H - 40), '10:42', font=font(15), fill=(235, 238, 245, 255))
    d.text((W - 118, H - 22), '10-12-2026', font=font(12), fill=(200, 205, 215, 255))
    for i, (label, c) in enumerate([('Projects', (255, 200, 80)), ('Notes', (120, 200, 255)), ('Recycle Bin', (200, 210, 225))]):
        y0 = 30 + i * 120
        d.rounded_rectangle([42, y0, 98, y0 + 46], 6, fill=c + (255,))
        d.rectangle([42, y0 - 6, 70, y0 + 4], fill=c + (255,))
        tw = d.textlength(label, font=font(14))
        d.text((70 - tw / 2, y0 + 56), label, font=font(14), fill=(245, 245, 250, 255))
    return np.array(pil)

def chrome(w, h, title, dark, accent):
    bg = (32, 34, 40) if dark else (243, 244, 247)
    im = Image.new('RGB', (w, h), bg); d = ImageDraw.Draw(im, 'RGBA')
    bar = (40, 42, 50) if dark else (232, 234, 239)
    d.rectangle([0, 0, w, 38], fill=bar)
    d.rounded_rectangle([14, 11, 30, 27], 4, fill=accent)
    d.text((40, 10), title, font=font(14), fill=(225, 228, 235) if dark else (40, 44, 52))
    fg = (210, 212, 220) if dark else (60, 64, 72)
    cx = w - 23; d.line([cx - 6, 13, cx + 6, 25], fill=fg, width=2); d.line([cx - 6, 25, cx + 6, 13], fill=fg, width=2)
    cx = w - 69; d.rectangle([cx - 6, 13, cx + 6, 25], outline=fg, width=2)
    cx = w - 115; d.line([cx - 6, 19, cx + 6, 19], fill=fg, width=2)
    return im, d

def bars(d, x, y, widths, h, gap, col):
    for i, ww in enumerate(widths):
        d.rounded_rectangle([x, y + i * gap, x + ww, y + i * gap + h], h // 2, fill=col)

def win_browser(w, h):
    im, d = chrome(w, h, 'Travel ideas - Browser', False, (90, 140, 255))
    d.rounded_rectangle([120, 48, w - 120, 82], 17, fill=(255, 255, 255), outline=(220, 222, 228))
    d.text((146, 56), 'getaway.example/coastal-weekends', font=font(15), fill=(90, 96, 108))
    g = np.zeros((360, w - 120, 3), np.float32)
    t = np.linspace(0, 1, w - 120)[None, :, None]
    g[:] = (np.array([255, 150, 110]) * (1 - t) + np.array([120, 100, 255]) * t)
    im.paste(Image.fromarray(g.astype(np.uint8)), (60, 104))
    d.text((110, 180), 'Coastal weekends', font=font(56, 'b'), fill=(255, 255, 255))
    d.text((112, 262), 'Five slow mornings by the sea', font=font(26), fill=(255, 245, 240))
    for i in range(3):
        x = 60 + i * ((w - 120) // 3)
        d.rounded_rectangle([x + 8, 500, x + (w - 120) // 3 - 8, 760], 14, fill=(255, 255, 255), outline=(228, 230, 236))
        d.rounded_rectangle([x + 8, 500, x + (w - 120) // 3 - 8, 620], 14, fill=[(255, 214, 170), (180, 220, 255), (200, 240, 210)][i])
        bars(d, x + 30, 646, [260, 200, 230], 12, 26, (190, 194, 204))
    bars(d, 70, 800, [900, 760, 840, 600], 12, 30, (205, 208, 216))
    return im

def win_code(w, h):
    im, d = chrome(w, h, 'player.ts - mischief-game', True, (70, 160, 255))
    d.rectangle([0, 38, 54, h], fill=(26, 27, 32))
    for i in range(5): d.rounded_rectangle([16, 60 + i * 52, 38, 82 + i * 52], 5, fill=(80, 84, 96))
    d.rectangle([54, 38, 320, h], fill=(29, 30, 36))
    names = ['src', '  game', '    player.ts', '    level.ts', '    input.ts', '  ui', '    hud.ts', 'assets', 'package.json', 'README.md']
    for i, nm in enumerate(names):
        d.text((72, 56 + i * 28), nm, font=font(14), fill=(200, 205, 215) if i != 2 else (255, 255, 255))
    d.rectangle([320, 38, w, 74], fill=(36, 38, 45)); d.rectangle([320, 38, 500, 74], fill=(32, 34, 40))
    d.text((340, 47), 'player.ts', font=font(14), fill=(235, 238, 245))
    code = [('import', 'k'), (' { Vec2 } from "./math";', 't'), ('', ''), ('export class', 'k'), (' Player {', 't'),
            ('  speed', 'v'), (' = 420;', 't'), ('  jump', 'v'), ('(now: number) {', 't'), ('    if', 'k'), (' (this.grounded) {', 't'),
            ('      this.vy', 'v'), (' = -980;', 'n'), ('    }', 't'), ('  }', 't'), ('  update', 'v'), ('(dt: number) {', 't'),
            ('    this.x', 'v'), (' += this.vx * dt;', 't'), ('    this.vy', 'v'), (' += GRAVITY * dt;', 't'), ('  }', 't'), ('}', 't')]
    colors = {'k': (198, 120, 221), 't': (171, 178, 191), 'v': (97, 175, 239), 'n': (209, 154, 102), '': (171, 178, 191)}
    y = 92; ln = 1; i = 0
    while i < len(code):
        x = 400
        d.text((338, y), str(ln).rjust(3), font=font(15, 'm'), fill=(90, 96, 110))
        a, ka = code[i]
        if ka in ('k', 'v') and i + 1 < len(code):
            d.text((x, y), a, font=font(15, 'm'), fill=colors[ka]); x += d.textlength(a, font=font(15, 'm'))
            b, kb = code[i + 1]; d.text((x, y), b, font=font(15, 'm'), fill=colors[kb]); i += 2
        else:
            d.text((x, y), a, font=font(15, 'm'), fill=colors[ka]); i += 1
        y += 26; ln += 1
    d.rectangle([0, h - 26, w, h], fill=(0, 110, 200)); d.text((14, h - 22), 'main   TypeScript   Ln 12, Col 18', font=font(13), fill=(255, 255, 255))
    return im

def win_files(w, h):
    im, d = chrome(w, h, 'Downloads', False, (255, 200, 80))
    d.rectangle([0, 38, w, 92], fill=(248, 249, 251)); d.line([0, 92, w, 92], fill=(226, 228, 233))
    for i in range(6): d.rounded_rectangle([20 + i * 46, 52, 52 + i * 46, 80], 6, fill=(225, 228, 235))
    d.rectangle([0, 92, 220, h], fill=(240, 242, 246))
    for i, nm in enumerate(['Home', 'Desktop', 'Documents', 'Downloads', 'Pictures', 'Music']):
        if i == 3: d.rounded_rectangle([10, 106 + i * 40, 210, 140 + i * 40], 6, fill=(220, 230, 250))
        d.text((44, 113 + i * 40), nm, font=font(15), fill=(50, 54, 62))
        d.rounded_rectangle([18, 114 + i * 40, 34, 130 + i * 40], 3, fill=(255, 200, 80))
    files = ['resume.pdf', 'invoice-11.pdf', 'photos', 'game-assets', 'notes.txt', 'build.zip', 'design', 'clip.mp4']
    for i, nm in enumerate(files):
        cx = 300 + (i % 4) * 200; cy = 150 + (i // 4) * 210
        c = (255, 200, 80) if '.' not in nm else [(240, 110, 110), (90, 140, 255), (140, 200, 120)][i % 3]
        d.rounded_rectangle([cx - 50, cy, cx + 50, cy + 80], 10, fill=c)
        tw = d.textlength(nm, font=font(14)); d.text((cx - tw / 2, cy + 96), nm, font=font(14), fill=(50, 54, 62))
    return im

def win_chat(w, h):
    im, d = chrome(w, h, 'Team chat', True, (150, 120, 255))
    d.rectangle([0, 38, 320, h], fill=(36, 33, 48))
    for i in range(8):
        y = 60 + i * 76
        if i == 1: d.rounded_rectangle([10, y - 8, 310, y + 60], 10, fill=(56, 50, 78))
        d.ellipse([22, y, 70, y + 48], fill=[(255, 150, 120), (120, 200, 255), (160, 230, 140), (255, 200, 90)][i % 4])
        bars(d, 86, y + 6, [150 - i * 7, 190 - i * 5], 10, 22, (120, 116, 140))
    msgs = [(0, 420, 'Shipping the build tonight?'), (1, 300, 'Yes, after one last test'), (0, 520, 'Nice. The wave thing is so smooth'),
            (1, 380, 'Wait till you see the cards'), (0, 260, 'Show me!')]
    y = 80
    for side, ww, txt in msgs:
        if side == 0:
            d.rounded_rectangle([360, y, 360 + ww, y + 58], 18, fill=(54, 52, 66)); d.text((382, y + 18), txt, font=font(17), fill=(230, 230, 240))
        else:
            d.rounded_rectangle([w - 40 - ww, y, w - 40, y + 58], 18, fill=(124, 92, 255)); d.text((w - 18 - ww, y + 18), txt, font=font(17), fill=(255, 255, 255))
        y += 92
    d.rounded_rectangle([360, h - 80, w - 40, h - 28], 26, fill=(48, 46, 60)); d.text((392, h - 64), 'Message', font=font(16), fill=(140, 138, 156))
    return im

def win_sheet(w, h):
    im, d = chrome(w, h, 'Monthly budget', False, (70, 190, 140))
    d.rectangle([0, 38, w, 120], fill=(250, 251, 252)); d.line([0, 120, w, 120], fill=(222, 225, 230))
    for i in range(12): d.rounded_rectangle([20 + i * 62, 58, 66 + i * 62, 100], 6, fill=(232, 236, 240))
    cw, rh = 150, 34
    for r in range(24):
        y = 150 + r * rh
        d.line([0, y, w, y], fill=(230, 232, 236))
    for c in range(11):
        x = 50 + c * cw
        d.line([x, 120, x, h], fill=(230, 232, 236))
        d.text((x + 64, 126), chr(65 + c), font=font(13), fill=(110, 116, 128))
    rng = np.random.default_rng(5)
    labels = ['Rent', 'Food', 'Travel', 'Gym', 'Phone', 'Internet', 'Savings', 'Books', 'Movies', 'Gifts', 'Misc']
    for r, lb in enumerate(labels):
        y = 150 + (r + 1) * rh + 8
        d.text((60, y), lb, font=font(14), fill=(40, 44, 52))
        for c in range(1, 5):
            d.text((60 + c * cw, y), str(int(rng.integers(500, 9000))), font=font(14), fill=(40, 44, 52))
    d.rounded_rectangle([860, 190, w - 60, 640], 12, fill=(255, 255, 255), outline=(226, 228, 233))
    for i in range(8):
        bh = int(rng.integers(80, 360)); x = 920 + i * 78
        d.rounded_rectangle([x, 600 - bh, x + 46, 600], 6, fill=(70, 190, 140) if i % 2 == 0 else (90, 140, 255))
    return im

def win_notes(w, h):
    im, d = chrome(w, h, 'Notes', False, (255, 190, 70))
    d.rectangle([0, 38, w, h], fill=(255, 252, 244))
    d.text((50, 70), 'Weekend', font=font(40, 'b'), fill=(40, 36, 30))
    items = [('Pick up the gaming PC parts', True), ('Call Dad about Sunday', True), ('Practice system design', False), ('Finish the indie game level', False), ('Groceries: rice, paneer, fruit', False)]
    for i, (txt, done) in enumerate(items):
        y = 150 + i * 56
        d.rounded_rectangle([52, y, 78, y + 26], 7, outline=(200, 150, 60), width=3, fill=(255, 200, 90) if done else None)
        d.text((96, y - 1), txt, font=font(22), fill=(150, 140, 120) if done else (50, 46, 40))
        if done: d.line([96, y + 13, 96 + d.textlength(txt, font=font(22)), y + 13], fill=(150, 140, 120), width=2)
    bars(d, 52, 460, [700, 620, 680], 12, 30, (225, 215, 195))
    return im

RECTS = [(180, 110, 1500, 950), (920, 240, 1400, 900), (60, 540, 1100, 760), (1320, 80, 1180, 820), (400, 360, 1600, 980), (1500, 600, 900, 620)]
MAKERS = [win_browser, win_code, win_files, win_chat, win_sheet, win_notes]

def build():
    desk = taskbar(wallpaper())
    wins = [np.array(m(r[2], r[3])) for m, r in zip(MAKERS, RECTS)]
    frame = desk.astype(np.float32)
    for (x, y, w, h), im in zip(RECTS, wins):
        # the DWM shadow under each window, then the window with rounded corners
        sh = np.zeros((H, W), np.float32)
        cv2.rectangle(sh, (x, y + 10), (x + w, y + h + 10), 1.0, -1)
        sh = cv2.GaussianBlur(sh, (0, 0), 22) * 0.42
        frame *= (1 - sh[..., None])
        m = rounded_mask(w, h, 8)
        reg = frame[y:y + h, x:x + w]
        reg[:] = reg * (1 - m[..., None]) + im.astype(np.float32) * m[..., None]
    return desk, wins, np.clip(frame, 0, 255).astype(np.uint8)

def rounded_mask(w, h, r):
    ss = 4
    m = Image.new('L', (w * ss, h * ss), 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, w * ss - 1, h * ss - 1], max(0.5, r) * ss, fill=255)
    return np.array(m.resize((w, h), Image.LANCZOS), np.float32) / 255.0

if __name__ == '__main__':
    import os
    OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'out')
    os.makedirs(OUT, exist_ok=True)
    desk, wins, F = build()
    Image.fromarray(F).save(os.path.join(OUT, 'F.png'))
    Image.fromarray(desk).save(os.path.join(OUT, 'D.png'))
    for i, w in enumerate(wins): Image.fromarray(w).save(os.path.join(OUT, 'win%d.png') % i)
    print('ok')
