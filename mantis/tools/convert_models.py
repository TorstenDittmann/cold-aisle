"""Rebuild the Godot game's models for Mantis.

Each GLB in ../models is baked the way scripts/build.gd shows it: turned and stretched,
fitted to its box or scaled to its height in life, stood on the floor at the origin, flat
sheet lit flat, and its paint toned down. The JPEG texture becomes a small PNG, because the
Mantis loader reads PNG. Run from the repository root:

    python3 mantis/tools/convert_models.py
"""
import io, json, math, struct, sys
from pathlib import Path
import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "models"
OUT = ROOT / "mantis" / "Assets" / "models"
PI = math.pi

# The same tables as scripts/build.gd.
MODEL_H = {
    "extinguisher": 0.56, "gas_cylinder": 1.7, "hose_reel": 0.66, "office_chair": 1.02, "pallet_truck": 1.2,
    "pump": 0.56, "pressure_tank": 1.75, "flight_case": 0.6, "crash_cart": 1.22, "cardboard_boxes": 0.85,
    "step_ladder": 1.65, "traffic_cone": 0.5, "wet_floor_sign": 0.62, "tote": 0.34, "pallet_boxes": 1.25,
    "cable_drum": 0.95, "vending_machine": 1.9, "water_cooler": 1.3, "lockers": 1.9, "mop_bucket": 1.3,
    "stacked_chairs": 0.82, "platform_trolley": 0.95, "wheelie_bin": 1.0, "wooden_crate": 1.0, "toolbox": 0.34,
    "hi_vis_jacket": 1.1, "waste_bin": 0.34, "handheld": 0.045, "gate_valve": 0.27, "security_camera": 0.2,
    "fire_panel": 0.42, "epo_button": 0.24,
}
MODEL_GLOW = {"vending_machine": 0.14, "fire_panel": 0.03, "epo_button": 0.04, "handheld": 0.35}
MODEL_TINT = {
    "extinguisher": 0.42, "gas_cylinder": 0.42, "hose_reel": 0.4, "pressure_tank": 0.3, "toolbox": 0.3,
    "fire_panel": 0.3, "epo_button": 0.42, "hi_vis_jacket": 0.5, "traffic_cone": 0.5, "wet_floor_sign": 0.5,
    "pallet_truck": 0.5, "mop_bucket": 0.5,
    "ups_cabinet": 0.42, "chiller_unit": 0.42, "crac_unit": 0.42, "electrical_cabinet": 0.42,
    "drop_box": 0.42, "key_cabinet": 0.45, "lockers": 0.5, "power_panel": 0.45, "breaker_panel": 0.45,
    "security_camera": 0.5, "gate_valve": 0.4, "wall_clock": 0.55, "first_aid_box": 0.5, "pallet_boxes": 0.5,
    "cardboard_boxes": 0.55, "water_cooler": 0.4, "vending_machine": 0.5,
}
MODEL_BOXY = {
    "ups_cabinet", "chiller_unit", "breaker_panel", "electrical_cabinet", "crac_unit", "power_panel",
    "first_aid_box", "key_cabinet", "drop_box", "lockers", "vending_machine", "notice_board", "flight_case",
    "wooden_crate", "pallet_boxes", "cardboard_boxes", "fire_panel", "workbench", "wood_pallet", "tote", "toolbox",
}
MODEL_WOOD = {"bench", "notice_board", "wooden_crate", "workbench", "wood_pallet", "cable_drum"}
MODEL_FIT = {
    "ups_cabinet": (1.2, 2.0, 0.9), "chiller_unit": (2.8, 2.4, 2.6),
    "breaker_panel": (2.0, 1.5, 0.1), "electrical_cabinet": (1.0, 2.0, 0.46), "crac_unit": (1.15, 2.1, 0.8),
    "power_panel": (0.42, 0.62, 0.09), "bench": (1.7, 1.6, 0.45), "notice_board": (1.1, 1.04, 0.04),
    "workbench": (2.0, 0.92, 0.75), "first_aid_box": (0.3, 0.36, 0.11), "key_cabinet": (0.42, 0.4, 0.1),
    "wall_clock": (0.34, 0.34, 0.05), "wood_pallet": (1.2, 0.15, 0.8), "drop_box": (0.6, 0.7, 0.6),
    "extension_ladder": (0.45, 3.2, 0.08),
}
MODEL_TURN = {"office_chair": -PI * 0.5, "wooden_crate": PI, "wheelie_bin": PI, "security_camera": -PI * 0.5}
MODEL_STRETCH = {"gas_cylinder": (0.65, 1, 0.65)}
COMPONENTS = {5120: np.int8, 5121: np.uint8, 5122: np.int16, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
WIDTH = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}


def read_glb(path):
    data = path.read_bytes()
    n = struct.unpack("<I", data[12:16])[0]
    doc = json.loads(data[20:20 + n])
    off = 20 + n
    blen = struct.unpack("<I", data[off:off + 4])[0]
    return doc, data[off + 8:off + 8 + blen]


def accessor(doc, binary, i):
    a = doc["accessors"][i]
    view = doc["bufferViews"][a["bufferView"]]
    dtype = np.dtype(COMPONENTS[a["componentType"]])
    width = WIDTH[a["type"]]
    start = view.get("byteOffset", 0) + a.get("byteOffset", 0)
    stride = view.get("byteStride", 0) or dtype.itemsize * width
    raw = np.frombuffer(binary, np.uint8, count=stride * (a["count"] - 1) + dtype.itemsize * width, offset=start)
    rows = np.lib.stride_tricks.as_strided(raw, (a["count"], dtype.itemsize * width), (stride, 1))
    out = np.ascontiguousarray(rows).view(dtype).reshape(a["count"], width)
    if a.get("normalized"):
        out = out.astype(np.float32) / np.iinfo(dtype).max
    return out


def node_matrix(node):
    if "matrix" in node:
        return np.array(node["matrix"], np.float64).reshape(4, 4).T
    t = np.eye(4)
    t[:3, 3] = node.get("translation", [0, 0, 0])
    x, y, z, w = node.get("rotation", [0, 0, 0, 1])
    r = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                  [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                  [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
    s = np.diag(node.get("scale", [1, 1, 1]))
    m = np.eye(4)
    m[:3, :3] = r @ s
    return t @ m


def first_mesh(doc):
    parents = {c: i for i, n in enumerate(doc["nodes"]) for c in n.get("children", [])}
    for i, n in enumerate(doc["nodes"]):
        if "mesh" in n:
            m = np.eye(4)
            j = i
            while j is not None:
                m = node_matrix(doc["nodes"][j]) @ m
                j = parents.get(j)
            return n["mesh"], m
    raise ValueError("no mesh")


def plain_band(vs, ax, lo, hi):
    bins = 60
    count = np.bincount(np.clip(((vs[:, ax] - lo) / (hi - lo) * bins).astype(int), 0, bins - 1), minlength=bins)
    first, last = int(bins * .1), int(bins * .9)
    quiet = count[first:last].min()
    limit = quiet * 2.0 + len(vs) * .002
    best, run = (first, first), first
    for q in range(first, last + 1):
        if q == last or count[q] > limit:
            if q - run > best[1] - best[0]:
                best = (run, q)
            run = q + 1
    step = (hi - lo) / bins
    return lo + best[0] * step, lo + best[1] * step


def fit_mesh(vs, ns, fit):
    lo, hi = vs.min(0), vs.max(0)
    size = hi - lo
    r = [fit[i] / size[i] for i in range(3)]
    even = sorted(r)[1]
    for ax in range(3):
        want = size[ax] * r[ax] / even
        if abs(want / size[ax] - 1) < .06:
            continue
        a, b = plain_band(vs, ax, lo[ax], hi[ax])
        w = b - a
        nw = w + (want - size[ax])
        if nw < w * .15:
            a, b, w, nw = lo[ax], hi[ax], size[ax], want
        f = nw / w
        x = vs[:, ax].copy()
        above, inside = x >= b, (x > a) & (x < b)
        vs[above, ax] = x[above] + (nw - w)
        vs[inside, ax] = a + (x[inside] - a) * f
        ns[inside, ax] /= f
    ns /= np.maximum(np.linalg.norm(ns, axis=1, keepdims=True), 1e-9)
    return vs, ns


def convert(src, name, size=256):
    doc, binary = read_glb(src)
    mesh_i, world = first_mesh(doc)
    prim = doc["meshes"][mesh_i]["primitives"][0]
    at = prim["attributes"]
    vs = accessor(doc, binary, at["POSITION"]).astype(np.float64)
    ns = accessor(doc, binary, at["NORMAL"]).astype(np.float64)
    uv = accessor(doc, binary, at["TEXCOORD_0"]).astype(np.float32)
    idx = accessor(doc, binary, prim["indices"]).reshape(-1).astype(np.uint32)
    turn = MODEL_TURN.get(name, 0.0)
    c, s = math.cos(turn), math.sin(turn)
    pre = np.diag([*MODEL_STRETCH.get(name, (1, 1, 1)), 1.0])
    rot = np.array([[c, 0, s, 0], [0, 1, 0, 0], [-s, 0, c, 0], [0, 0, 0, 1]])
    m = rot @ pre @ world
    vs = vs @ m[:3, :3].T + m[:3, 3]
    ns = ns @ np.linalg.inv(m[:3, :3])
    ns /= np.maximum(np.linalg.norm(ns, axis=1, keepdims=True), 1e-9)
    hand = name.startswith("hand_")
    if name in MODEL_FIT:
        vs, ns = fit_mesh(vs, ns, MODEL_FIT[name])
    lo, hi = vs.min(0), vs.max(0)
    size3 = hi - lo
    if hand:
        k = np.ones(3)
        centre = np.zeros(3)
    else:
        k = np.full(3, MODEL_H.get(name, 1.0) / size3[1])
        if name in MODEL_FIT:
            k = np.array(MODEL_FIT[name]) / size3
        centre = np.array([(lo[0] + hi[0]) / 2, lo[1], (lo[2] + hi[2]) / 2])
    vs = (vs - centre) * k
    ns = ns / k
    ns /= np.maximum(np.linalg.norm(ns, axis=1, keepdims=True), 1e-9)
    if name in MODEL_BOXY:
        a = np.abs(ns)
        axis = np.argmax(a, 1)
        flat = np.zeros_like(ns)
        flat[np.arange(len(ns)), axis] = np.sign(ns[np.arange(len(ns)), axis])
        ns = flat
    # texture
    mat = doc["materials"][prim.get("material", 0)]
    tex = mat["pbrMetallicRoughness"]["baseColorTexture"]["index"]
    img = doc["images"][doc["textures"][tex]["source"]]
    view = doc["bufferViews"][img["bufferView"]]
    picture = Image.open(io.BytesIO(binary[view.get("byteOffset", 0):view.get("byteOffset", 0) + view["byteLength"]])).convert("RGB")
    picture = picture.resize((size, size), Image.LANCZOS).quantize(96, dither=Image.Dither.NONE).convert("RGB")
    png = io.BytesIO()
    picture.save(png, "PNG", optimize=True)
    tint = MODEL_TINT.get(name, .58)
    colour = [tint, tint, min(1.0, tint * 1.03), 1.0]
    if name in MODEL_WOOD:
        colour = [.36, .42, .47, 1.0]
    if hand:
        colour = [.62, .58, .55, 1.0]
    material = {"name": name, "pbrMetallicRoughness": {"baseColorFactor": colour, "baseColorTexture": {"index": 0},
                "metallicFactor": 0.0, "roughnessFactor": 0.72}}
    if name in MODEL_GLOW:
        g = MODEL_GLOW[name]
        material["emissiveTexture"] = {"index": 0}
        material["emissiveFactor"] = [g, g, g]
    return write_glb(name, vs.astype(np.float32), ns.astype(np.float32), uv, idx, png.getvalue(), material), size3 * k


def write_glb(name, vs, ns, uv, idx, png, material):
    chunks, views, accessors = [], [], []
    offset = 0

    def add(data, target=None):
        nonlocal offset
        pad = (-len(data)) % 4
        view = {"buffer": 0, "byteOffset": offset, "byteLength": len(data)}
        if target:
            view["target"] = target
        chunks.append(data + b"\0" * pad)
        offset += len(data) + pad
        views.append(view)
        return len(views) - 1

    def acc(arr, kind, comp, target, minmax=False):
        v = add(arr.tobytes(), target)
        a = {"bufferView": v, "componentType": comp, "count": len(arr), "type": kind}
        if minmax:
            a["min"] = arr.min(0).tolist()
            a["max"] = arr.max(0).tolist()
        accessors.append(a)
        return len(accessors) - 1

    p = acc(vs, "VEC3", 5126, 34962, True)
    n = acc(ns, "VEC3", 5126, 34962)
    t = acc(uv, "VEC2", 5126, 34962)
    i = acc(idx, "SCALAR", 5125, 34963)
    image_view = add(png)
    doc = {
        "asset": {"version": "2.0", "generator": "cold-aisle convert_models.py"},
        "scene": 0, "scenes": [{"nodes": [0]}],
        "nodes": [{"name": name, "mesh": 0}],
        "meshes": [{"name": name, "primitives": [{"attributes": {"POSITION": p, "NORMAL": n, "TEXCOORD_0": t},
                                                   "indices": i, "material": 0}]}],
        "materials": [material],
        "textures": [{"source": 0, "sampler": 0}],
        "samplers": [{"magFilter": 9729, "minFilter": 9987, "wrapS": 10497, "wrapT": 10497}],
        "images": [{"bufferView": image_view, "mimeType": "image/png"}],
        "accessors": accessors, "bufferViews": views,
        "buffers": [{"byteLength": offset}],
    }
    js = json.dumps(doc, separators=(",", ":")).encode()
    js += b" " * ((-len(js)) % 4)
    body = b"".join(chunks)
    total = 12 + 8 + len(js) + 8 + len(body)
    return (struct.pack("<III", 0x46546C67, 2, total) + struct.pack("<II", len(js), 0x4E4F534A) + js
            + struct.pack("<II", len(body), 0x004E4942) + body)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    scenes = {}
    sizes = {}
    for src in sorted(SRC.glob("*.glb")):
        name = src.stem
        if name == "security_desk":
            continue   # build.gd draws the desk from boxes
        glb, size = convert(src, name, 128 if name.startswith("hand_") or MODEL_H.get(name, 1) < .5 else 256)
        (OUT / f"{name}.glb").write_bytes(glb)
        scenes[name] = f"models/{name}.glb"
        sizes[name] = [round(float(x), 3) for x in size]
    for sign in sorted(SRC.glob("sign_*.png")):
        Image.open(sign).convert("RGBA").resize((64, 64), Image.LANCZOS).save(OUT / sign.name, optimize=True)
    manifest = ROOT / "mantis" / "Assets" / "manifest.json"
    manifest.write_text(json.dumps({"scenes": scenes}, indent=2) + "\n")
    (OUT / "sizes.json").write_text(json.dumps(sizes, indent=1) + "\n")
    print(len(scenes), "models")


if __name__ == "__main__":
    main()
