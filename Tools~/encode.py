"""Texture codec encoder (step 2 of the pipeline, run from the project root).

  python3 -I /path/to/texture-codec/Tools~/encode.py [--floor 41] [--gain 2.0]

Reads .local/texture-codec/candidates.json (written by Tools > Texture Codec > 1 Collect Candidates on the Android
target), encodes each texture at its imported Android size using AV1 (AV1 4:4:4, R/G/B stored directly as the
three planes, exact raw-DEFLATE alpha), choosing the highest CRF whose quality on visible pixels stays >= --floor dB.
A texture is selected only when its payload is at least --gain times smaller than its estimated ASTC cost in the APK.
Writes Assets/Resources/TextureCodec/Payloads/<guid>.bytes and .local/texture-codec/selected.json.
Requires PyAV (bundles ffmpeg with libaom-av1 and dav1d), Pillow and numpy."""
import argparse, hashlib, io, json, os, struct, zlib, sys
import numpy as np, av
from PIL import Image

ap = argparse.ArgumentParser()
ap.add_argument("--project", default=".", help="Unity project root containing Assets and .local/texture-codec")
ap.add_argument("--floor", type=float, default=41.0)
ap.add_argument("--gain", type=float, default=2.0)
ap.add_argument("--cpu", type=int, default=6)
ap.add_argument("--jobs", type=int, default=4)
ap.add_argument("--only", action="append", default=[], help="encode only these paths and merge into the existing selected.json")
args = ap.parse_args()
if not 0 < args.floor <= 99 or args.gain <= 1 or args.jobs < 1 or not 0 <= args.cpu <= 8:
    ap.error("floor must be in (0,99], gain > 1, jobs >= 1 and cpu in [0,8]")
os.chdir(os.path.abspath(args.project))
if not os.path.isdir("Assets") or not os.path.isfile(".local/texture-codec/candidates.json"):
    ap.error("Run Collect Candidates first and select the Unity project root with --project")

WORK = ".local/texture-codec"
OUT = "Assets/Resources/TextureCodec/Payloads"
os.makedirs(OUT, exist_ok=True)
cands = json.load(open(WORK + "/candidates.json"))["items"]
previous = []
if args.only:
    previous = [x for x in json.load(open(WORK + "/selected.json"))["items"] if x["path"] not in args.only] if os.path.isfile(WORK + "/selected.json") else []
    cands = [c for c in cands if c["path"] in args.only]


def dilate(rgba):
    """Fill RGB under transparent pixels from nearby visible pixels (push-pull), like Unity's alpha dilation."""
    a = (rgba[:, :, 3] >= 1).astype(np.float32)
    if a.all() or not a.any():
        return rgba
    levels = [(rgba[:, :, :3].astype(np.float32) * a[..., None], a)]
    while min(levels[-1][1].shape) > 1:
        c, w = levels[-1]
        h2, w2 = (c.shape[0] + 1) // 2, (c.shape[1] + 1) // 2
        cp = np.zeros((h2 * 2, w2 * 2, 3), np.float32); wp = np.zeros((h2 * 2, w2 * 2), np.float32)
        cp[:c.shape[0], :c.shape[1]] = c; wp[:w.shape[0], :w.shape[1]] = w
        levels.append((cp.reshape(h2, 2, w2, 2, 3).sum((1, 3)), wp.reshape(h2, 2, w2, 2).sum((1, 3))))
    col = levels[-1][0] / np.maximum(levels[-1][1], 1e-6)[..., None]
    for c, w in reversed(levels[:-1]):
        up = np.repeat(np.repeat(col, 2, 0), 2, 1)[:c.shape[0], :c.shape[1]]
        mine = c / np.maximum(w, 1e-6)[..., None]
        col = np.where((w > 0)[..., None], mine, up)
    out = rgba.copy()
    hole = rgba[:, :, 3] == 0
    out[hole, :3] = np.clip(np.rint(col[hole]), 0, 255).astype(np.uint8)
    return out


def encode(can, crf):
    H, W = can.shape[:2]
    buf = io.BytesIO(); o = av.open(buf, "w", format="ivf")
    s = o.add_stream("libaom-av1", rate=1); s.width, s.height, s.pix_fmt = W, H, "yuv444p"
    s.options = {"crf": str(crf), "cpu-used": str(args.cpu), "b": "0", "row-mt": "1"}
    f = av.VideoFrame(W, H, "yuv444p")
    for i in range(3):
        ls = f.planes[i].line_size; p = np.zeros((H, ls), np.uint8); p[:, :W] = can[:, :, i]; f.planes[i].update(p.tobytes())
    for pk in s.encode(f): o.mux(pk)
    for pk in s.encode(None): o.mux(pk)
    o.close(); data = buf.getvalue()
    fr = next(av.open(io.BytesIO(data), format="ivf").decode(video=0))
    dec = np.stack([np.frombuffer(fr.planes[i], np.uint8).reshape(H, -1)[:, :W] for i in range(3)], -1)
    return data, dec


def psnr(src, dec):
    m = src[:, :, 3] >= 8
    if not m.any(): return 99.0
    e = (dec[:src.shape[0], :src.shape[1]].astype(np.float32) - src[:, :, :3])[m]
    mse = float((e * e).mean())
    return 99.0 if mse < 1e-9 else 10 * np.log10(65025 / mse)


def work(i):
    c = cands[i]
    path, w, h = c["path"], c["width"], c["height"]
    name = c["guid"]
    im = Image.open(path).convert("RGBA")
    if im.size != (w, h):
        im = im.resize((w, h), Image.LANCZOS)  # match the Android import size so sprite rects/UVs stay exact
    src = np.asarray(im)
    blank = float((src[:, :, 3] == 0).mean())
    astc_apk = c["storageBytes"] * (1 - blank) * 0.9
    W, H = (w + 1) // 2 * 2, (h + 1) // 2 * 2
    can = np.zeros((H, W, 4), np.uint8); can[:h, :w] = dilate(src)
    zc = zlib.compressobj(9, zlib.DEFLATED, -15); alpha = zc.compress(can[:, :, 3].tobytes()) + zc.flush()
    best = None
    lo, hi = 14, 50
    while hi - lo > 3:
        mid = (lo + hi) // 2
        data, dec = encode(can, mid)
        if psnr(src, dec) >= args.floor: best, lo = (data, mid), mid
        else: hi = mid
    if best is None:
        return i, None, "%3d/%d skip (quality floor not reachable)  %s" % (i + 1, len(cands), path)
    data, crf = best
    size = 8 + len(data) + len(alpha)
    keep = size * args.gain <= astc_apk
    line = "%3d/%d %s %7.0fKB -> %6.0fKB x%5.1f crf%d  %s" % (i + 1, len(cands), "KEEP" if keep else "skip", astc_apk / 1e3, size / 1e3, astc_apk / size, crf, path)
    if not keep:
        return i, None, line
    with open(OUT + "/" + name + ".bytes", "wb") as f:
        f.write(b"ATC1" + struct.pack("<i", len(data)) + data + alpha)
    return i, dict(path=path, guid=name, payload="TextureCodec/Payloads/" + name, sha256=hashlib.sha256(open(path, "rb").read()).hexdigest(),
                   width=w, height=h, astc=astc_apk, size=size), line


if __name__ == "__main__":
    import multiprocessing as mp
    results = {}
    with mp.get_context("fork").Pool(args.jobs) as pool:
        for i, r, line in pool.imap_unordered(work, range(len(cands))):
            print(line, flush=True)
            results[i] = r
    selected = [results[i] for i in sorted(results) if results[i]]
    prev_count = len(previous)
    tot_astc = sum(s.pop("astc") for s in selected); tot_av1 = sum(s.pop("size") for s in selected)
    selected = previous + selected

    # Apply owns payload deletion: encoding must not break the last applied registry.
    keepset = {s["guid"] + ".bytes" for s in selected}
    json.dump({"items": selected}, open(WORK + "/selected.json", "w"), indent=1)
    print("\nselected %d of %d textures: est. APK %.1f MB -> %.1f MB (saves %.1f MB)" % (len(selected), len(cands), tot_astc / 1e6, tot_av1 / 1e6, (tot_astc - tot_av1) / 1e6))
