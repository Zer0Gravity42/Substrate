"""Glyph classifier for ping-tag digits: data (real + font-synthetic), model, training, evaluation.
Run: python glyphnet.py cv      (leave-tags-out cross-validation on the real labelled tags)
     python glyphnet.py train   (train on everything, export weights)"""
import cv2, numpy as np, os, sys, json, random, math, time
import torch, torch.nn as nn, torch.nn.functional as F
from PIL import Image, ImageDraw, ImageFont
from seg import LABELS, RAW, locate

# Blender Pro is a commercial font and is not in the repository: put your own copy in tools\webfonts (git-ignored).
_FONT_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'tools', 'webfonts')
FONTS = [os.path.join(_FONT_DIR, 'BlenderPro-Medium.ttf'), os.path.join(_FONT_DIR, 'BlenderPro-Bold.ttf')]
WIN = 24                      # window side in the network input
CLASSES = list('0123456789') + [',', '?']   # 10 = comma, 11 = other
dev = 'cuda' if torch.cuda.is_available() else 'cpu'

# ---------- segmentation of a band (BGR) into glyph components, shared by real and synthetic ----------
def components(band):
    hb = cv2.cvtColor(band, cv2.COLOR_BGR2HSV)
    v = hb[..., 2].astype(np.float32); sat = hb[..., 1].astype(np.float32)
    thr = max(150, np.percentile(v, 60) + 40)
    g = ((v >= thr) & (sat <= 120)).astype(np.uint8)
    n, lab, st, cen = cv2.connectedComponentsWithStats(g, 8)
    comps = []
    for i in range(1, n):
        x, y, w, h, a = st[i]
        if 10 <= h <= 30 and w <= 24 and a >= 6: comps.append((x, y, w, h, a))
        elif h < 10 and a >= 4 and y > band.shape[0] * 0.45: comps.append((x, y, w, h, a))
    comps.sort()
    return comps, v

_AM = {}
def area_matrix(src, dst):
    k = (src, dst)
    if k not in _AM:
        sc = src / dst
        M = np.zeros((dst, src), np.float32)
        for i in range(dst):
            a, b = i * sc, (i + 1) * sc
            for j in range(src):
                M[i, j] = max(0.0, min(b, j + 1) - max(a, j)) / sc
        _AM[k] = M
    return _AM[k]

def area_resize(win, dst):
    return area_matrix(win.shape[0], dst) @ win @ area_matrix(win.shape[1], dst).T

def windows(band_v, comps):
    """One (WIN x WIN window, 3 shape scalars) per component."""
    if not comps: return []
    hs = [c[3] for c in comps]; mh = max(hs)
    dh = float(np.median([h for h in hs if h >= 0.7 * mh]))
    lo, hi = np.percentile(band_v, 5), np.percentile(band_v, 99.5)
    if hi - lo < 1: hi = lo + 1
    out = []
    side = max(8, int(round(1.5 * dh)))
    for (x, y, w, h, a) in comps:
        cx, cy = x + w / 2.0, y + h / 2.0
        x0, y0 = int(round(cx - side / 2)), int(round(cy - side / 2))
        win = np.full((side, side), lo, np.float32)
        sx0, sy0 = max(0, x0), max(0, y0)
        sx1, sy1 = min(band_v.shape[1], x0 + side), min(band_v.shape[0], y0 + side)
        if sx1 > sx0 and sy1 > sy0:
            win[sy0 - y0:sy1 - y0, sx0 - x0:sx1 - x0] = band_v[sy0:sy1, sx0:sx1]
        win = area_resize(win, WIN)
        win = np.clip((win - lo) / (hi - lo), 0, 1)
        shape = np.array([w / dh, h / dh, (cy - band_v.shape[0] / 2.0) / dh], np.float32)
        out.append((win.astype(np.float32), shape))
    return out

# ---------- real data ----------
def real_tags():
    tags = {}
    for name, lab in LABELS.items():
        img = cv2.imread(os.path.join(RAW, name + '.png'))
        r = locate(img)
        px, py, pw, ph = [int(t) for t in r['pin']]
        gx0, gy0 = [int(t) for t in r['band']]
        s = img.shape[0] / 2160.0
        gx1 = min(img.shape[1], px + pw + int(260 * s)); gy1 = min(img.shape[0], py + ph + int(6 * s))
        band = img[gy0:gy1, gx0:gx1]
        comps, v = components(band)
        if len(comps) != len(lab): continue
        ws = windows(v, comps)
        tags[name] = [(w, sh, CLASSES.index(ch)) for (w, sh), ch in zip(ws, lab)]
    return tags

def plate_stats(tags_bgr):
    pass

# ---------- synthetic data ----------
_pal = None
def palettes():
    global _pal
    if _pal is None:
        P = []
        for name in LABELS:
            img = cv2.imread(os.path.join(RAW, name + '.png'))
            r = locate(img)
            px, py, pw, ph = [int(t) for t in r['pin']]
            gx0, gy0 = [int(t) for t in r['band']]
            band = img[gy0:gy0 + ph + 12, gx0:gx0 + 200]
            hb = cv2.cvtColor(band, cv2.COLOR_BGR2HSV)
            v = hb[..., 2]
            thr = max(150, np.percentile(v, 60) + 40)
            m = (v >= thr) & (hb[..., 1] <= 120)
            if m.sum() < 20: continue
            digit = band[m].mean(axis=0)
            plate = np.median(band[~m].reshape(-1, 3), axis=0)
            P.append((plate.astype(np.float32), digit.astype(np.float32)))
        _pal = P
    return _pal

_fcache = {}
def font(path, size):
    k = (path, size)
    if k not in _fcache: _fcache[k] = ImageFont.truetype(path, size)
    return _fcache[k]

def render_band(text, rng):
    """A synthetic tag band (BGR) holding `text`, like the real plate: dark translucent plate, near-white digits."""
    plate, digit = random.choice(palettes())
    plate = np.clip(plate * rng.uniform(0.7, 1.4) + rng.normal(0, 6, 3), 8, 200)
    digit = np.clip(digit * rng.uniform(0.9, 1.1) + rng.normal(0, 8, 3), 150, 255)
    dh = rng.uniform(14, 24)                      # digit height in px
    ss = 4                                       # supersample
    path = random.choice(FONTS)
    size = int(dh * ss / 0.70)
    f = font(path, size)
    bb = f.getbbox('0'); gh = bb[3] - bb[1]
    size = int(size * dh * ss / gh); f = font(path, size)
    adv = f.getlength('0') * rng.uniform(0.95, 1.12)
    cw = int(len(text) * adv + 40 * ss); ch = int(dh * ss * 2.2)
    can = Image.new('L', (cw, ch), 0); d = ImageDraw.Draw(can)
    x = 20 * ss + rng.uniform(0, 4 * ss)
    y0 = ch / 2 - dh * ss / 2 + rng.uniform(-1.5, 1.5) * ss
    for chx in text:
        b = f.getbbox(chx)
        top = f.getbbox('0')[1]
        d.text((x, y0 - top), chx, font=f, fill=255)
        x += f.getlength(chx) * (0.95 if chx == ',' else rng.uniform(1.0, 1.1))
    a = np.asarray(can, np.float32) / 255.0
    W, H = cw // ss, ch // ss
    a = cv2.resize(a, (W, H), interpolation=cv2.INTER_AREA)
    sig = rng.uniform(0.0, 0.8)
    if sig > 0.15: a = cv2.GaussianBlur(a, (0, 0), sig)
    bg = np.empty((H, W, 3), np.float32); bg[:] = plate
    bg += rng.normal(0, rng.uniform(1, 6), (H, W, 1)).astype(np.float32)
    # brighter scene behind the plate in some tags
    if rng.random() < 0.3: bg += rng.uniform(0, 50)
    img = bg * (1 - a[..., None]) + digit * a[..., None]
    # a faint neighbour fragment / glow
    if rng.random() < 0.25:
        gx = int(rng.integers(0, W)); img[:, max(0, gx - 1):gx + 1] += rng.uniform(-20, 25)
    return np.clip(img, 0, 255).astype(np.uint8)

LETTERS = 'ABCDEFGHIKLMNOPRSTUVWXYZ'
def synth_samples(n_tags, seed=0):
    rng = np.random.default_rng(seed); random.seed(seed)
    X, S, Y = [], [], []
    for t in range(n_tags):
        kind = rng.random()
        if kind < 0.8:                                   # a number tag
            nd = int(rng.choice([4, 5, 5, 6, 6, 7]))     # digits incl. both groups
            digs = [str(int(rng.integers(0, 10))) for _ in range(nd)]
            # thousands comma after (nd-3) digits, like 3,885 / 17,080 / 233,065
            text = ''.join(digs[:nd - 3]) + ',' + ''.join(digs[nd - 3:])
        else:                                            # junk text: letters/units the finder must learn to reject
            text = ''.join(random.choice(LETTERS + '0123456789.') for _ in range(int(rng.integers(3, 8))))
        band = render_band(text, rng)
        comps, v = components(band)
        # alignment is only certain when the count matches (touching/missed glyphs are dropped like at inference)
        ws = windows(v, comps)
        if kind < 0.8:
            if len(ws) != len(text): continue
            for (w, sh), chx in zip(ws, text):
                X.append(w); S.append(sh); Y.append(CLASSES.index(chx))
        else:
            for (w, sh) in ws:
                X.append(w); S.append(sh); Y.append(11)
    return np.stack(X), np.stack(S), np.array(Y, np.int64)

# ---------- model ----------
class Net(nn.Module):
    def __init__(self):
        super().__init__()
        self.c1 = nn.Conv2d(1, 16, 3, padding=1); self.b1 = nn.BatchNorm2d(16)
        self.c2 = nn.Conv2d(16, 32, 3, padding=1); self.b2 = nn.BatchNorm2d(32)
        self.c3 = nn.Conv2d(32, 48, 3, padding=1); self.b3 = nn.BatchNorm2d(48)
        self.fc1 = nn.Linear(48 * 3 * 3 + 3, 96); self.fc2 = nn.Linear(96, 12)
        self.drop = nn.Dropout(0.2)
    def forward(self, x, s):
        x = F.max_pool2d(F.relu(self.b1(self.c1(x))), 2)      # 12
        x = F.max_pool2d(F.relu(self.b2(self.c2(x))), 2)      # 6
        x = F.max_pool2d(F.relu(self.b3(self.c3(x))), 2)      # 3
        x = torch.cat([x.flatten(1), s], 1)
        return self.fc2(self.drop(F.relu(self.fc1(x))))

def augment(x, s):
    """x: (B,1,WIN,WIN) on device. Random shift/scale/contrast/blur/noise."""
    B = x.shape[0]
    sc = 1 + (torch.rand(B, device=dev) - 0.5) * 0.24
    tx = (torch.rand(B, device=dev) - 0.5) * 0.16; ty = (torch.rand(B, device=dev) - 0.5) * 0.16
    th = torch.zeros(B, 2, 3, device=dev); th[:, 0, 0] = sc; th[:, 1, 1] = sc; th[:, 0, 2] = tx; th[:, 1, 2] = ty
    grid = F.affine_grid(th, x.shape, align_corners=False)
    x = F.grid_sample(x, grid, padding_mode='border', align_corners=False)
    c = 1 + (torch.rand(B, 1, 1, 1, device=dev) - 0.5) * 0.5
    b = (torch.rand(B, 1, 1, 1, device=dev) - 0.5) * 0.2
    x = (x - 0.5) * c + 0.5 + b + torch.randn_like(x) * 0.03
    return x.clamp(0, 1)

def train(Xs, Ss, Ys, Xr, Sr, Yr, epochs=25, real_weight=12, seed=0, log=None):
    torch.manual_seed(seed)
    net = Net().to(dev)
    opt = torch.optim.AdamW(net.parameters(), 2e-3, weight_decay=1e-4)
    sched = torch.optim.lr_scheduler.OneCycleLR(opt, 4e-3, total_steps=epochs * 400)
    X = torch.tensor(np.concatenate([Xs] + [Xr] * real_weight))[:, None].to(dev)
    S = torch.tensor(np.concatenate([Ss] + [Sr] * real_weight)).to(dev)
    Y = torch.tensor(np.concatenate([Ys] + [Yr] * real_weight)).to(dev)
    n = len(Y); step = 0
    for ep in range(epochs):
        net.train(); perm = torch.randperm(n, device=dev)
        for i in range(400):
            idx = perm[(i * 256) % n:(i * 256) % n + 256]
            if len(idx) < 8: idx = torch.randint(0, n, (256,), device=dev)
            xb = augment(X[idx], S[idx]); loss = F.cross_entropy(net(xb, S[idx]), Y[idx], label_smoothing=0.02)
            opt.zero_grad(); loss.backward(); opt.step(); sched.step()
    net.eval(); return net

@torch.no_grad()
def predict(net, X, S):
    x = torch.tensor(X)[:, None].to(dev); s = torch.tensor(S).to(dev)
    return F.softmax(net(x, s), 1).cpu().numpy()

if __name__ == '__main__':
    mode = sys.argv[1] if len(sys.argv) > 1 else 'cv'
    t0 = time.time()
    tags = real_tags(); print('real tags usable:', len(tags), 'glyphs', sum(len(v) for v in tags.values()))
    Xs, Ss, Ys = synth_samples(int(os.environ.get('NSYN', 9000)), seed=1)
    print('synthetic glyphs', len(Ys), 'in', round(time.time() - t0, 1), 's; classes', np.bincount(Ys, minlength=12))
    names = sorted(tags)
    if mode == 'cv':
        K = 6; random.seed(3); random.shuffle(names)
        tot = ok = 0; exact = 0; confs_ok = []; confs_bad = []
        for k in range(K):
            test = names[k::K]; trainn = [n for n in names if n not in test]
            Xr = np.stack([g[0] for n in trainn for g in tags[n]]); Sr = np.stack([g[1] for n in trainn for g in tags[n]]); Yr = np.array([g[2] for n in trainn for g in tags[n]])
            net = train(Xs, Ss, Ys, Xr, Sr, Yr)
            for n in test:
                X = np.stack([g[0] for g in tags[n]]); S = np.stack([g[1] for g in tags[n]]); Y = np.array([g[2] for g in tags[n]])
                P = predict(net, X, S); pred = P.argmax(1)
                tot += len(Y); ok += (pred == Y).sum(); exact += int((pred == Y).all())
                for p, y, pr in zip(P, Y, pred):
                    (confs_ok if pr == y else confs_bad).append(float(p.max()))
                if not (pred == Y).all():
                    print('  WRONG', n, ''.join(CLASSES[i] for i in pred), 'vs', ''.join(CLASSES[i] for i in Y), np.round(P.max(1), 2))
        print(f'real glyph accuracy {ok}/{tot}  tags exact {exact}/{len(names)}')
        print('min confidence of correct glyphs', round(min(confs_ok), 3), ' wrong glyph confidences', np.round(sorted(confs_bad), 3)[:10]); print('correct-glyph confidence quantiles 0,1,5,10,25,50:', np.round(np.percentile(confs_ok,[0,1,5,10,25,50]),3))
    else:
        Xr = np.stack([g[0] for n in names for g in tags[n]]); Sr = np.stack([g[1] for n in names for g in tags[n]]); Yr = np.array([g[2] for n in names for g in tags[n]])
        net = train(Xs, Ss, Ys, Xr, Sr, Yr)
        torch.save(net.state_dict(), r'C:\MiningTraining\ml\glyphnet.pt'); print('saved')
    print('done in', round(time.time() - t0, 1), 's')
