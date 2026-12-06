"""Export glyphnet.pt to the binary the C# GlyphNet reads (BN folded into the convolutions) + parity vectors."""
import torch, numpy as np, struct, json, sys, os
sys.path.insert(0, os.path.dirname(__file__))
from glyphnet import Net, WIN, predict, dev
sd = torch.load(r'C:\MiningTraining\ml\glyphnet.pt', map_location='cpu')
def fold(cw, cb, bn):
    g, b, m, v = sd[f'{bn}.weight'], sd[f'{bn}.bias'], sd[f'{bn}.running_mean'], sd[f'{bn}.running_var']
    k = g / torch.sqrt(v + 1e-5)
    return (sd[cw] * k[:, None, None, None]).numpy(), ((sd[cb] - m) * k + b).numpy()
t = []
for c, b in (('c1', 'b1'), ('c2', 'b2'), ('c3', 'b3')):
    w, bb = fold(f'{c}.weight', f'{c}.bias', b); t += [w, bb]
t += [sd['fc1.weight'].numpy(), sd['fc1.bias'].numpy(), sd['fc2.weight'].numpy(), sd['fc2.bias'].numpy()]
out = r'C:\MiningTraining\ml\glyphnet.bin'
with open(out, 'wb') as f:
    f.write(b'GNET'); f.write(struct.pack('<i', 1))
    for a in t: f.write(np.ascontiguousarray(a, np.float32).tobytes())
print('wrote', out, os.path.getsize(out), 'bytes', [tuple(a.shape) for a in t])
# parity vectors
net = Net(); net.load_state_dict(sd); net.to(dev).eval()
rng = np.random.default_rng(5)
X = rng.random((4, WIN, WIN), dtype=np.float32); S = rng.random((4, 3), dtype=np.float32)
P = predict(net, X, S)
json.dump({'windows': X.reshape(4, -1).tolist(), 'shapes': S.tolist(), 'probs': P.tolist()}, open(r'C:\MiningTraining\ml\glyphnet-parity.json', 'w'))
print('parity vectors written')
