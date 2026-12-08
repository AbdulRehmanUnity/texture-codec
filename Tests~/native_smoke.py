"""Compare selected payloads with source pixels through the shipped macOS decoder.
Run with the encoder venv from the isolated Unity project root.
"""
import ctypes
import json
import math
import pathlib
import struct
import sys
import zlib

import numpy as np
from PIL import Image

package = pathlib.Path(sys.argv[1]).resolve()
library = ctypes.CDLL(str(package / "Plugins/macOS/libSatiswashArt.dylib"))
library.sw_art_open.argtypes = [ctypes.c_void_p, ctypes.c_int]
library.sw_art_open.restype = ctypes.c_void_p
library.sw_art_next.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_int,
                                ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int,
                                ctypes.POINTER(ctypes.c_void_p)]
library.sw_art_next.restype = ctypes.c_int
library.sw_art_close.argtypes = [ctypes.c_void_p]
selected = json.loads(pathlib.Path(".local/texture-codec/selected.json").read_text())["items"]
assert selected, "No selected payloads"
for item in selected:
    payload = pathlib.Path("Assets/Resources", item["payload"] + ".bytes").read_bytes()
    assert payload[:4] == b"ATC1"
    rgb_size = struct.unpack_from("<i", payload, 4)[0]
    rgb = ctypes.create_string_buffer(payload[8:8 + rgb_size])
    alpha = ctypes.create_string_buffer(zlib.decompress(payload[8 + rgb_size:], -15))
    width, height = item["width"], item["height"]
    canvas_width, canvas_height = (width + 1) // 2 * 2, (height + 1) // 2 * 2
    handle = library.sw_art_open(rgb, rgb_size)
    assert handle, "Native decoder rejected valid AV1"
    try:
        output = ctypes.c_void_p()
        size = library.sw_art_next(handle, alpha, len(alpha) - 1, canvas_width,
                                   canvas_height, width, height, ctypes.byref(output))
        assert size == width * height * 4
        decoded = np.frombuffer(ctypes.string_at(output, size), np.uint8).reshape(height, width, 4)
        source = np.asarray(Image.open(item["path"]).convert("RGBA").resize((width, height), Image.Resampling.LANCZOS))[::-1]
        assert np.array_equal(decoded[:, :, 3], source[:, :, 3]), "Alpha or vertical orientation differs"
        visible = source[:, :, 3] >= 8
        error = decoded[:, :, :3].astype(float)[visible] - source[:, :, :3][visible]
        mse = np.mean(error * error)
        psnr = 99 if mse == 0 else 10 * math.log10(65025 / mse)
        assert psnr >= 38, psnr
        print(f"NATIVE_SMOKE_PASS: {width}x{height}, alpha exact, bottom-left orientation, PSNR {psnr:.2f} dB; source PNG {pathlib.Path(item['path']).stat().st_size} B; AV1 payload {len(payload)} B")
    finally:
        library.sw_art_close(handle)
bad = ctypes.create_string_buffer(b"not an IVF frame")
assert not library.sw_art_open(bad, len(bad) - 1), "Malformed native input accepted"
print("NATIVE_MALFORMED_INPUT_PASS")
