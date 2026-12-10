"""Pack rendered frames into one sprite sheet + meta for the WPF player."""
import sys, json, math, os
from PIL import Image

src, outdir = sys.argv[1], sys.argv[2]
os.makedirs(outdir, exist_ok=True)
meta = json.load(open(f'{src}/meta.json'))
n = meta['n_open'] + meta['n_loop'] + meta['n_close']
frames = [Image.open(f'{src}/f{i:03d}.png').convert('RGBA') for i in range(n)]
fw, fh = frames[0].size
cols = 8
rows = math.ceil(n / cols)
sheet = Image.new('RGBA', (fw * cols, fh * rows), (0, 0, 0, 0))
for i, f in enumerate(frames):
    sheet.paste(f, ((i % cols) * fw, (i // cols) * fh))
sheet.save(f'{outdir}/wave_sheet.png', optimize=True, compress_level=9)
meta.update(fw=fw, fh=fh, cols=cols)
json.dump(meta, open(f'{outdir}/wave_meta.json', 'w'))
print('sheet', sheet.size, round(os.path.getsize(f'{outdir}/wave_sheet.png') / 1e6, 2), 'MB', meta)
