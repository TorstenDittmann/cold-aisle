# tex.py name size : src glb -> pad/name.glb with its texture shrunk to size x size without the
# dark seams a plain shrink leaves (unused texels are ignored while shrinking, then filled outward).
import sys, json, struct, io, os, numpy as np
from PIL import Image, ImageDraw
n, size = sys.argv[1], int(sys.argv[2])
src = f'cut/{n}.glb' if os.path.exists(f'cut/{n}.glb') else f'raw/{n}.glb'
b = open(src, 'rb').read()
jl = struct.unpack('<I', b[12:16])[0]
j = json.loads(b[20:20 + jl])
bo = 20 + jl + 8
bl = struct.unpack('<I', b[20 + jl:24 + jl])[0]
bin_ = b[bo:bo + bl]
views = [bin_[v.get('byteOffset', 0):v.get('byteOffset', 0) + v['byteLength']] for v in j['bufferViews']]
def acc(ai, dt, w):
    a = j['accessors'][ai]; v = j['bufferViews'][a['bufferView']]
    off = v.get('byteOffset', 0) + a.get('byteOffset', 0)
    stride = v.get('byteStride', 0)
    if stride and stride != np.dtype(dt).itemsize * w:
        raw = np.frombuffer(bin_, np.uint8, stride * a['count'], off).reshape(a['count'], stride)[:, :np.dtype(dt).itemsize * w]
        return np.frombuffer(raw.tobytes(), dt).reshape(-1, w)
    return np.frombuffer(bin_, dt, a['count'] * w, off).reshape(-1, w)
pr = j['meshes'][0]['primitives'][0]
uv = acc(pr['attributes']['TEXCOORD_0'], '<f4', 2)
ia = j['accessors'][pr['indices']]
idx = acc(pr['indices'], {5125: '<u4', 5123: '<u2'}[ia['componentType']], 1).reshape(-1, 3)
im_i = j['images'][0]
img = Image.open(io.BytesIO(views[im_i['bufferView']])).convert('RGB')
M = 2048
mask = Image.new('L', (M, M), 0)
d = ImageDraw.Draw(mask)
for t in idx:
    p = [(float(uv[k][0]) % 1.0 * M if uv[k][0] != 1.0 else M, float(uv[k][1]) % 1.0 * M if uv[k][1] != 1.0 else M) for k in t]
    d.polygon(p, fill=255, outline=255)
rgb = np.asarray(img.resize((M, M), Image.BILINEAR), np.float32)
m = np.asarray(mask, np.float32) / 255.0
f = M // size
pm = (rgb * m[..., None]).reshape(size, f, size, f, 3).sum((1, 3))
w = m.reshape(size, f, size, f).sum((1, 3))
out = np.where(w[..., None] > 0, pm / np.maximum(w[..., None], 1e-6), 0)
have = w > f * f * 0.02
out[~have] = 0
for _ in range(24):
    if have.all(): break
    acc_c = np.zeros_like(out); acc_n = np.zeros(have.shape, np.float32)
    for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)):
        acc_c += np.roll(out * have[..., None], (dy, dx), (0, 1)); acc_n += np.roll(have.astype(np.float32), (dy, dx), (0, 1))
    fill = (~have) & (acc_n > 0)
    out[fill] = acc_c[fill] / acc_n[fill][:, None]
    have = have | fill
buf = io.BytesIO(); Image.fromarray(np.clip(out, 0, 255).astype(np.uint8)).save(buf, 'JPEG', quality=88)
views[im_i['bufferView']] = buf.getvalue(); im_i['mimeType'] = 'image/jpeg'
nb = bytearray()
for v, data in zip(j['bufferViews'], views):
    nb += b'\0' * (-len(nb) % 4)
    v['byteOffset'] = len(nb); v['byteLength'] = len(data); nb += data
nb += b'\0' * (-len(nb) % 4)
j['buffers'][0]['byteLength'] = len(nb)
jb = json.dumps(j).encode(); jb += b' ' * (-len(jb) % 4)
os.makedirs('pad', exist_ok=True)
open(f'pad/{n}.glb', 'wb').write(struct.pack('<4sII', b'glTF', 2, 28 + len(jb) + len(nb)) + struct.pack('<I4s', len(jb), b'JSON') + jb + struct.pack('<I4s', len(nb), b'BIN\0') + bytes(nb))
