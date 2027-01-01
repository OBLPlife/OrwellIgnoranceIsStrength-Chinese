"""Apply the image layer to a separate, possibly already localized, build directory."""
import argparse
from collections import defaultdict
from hashlib import sha256
import json
import os
from pathlib import Path
from tempfile import TemporaryDirectory
import zlib

import UnityPy
from UnityPy.files.SerializedFile import SerializedFile
from UnityPy.streams import EndianBinaryReader


HERE = Path(__file__).resolve().parent


def known_path(root, relative):
    path = (root / relative).resolve()
    if not path.is_relative_to(root):
        raise ValueError(f"Invalid relative asset path {relative!r}")
    return path


def records():
    targets = json.loads((HERE / "targets.json").read_text(encoding="utf-8"))
    index = json.loads((HERE / "deltas/index.json").read_text(encoding="utf-8"))
    if targets.keys() != index.keys():
        raise ValueError("Target list does not match the available deltas")
    groups = defaultdict(list)
    for key, spec in targets.items():
        packed = (HERE / "deltas" / f"{key}.xor.z").read_bytes()
        build = index[key]
        if sha256(packed).hexdigest() != build["delta_sha256"]:
            raise ValueError(f"Corrupt image delta {key}")
        delta = zlib.decompress(packed)
        if len(delta) != build["size"]:
            raise ValueError(f"Wrong delta size {key}")
        for ref in spec["textures"]:
            groups[ref["file"]].append((ref, spec, build, delta))
    return groups


def replace_content(old, target, build, delta, detail):
    fingerprint = sha256(old).hexdigest()
    if fingerprint == build["localized_sha256"]:
        return None
    if len(old) != len(delta) or fingerprint != target["original_sha256"]:
        raise ValueError(f"Unexpected original texture bytes at {detail}")
    # Big-integer XOR stays in the standard library and keeps the original byte count.
    new = (int.from_bytes(old, "little") ^ int.from_bytes(delta, "little")).to_bytes(len(old), "little")
    if sha256(new).hexdigest() != build["localized_sha256"]:
        raise ValueError(f"Localized texture hash mismatch at {detail}")
    return new


def asset_member(env):
    root = env.file
    if isinstance(root, SerializedFile):
        return None, root
    members = list(root.files.items())
    if len(members) != 1 or not isinstance(members[0][1], SerializedFile):
        raise ValueError("Unexpected UnityFS layout")
    return members[0]


def texture_object(asset, ref, spec):
    obj = asset.objects[int(ref["path_id"])]
    if obj.type.name != "Texture2D":
        raise ValueError(f"Unexpected class for {ref}")
    tex = obj.read()
    if (tex.m_Name != ref["name"] or [tex.m_Width, tex.m_Height] != spec["size"]
            or tex.m_TextureFormat != spec["format"] or tex.m_MipCount != spec["mips"]):
        raise ValueError(f"Unexpected texture metadata for {ref}")
    return obj, tex


def patch_group(relative, rows, locate, produce):
    env = UnityPy.load(locate(relative).read_bytes())
    member, asset = asset_member(env)
    inline = None
    streams = {}
    changed = 0
    for ref, spec, build, delta in rows:
        obj, tex = texture_object(asset, ref, spec)
        stream = tex.m_StreamData
        if tex.image_data:
            old = tex.image_data
            new = replace_content(old, spec, build, delta, ref)
            if new is None:
                continue
            body = obj.get_raw_data()
            pos = body.find(old)
            if pos < 0 or body.find(old, pos + 1) >= 0:
                raise ValueError(f"Ambiguous inline payload at {ref}")
            if inline is None:
                inline = bytearray(asset.reader.bytes)
            pos += obj.byte_start
            if inline[pos:pos + len(old)] != old:
                raise ValueError(f"Invalid serialized object offset at {ref}")
            inline[pos:pos + len(old)] = new
        elif stream and stream.path and stream.size:
            if member is not None or Path(stream.path).name != stream.path:
                raise ValueError(f"Unexpected streamed texture layout at {ref}")
            if stream.path not in streams:
                streams[stream.path] = [bytearray(locate(stream.path).read_bytes()), False]
            data = streams[stream.path][0]
            pos = stream.offset
            new = replace_content(bytes(data[pos:pos + stream.size]), spec, build, delta, ref)
            if new is None:
                continue
            data[pos:pos + stream.size] = new
            streams[stream.path][1] = True
        else:
            raise ValueError(f"Missing payload at {ref}")
        changed += 1
    if inline is not None:
        if member is None:
            produce(relative, inline)
        else:
            reader = EndianBinaryReader(bytes(inline))
            reader.flags = asset.flags
            # The CAB remains byte-identical outside the verified pixel payload offsets.
            env.file.files[member] = reader
            produce(relative, env.file.save(packer="original"))
    for stream_name, (data, edited) in streams.items():
        if edited:
            produce(stream_name, data)
    return changed


def verify_group(relative, rows, locate):
    env = UnityPy.load(locate(relative).read_bytes())
    _, asset = asset_member(env)
    for ref, spec, build, _ in rows:
        _, tex = texture_object(asset, ref, spec)
        pixels = tex.image_data
        if not pixels:
            stream = tex.m_StreamData
            with locate(stream.path).open("rb") as fp:
                fp.seek(stream.offset)
                pixels = fp.read(stream.size)
        if sha256(pixels).hexdigest() != build["localized_sha256"]:
            raise ValueError(f"Read-back failed for {ref}")


def stage_images(source, staging, dry_run=False):
    source = Path(source).resolve()
    staging = Path(staging).resolve()
    original = (HERE.parent / "steam-original").resolve()
    if (staging == source or staging.is_relative_to(source) or source.is_relative_to(staging)
            or staging.is_relative_to(original)
            or any(part.lower() == "steamapps" for part in staging.parts)):
        raise ValueError("The destination must be a separate workspace build directory.")
    if not source.is_dir():
        raise ValueError("The source Ignorance_Data directory is missing")
    groups = records()
    staging.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(prefix=".orwell-image-", dir=staging.parent) as tmp:
        temporary = Path(tmp)
        generated = set()

        def locate(relative):
            for root in (temporary, staging, source):
                candidate = known_path(root, relative)
                if candidate.is_file():
                    return candidate
            raise FileNotFoundError(relative)

        def produce(relative, data):
            path = known_path(temporary, relative)
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(data)
            generated.add(relative)

        changed = sum(patch_group(relative, rows, locate, produce) for relative, rows in groups.items())
        for relative, rows in groups.items():
            verify_group(relative, rows, locate)
        if not dry_run:
            installed = []
            try:
                for relative in sorted(generated):
                    path = known_path(staging, relative)
                    path.parent.mkdir(parents=True, exist_ok=True)
                    backup = None
                    if path.exists():
                        backup = known_path(temporary / "before", relative)
                        backup.parent.mkdir(parents=True, exist_ok=True)
                        os.replace(path, backup)
                    installed.append((path, backup))
                    os.replace(known_path(temporary, relative), path)
            except OSError:
                for path, backup in reversed(installed):
                    if backup:
                        os.replace(backup, path)
                    elif path.exists():
                        path.unlink()
                raise
    return {"textures": sum(map(len, groups.values())), "changed": changed, "files": sorted(generated)}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=HERE.parent / "steam-original/Ignorance_Data")
    parser.add_argument("--staging", type=Path, required=True, help="Build's Ignorance_Data directory")
    parser.add_argument("--dry-run", action="store_true", help="Build and read back in temporary files only")
    args = parser.parse_args()
    print(json.dumps(stage_images(args.source, args.staging, args.dry_run), ensure_ascii=False, indent=2))
