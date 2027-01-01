"""Check localized stock builds against the original serialized and pixel byte ranges."""
import argparse
from collections import Counter, defaultdict
from hashlib import sha256
import json
from pathlib import Path

import UnityPy

from apply_visuals import HERE, asset_member, records, texture_object


def compare_surrounding(old, new, spans):
    if len(old) != len(new):
        raise ValueError("Asset member size changed")
    last = 0
    for pos, size in sorted(spans):
        if pos < last or pos + size > len(old) or old[last:pos] != new[last:pos]:
            raise ValueError("Data outside target ranges changed")
        last = pos + size
    if old[last:] != new[last:]:
        raise ValueError("Trailing non-image data changed")


def audit(source, staging):
    def staged(relative):
        p = staging / relative
        return p if p.exists() else source / relative

    counts = Counter()
    external = defaultdict(list)
    for relative, refs in records().items():
        orig_env = UnityPy.load((source / relative).read_bytes())
        new_env = UnityPy.load(staged(relative).read_bytes())
        old_member, old_file = asset_member(orig_env)
        new_member, new_file = asset_member(new_env)
        if old_member != new_member or old_file.objects.keys() != new_file.objects.keys():
            raise ValueError(f"CAB name or object list changed in {relative}")
        inline = []
        for ref, spec, build, _ in refs:
            obj, old = texture_object(old_file, ref, spec)
            _, new = texture_object(new_file, ref, spec)
            if old.image_data:
                pos = obj.get_raw_data().index(old.image_data) + obj.byte_start
                inline.append((pos, len(old.image_data)))
                content = new.image_data
                counts["inline_texture_objects"] += 1
            else:
                stream = old.m_StreamData
                external[stream.path].append((stream.offset, stream.size))
                if (stream.offset, stream.size, stream.path) != (new.m_StreamData.offset, new.m_StreamData.size, new.m_StreamData.path):
                    raise ValueError(f"Stream moved for {ref}")
                with staged(stream.path).open("rb") as file:
                    file.seek(stream.offset)
                    content = file.read(stream.size)
                counts["streamed_texture_objects"] += 1
            if sha256(content).hexdigest() != build["localized_sha256"]:
                raise ValueError(f"Wrong pixel payload at {ref}")
        compare_surrounding(old_file.reader.bytes, new_file.reader.bytes, inline)
        counts["serialized_files"] += 1
        counts["unchanged_sprite_objects"] += sum(o.type.name == "Sprite" for o in old_file.objects.values())
    for relative, spans in external.items():
        compare_surrounding((source / relative).read_bytes(), staged(relative).read_bytes(), spans)
        counts["externally_verified_stream_files"] += 1
    return dict(counts)


if __name__ == "__main__":
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("--source", type=Path, default=HERE.parent / "steam-original/Ignorance_Data")
    args.add_argument("--staging", type=Path, required=True)
    options = args.parse_args()
    print(json.dumps(audit(options.source.resolve(), options.staging.resolve()), indent=2))
