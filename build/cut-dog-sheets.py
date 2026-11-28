"""Cuts the dog character sheets into sprites for the app.

Each sheet is one 16:9 picture on a white background: five standing views in the top row (front, three-quarter
front, side, three-quarter back, back) and, in the bottom row, sitting, walking, asleep and three head close-ups
(happy, curious, sad). This script removes the background and the drawn ground shadow, cuts the eleven figures
out, scales them to one size and writes them to src/PetFam.App/Assets/Dogs/<breed>/<view>.png plus an index of
where each sprite's feet are.

  python build/cut-dog-sheets.py <folder with the sheets> [--check <contact sheet.png>]

The sheets are matched to breeds by the Korean breed name in the file name.
"""
import os
import sys

import numpy as np
from PIL import Image
from scipy import ndimage

BREEDS = [('포메', 'pomeranian'), ('말티즈', 'maltese'), ('푸들', 'poodle'), ('비숑', 'bichon'), ('시바', 'shiba'),
          ('코기', 'corgi'), ('진돗', 'jindo'), ('골든', 'golden-retriever'), ('프렌치', 'french-bulldog'),
          ('닥스', 'dachshund'), ('허스키', 'siberian-husky'), ('치와와', 'chihuahua'), ('비글', 'beagle'),
          ('사모', 'samoyed'), ('보더', 'border-collie'), ('시추', 'shih-tzu'), ('퍼그', 'pug')]
VIEWS = ['front', 'front34', 'side', 'back34', 'back', 'sit', 'walk', 'sleep', 'happy', 'curious', 'sad']
FRONT_HEIGHT = 240          # every sheet is scaled so its front view is this tall
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, 'src', 'PetFam.App', 'Assets', 'Dogs')


def rows_of(boxes, h):
    top = sorted([q for q in boxes if (q[2] + q[4]) / 2 < h * 0.48], key=lambda q: q[1])
    bottom = sorted([q for q in boxes if (q[2] + q[4]) / 2 >= h * 0.48], key=lambda q: q[1])
    return top, bottom


def big_boxes(fl):
    """Figures: sparkles, question marks, colour swatches and labels are too small."""
    boxes = []
    for i, sl in enumerate(ndimage.find_objects(fl), start=1):
        if sl is None:
            continue
        y0, y1, x0, x1 = sl[0].start, sl[0].stop, sl[1].start, sl[1].stop
        if (fl[sl] == i).sum() >= 6000 and y1 - y0 >= 90:
            boxes.append((i, x0, y0, x1, y1))
    return boxes


def cut(path):
    """A white coat with a broken outline lets the paper in: seal wider gaps until every figure is solid."""
    best = None
    # By colour first. A coat as white as the paper itself (Samoyed) defeats that: then go by the outlines alone,
    # sealing wider and wider gaps in them.
    for seal, by_colour in ((5, True), (8, False), (12, False), (16, False)):
        try:
            sprites, solid = cut_once(path, seal, by_colour)
        except SystemExit:
            continue
        if best is None or solid > best[1]:
            best = (sprites, solid)
        if solid >= 0.9:
            break
    if best is None:
        raise SystemExit(f'{os.path.basename(path)}: could not find 5 + 6 figures')
    print(f'  solid {best[1]:.2f}')
    return best[0]


def cut_once(path, seal, by_colour):
    rgb = np.asarray(Image.open(path).convert('RGB')).astype(np.int16)
    h, w, _ = rgb.shape
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    low = rgb.min(axis=2)

    # The paper is pure white; the coats, even the white ones, are a shade of cream. The shadow drawn under the
    # feet is a soft pink beige whose exact colour differs from sheet to sheet: measure it just under the top row.
    white = (r >= 251) & (g >= 251) & (b >= 250)
    shade = np.zeros_like(white)
    floor = np.zeros_like(white)                       # the strips of the picture where the shadows lie
    for x1, y0, y1 in ((w, 0, h * 0.5), (int(w * 0.55), h * 0.5, h)):          # under each row (not the swatches)
        rows = np.flatnonzero((low[:, :x1] < 140).sum(axis=1) > 20)
        ground = int(rows[(rows >= y0) & (rows < y1)].max())
        zone = np.zeros_like(white)
        zone[ground - 12:ground + 22, :x1] = True
        floor[ground - 26:ground + 30] = True
        dim = zone & (low >= 185) & ~white & (r < 246)
        shadow = np.median(rgb[dim], axis=0) if dim.sum() > 300 else np.array([232.0, 212.0, 201.0])
        t = (254 - r) / max(1.0, 254 - shadow[0])
        shade |= (t <= 1.25) & (np.abs(g - (254 - t * (254 - shadow[1]))) <= 6) & (np.abs(b - (254 - t * (254 - shadow[2]))) <= 7)
        shade |= np.sqrt(((rgb - shadow) ** 2).sum(axis=2)) < 26      # the shadow's darker middle
    # The outside is the paper and shadow that the picture's edge reaches. An outline is never crossed, and through
    # a hairline gap in one the flood finds cream, not paper.
    wall = ndimage.binary_closing(np.pad(low < 140, 24), iterations=seal)[24:-24, 24:-24]
    free = (white | shade) & ~wall if by_colour else ~wall
    lab, _ = ndimage.label(free)
    edge = np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))
    outside = np.isin(lab, edge[edge > 0])
    # The blend of an outline's edge into the paper goes too.
    outside = ndimage.binary_dilation(outside, iterations=seal, mask=(white | shade) & (low >= 150))
    outside = ndimage.binary_dilation(outside, iterations=2, mask=low >= 150)
    # Gaps the outside cannot reach (inside a curled tail, between the legs): paper white closed in by outlines.
    # A patch of pure white in a white coat is not one: cream surrounds it, not an outline.
    wl, n = ndimage.label(white & ~outside)
    for i, sl in enumerate(ndimage.find_objects(wl), start=1):
        y0, y1, x0, x1 = max(0, sl[0].start - 7), sl[0].stop + 7, max(0, sl[1].start - 7), sl[1].stop + 7
        gap = wl[y0:y1, x0:x1] == i
        if gap.sum() <= 400:
            continue                                   # an eye's catchlight
        # Look just past the soft blend at the gap's edge: an outline is there, or the drawn shadow.
        ring = ndimage.binary_dilation(gap, iterations=6) & ~ndimage.binary_dilation(gap, iterations=2)
        edge_dark = low[y0:y1, x0:x1][ring] < 150
        if edge_dark.mean() >= 0.45:
            outside[y0:y1, x0:x1] |= gap
    # Shadow left closed in between two figures standing close together.
    if by_colour:
        outside |= ndimage.binary_propagation(ndimage.binary_dilation(outside, iterations=2) & shade, mask=shade & floor & (low >= 150))
    figure = ~outside

    # Two figures drawn touching each other come apart when the mask is thinned; every pixel of theirs then goes to
    # the nearest of the thinned figures.
    whole, _ = ndimage.label(figure)
    for thin in (0, 2, 4, 6, 9, 12, 16, 20, 26, 32):
        if thin:
            cl, _ = ndimage.label(ndimage.binary_erosion(figure, iterations=thin))
            near = ndimage.distance_transform_edt(cl == 0, return_distances=False, return_indices=True)
            kept = np.isin(whole, np.unique(whole[cl > 0]))        # loose sparkles belong to nobody
            fl = np.where(figure & kept, cl[near[0], near[1]], 0)
        else:
            fl = whole.copy()
        boxes = big_boxes(fl)
        top, bottom = rows_of(boxes, h)
        if len(top) == 5 and len(bottom) == 6:
            break
    else:
        # Still joined (two fluffy heads drawn overlapping): cut the widest figure of the short row at its waist.
        fl = whole.copy()
        n = int(fl.max())
        boxes = big_boxes(fl)
        for _ in range(10):
            top, bottom = rows_of(boxes, h)
            row = top if len(top) < 5 else bottom if len(bottom) < 6 else None
            if row is None:
                break
            i, x0, y0, x1, y1 = max(row, key=lambda q: q[3] - q[1])
            part = fl[y0:y1, x0:x1] == i
            n += 1
            # Thin this one figure until it falls into two bodies, then give every pixel to the nearer body.
            for thin in range(3, 70, 3):
                cl, k = ndimage.label(ndimage.binary_erosion(part, iterations=thin))
                sizes = ndimage.sum(cl > 0, cl, range(1, k + 1)) if k else []
                bodies = [j + 1 for j in np.argsort(sizes)[::-1][:2] if sizes[j] >= 1500] if k >= 2 else []
                if len(bodies) == 2:
                    seeds = np.where(np.isin(cl, bodies), cl, 0)
                    near = ndimage.distance_transform_edt(seeds == 0, return_distances=False, return_indices=True)
                    other = part & (seeds[near[0], near[1]] == bodies[1])
                    fl[y0:y1, x0:x1][other] = n
                    break
            else:
                lo, hi = int(part.shape[1] * 0.2), int(part.shape[1] * 0.8)
                cutx = lo + int(np.argmin(part[:, lo:hi].sum(axis=0)))
                fl[y0:y1, x0 + cutx:x1][part[:, cutx:]] = n
            boxes.remove((i, x0, y0, x1, y1))
            for j in (i, n):
                ys, xs = np.nonzero(fl[y0:y1, x0:x1] == j)
                boxes.append((j, x0 + int(xs.min()), y0 + int(ys.min()), x0 + int(xs.max()) + 1, y0 + int(ys.max()) + 1))
        top, bottom = rows_of(boxes, h)
        if len(top) != 5 or len(bottom) != 6:
            raise SystemExit(f'{os.path.basename(path)}: found {len(top)} + {len(bottom)} figures, expected 5 + 6')

    scale = FRONT_HEIGHT / (top[0][4] - top[0][2])
    sprites, solid = [], 1.0
    for i, x0, y0, x1, y1 in top + bottom:
        pad = 3
        x0, y0, x1, y1 = max(0, x0 - pad), max(0, y0 - pad), min(w, x1 + pad), min(h, y1 + pad)
        mask = fl[y0:y1, x0:x1] == i
        # Only the biggest piece: a cut may leave crumbs of the neighbour.
        ml, n = ndimage.label(mask)
        if n > 1:
            mask = ml == 1 + int(np.argmax(ndimage.sum(mask, ml, range(1, n + 1))))
        # A figure the paper still got into (a pure white coat behind a broken outline) is filled back in from its
        # outline; only a rim as deep as the sealing keeps what the flood found, so the edge stays crisp.
        if not by_colour:
            # Cut by outline alone, a paper-white coat is left with nicks where its outline has gaps: smooth them over.
            mask |= ndimage.binary_fill_holes(ndimage.binary_closing(np.pad(mask, 16), iterations=6))[16:-16, 16:-16]
        for close, limit in ((8, 0.8), (18, 0.55), (30, 0.55)):
            shell = ndimage.binary_fill_holes(ndimage.binary_closing(np.pad(mask, 64), iterations=close))[64:-64, 64:-64]
            if mask.sum() < limit * shell.sum():
                rim = ~ndimage.binary_erosion(shell, iterations=close + 1)
                mask = shell & ~(rim & outside[y0:y1, x0:x1]) | mask
                break
        solid = min(solid, mask.sum() / max(1, shell.sum()))
        alpha = ndimage.gaussian_filter(mask.astype(np.float32), 0.6)
        alpha = np.clip((alpha - 0.25) / 0.6, 0, 1)                # a soft edge that stays inside the outline
        rgba = np.dstack([rgb[y0:y1, x0:x1].astype(np.uint8), (alpha * 255).astype(np.uint8)])
        im = Image.fromarray(rgba, 'RGBA')
        im = im.resize((max(1, round(im.width * scale)), max(1, round(im.height * scale))), Image.LANCZOS)
        im = im.crop(im.getbbox()) if im.getbbox() else im
        # Where the feet are: the middle of what touches the ground (the bottom tenth of the figure).
        if im.getbbox() is None:
            im = Image.new('RGBA', (4, 4))
        a = np.asarray(im)[..., 3] > 128
        foot = a[-max(2, im.height // 10):]
        cols = np.flatnonzero(foot.any(axis=0))
        sprites.append((im, (cols[0] + cols[-1]) / 2 / im.width if len(cols) else 0.5))
    return sprites, solid


def main():
    src = sys.argv[1]
    check = sys.argv[sys.argv.index('--check') + 1] if '--check' in sys.argv else None
    files = [f for f in os.listdir(src) if f.lower().endswith('.png')]
    index, sheets = [], []
    for key, breed in BREEDS:
        match = [f for f in files if key in f]
        if not match:
            print('no sheet for', breed)
            continue
        sprites = cut(os.path.join(src, match[0]))
        folder = os.path.join(OUT, breed)
        os.makedirs(folder, exist_ok=True)
        for view, (im, foot) in zip(VIEWS, sprites):
            im.save(os.path.join(folder, view + '.png'), optimize=True)
            index.append(f'{breed} {view} {im.width} {im.height} {foot:.3f}')
        sheets.append(sprites)
        print(breed, 'ok')
    with open(os.path.join(OUT, 'index.txt'), 'w', encoding='ascii', newline='\n') as f:
        f.write('\n'.join(index) + '\n')
    if check:
        cell = 250
        sheet = Image.new('RGB', (cell * 11, cell * len(sheets)), (70, 130, 90))
        for row, sprites in enumerate(sheets):
            for col, (im, foot) in enumerate(sprites):
                k = min(1, (cell - 8) / im.width, (cell - 8) / im.height)
                t = im.resize((round(im.width * k), round(im.height * k)))
                sheet.paste(t, (col * cell + (cell - t.width) // 2, row * cell + cell - 4 - t.height), t)
        sheet.save(check)


if __name__ == '__main__':
    main()
