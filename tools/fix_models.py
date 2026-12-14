"""One-off geometry repairs to models/*.glb, already applied: running it again would apply them twice.
    python3 tools/fix_models.py models"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import glb_io as glb, numpy as np
M = sys.argv[1]

def load(n):
    j, d = glb.load(f'{M}/{n}.glb')
    p = j['meshes'][0]['primitives'][0]
    V = glb.verts(j, d, p)
    I = glb.acc(j, d, p['indices']).astype(np.int64).reshape(-1, 3)
    return j, d, p, V, I

def save(n, j, d, p, V, I):
    out = glb.rebuild(j, d, p, I.reshape(-1), V)
    glb.save(f'{M}/{n}.glb', j, out)

# pallet_truck: generated with a second handle standing up off the fork tips; keep the one on the pump
j, d, p, V, I = load('pallet_truck')
c = V[I][:, :, :3].mean(1)
keep = ~((c[:, 0] > 0.75) & (c[:, 1] > -0.5))
print('pallet_truck: removed', (~keep).sum(), 'triangles')
save('pallet_truck', j, d, p, V, I[keep])

# waste_bin: generated as an open tube, with no bottom; give it one
j, d, p, V, I = load('waste_bin')
P = V[:, :3]
y0 = P[:, 1].min()
r = np.hypot(P[:, 0], P[:, 2])
nrm = V[:, 3:6]
inner = ((nrm[:, 0] * P[:, 0] + nrm[:, 2] * P[:, 2]) / np.maximum(r, 1e-6)) < -0.5
low = inner & (P[:, 1] < y0 + 0.1)
uv = V[low][:, 6:8].mean(0)
y = y0 + 0.02
R = 0.77
seg = 48
base = len(V)
ring = [[0.0, y, 0.0, 0, 1, 0, uv[0], uv[1]]]
for k in range(seg):
    a = 2 * np.pi * k / seg
    ring.append([R * np.cos(a), y, R * np.sin(a), 0, 1, 0, uv[0], uv[1]])
tris = []
for k in range(seg):
    a, b = base + 1 + k, base + 1 + (k + 1) % seg
    tris.append([base, b, a])     # counter-clockwise seen from above: faces up
V2 = np.vstack([V, np.array(ring, dtype=np.float32)])
T = np.array(tris)
e = np.cross(V2[T[:, 1], :3] - V2[T[:, 0], :3], V2[T[:, 2], :3] - V2[T[:, 0], :3])
assert (e[:, 1] > 0).all()
print('waste_bin: added a floor of', seg, 'triangles')
save('waste_bin', j, d, p, V2, np.vstack([I, T]))

# lockers: generated as a slab a tenth as deep as it should be, and stretched to depth in the
# game, which drew the handles and vents out into long spikes. Deepen the body instead: the
# doors and everything standing proud of them keep their shape, the back moves back.
j, d, p, V, I = load('lockers')
z = V[:, 2].copy()
front = 0.0                       # the door faces are at z 0.007..0.022; behind this is body
depth = 0.44                      # as deep as the old four-times stretch made it
k = (depth - (z.max() - front)) / (front - z.min())
back = z < front
V[back, 2] = front + (z[back] - front) * k
print('lockers: body deepened %.3f -> %.3f' % (z.max() - z.min(), V[:, 2].max() - V[:, 2].min()))
save('lockers', j, d, p, V, I)
