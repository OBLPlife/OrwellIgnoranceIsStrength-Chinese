"""Rebuild only the XOR between stock and localized texture payloads."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import zlib

import numpy as np
from PIL import Image
import UnityPy
from UnityPy.export.Texture2DConverter import image_to_texture2d

from render_labels import render


HERE = Path(__file__).resolve().parent


def encode_changed_pixels(tex, old, original, localized):
    left, right = np.asarray(original), np.asarray(localized)
    changed = np.any(left != right, axis=2)
    if not changed.any() or original.size != localized.size or tex.m_MipCount != 1:
        raise ValueError(f"Unexpected size, mip chain or empty edit in {tex.m_Name}")
    encoded, fmt = image_to_texture2d(localized, tex.m_TextureFormat)
    if int(fmt) != tex.m_TextureFormat or len(encoded) != len(old):
        raise ValueError(f"Codec changed the storage layout of {tex.m_Name}")
    # Unity stores bottom rows first. Preserve every untouched BC block byte-for-byte,
    # since re-encoding a visually identical block can otherwise affect the whole image.
    flip = np.flipud(changed)
    if fmt in (10, 12):
        w, h = original.size
        if w % 4 or h % 4:
            raise ValueError("This recipe expects complete BC blocks")
        mask = flip.reshape(h // 4, 4, w // 4, 4).any(axis=(1, 3))
        stride = 8 if fmt == 10 else 16
    elif fmt in (3, 4):
        mask, stride = flip, int(fmt)
    else:
        raise ValueError(f"Unsupported texture format {fmt!s}")
    mask = mask.ravel()
    new = np.frombuffer(old, dtype=np.uint8).reshape(-1, stride).copy()
    new[mask] = np.frombuffer(encoded, dtype=np.uint8).reshape(-1, stride)[mask]
    return new.tobytes(), int(changed.sum())


def build(source, directory, previews=None):
    targets = json.loads((HERE / "targets.json").read_text(encoding="utf-8"))
    directory.mkdir(parents=True, exist_ok=True)
    if previews:
        previews.mkdir(parents=True, exist_ok=True)
    index = {}
    # No original image is embedded. Repeated payloads share the same XOR.
    for key, spec in targets.items():
        ref = spec["textures"][0]
        env = UnityPy.load(str(source / ref["file"]))
        obj = next(o for o in env.objects if o.path_id == int(ref["path_id"]) and o.type.name == "Texture2D")
        tex = obj.read()
        old = tex.get_image_data()
        if (tex.m_Name != ref["name"] or [tex.m_Width, tex.m_Height] != spec["size"]
                or tex.m_TextureFormat != spec["format"] or sha256(old).hexdigest() != spec["original_sha256"]):
            raise ValueError(f"Unexpected original {key}")
        original = tex.image.convert("RGBA")
        localized = render(key, original)
        new, pixels = encode_changed_pixels(tex, old, original, localized)
        xor = np.bitwise_xor(np.frombuffer(old, dtype="u1"), np.frombuffer(new, dtype="u1")).tobytes()
        delta = zlib.compress(xor, 9)
        (directory / f"{key}.xor.z").write_bytes(delta)
        index[key] = {"size": len(old), "localized_sha256": sha256(new).hexdigest(),
                      "delta_sha256": sha256(delta).hexdigest(), "changed_pixels_before_encoding": pixels}
        if previews:
            # Decode exactly the bytes the game will receive, including BC compression.
            tex.image_data = new
            decoded = tex.image.convert("RGBA")
            bg = Image.new("RGB", decoded.size, (53, 66, 75))
            bg.paste(decoded, mask=decoded.getchannel("A"))
            bg.thumbnail((800, 580))
            bg.save(previews / f"{key}.png")
        del env, obj, tex
    (directory / "index.json").write_text(json.dumps(index, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return index


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=HERE.parent / "steam-original/Ignorance_Data")
    parser.add_argument("--previews", type=Path, help="Optional private inspection directory for decoded previews")
    args = parser.parse_args()
    index = build(args.source.resolve(), HERE / "deltas", args.previews)
    print(f"Built {len(index)} XOR deltas.")
