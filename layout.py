"""Build the optional object and texture edits used on compatible game layouts."""
from collections import defaultdict
from hashlib import sha256
from io import BytesIO
from pathlib import Path
import gzip
import json
import struct

import numpy as np
import UnityPy


def edits(out, old, new):
    # Never store whole original game objects. Encode only the changed middle.
    cut = min(len(old), len(new))
    start = 0
    while start < cut and old[start] == new[start]:
        start += 1
    tail = 0
    while start + tail < cut and old[-1-tail] == new[-1-tail]:
        tail += 1
    a, b = old[start:len(old)-tail], new[start:len(new)-tail]
    overlap = min(len(a), len(b))
    mask = np.bitwise_xor(np.frombuffer(a[:overlap], np.uint8), np.frombuffer(b[:overlap], np.uint8))
    out.write(struct.pack("<iiii", len(old), len(new), start, tail))
    out.write(sha256(new).digest())
    out.write(mask.tobytes())
    out.write(b[overlap:])


def targets(project):
    by_file = defaultdict(dict)
    root = project / "image-work"
    for directory in (root, root / "supplement"):
        for spec in json.loads((directory / "targets.json").read_text("utf-8-sig")).values():
            for t in spec["textures"]:
                by_file[t["file"]][int(t["path_id"])] = t["name"]
    return by_file


def objects(file):
    env = UnityPy.load(str(file))
    return env, {o.path_id: o for o in env.objects}


def serialized(out, path, target):
    env1, orig = objects(path)
    env2, loc = objects(target)
    if orig.keys() - loc.keys():
        raise ValueError("Unexpected removed object")
    entries = []
    for pid, dst in loc.items():
        src = orig.get(pid)
        before = src.get_raw_data() if src else b""
        after = dst.get_raw_data()
        if src and before == after:
            continue
        if src and dst.type_id != src.type_id:
            raise ValueError("Incompatible object type")
        entries.append((pid, dst.type_id, dst.type.value, before, after))
    out.write(b"A"+struct.pack("<i", len(entries)))
    for pid, kind, cls, before, after in entries:
        out.write(struct.pack("<qii", pid, kind, cls))
        edits(out, before, after)


def textures(out, file, target, ids, stream):
    env1, orig = objects(file.with_suffix("") if stream else file)
    if stream:
        before, after = file.read_bytes(), target.read_bytes()
        # Inline images in the same asset are already covered by serialized().
        ids = {pid: name for pid, name in ids.items() if orig[pid].read().m_StreamData.size}
        if len(before) != len(after):
            raise ValueError("External texture file changed size")
    else:
        env2, loc = objects(target)
    out.write((b"S" if stream else b"B") + struct.pack("<i", len(ids)))
    for pid, name in ids.items():
        obj = orig[pid].read()
        if obj.m_Name != name:
            raise ValueError((file, pid, name))
        if stream:
            ref = obj.m_StreamData
            if ref.path != file.name or not ref.size:
                raise ValueError("Unexpected stream")
            start = ref.offset
            a, b = before[start:start+ref.size], after[start:start+ref.size]
            pos = -1
        else:
            a = bytes(obj.image_data)
            b = bytes(loc[pid].read().image_data)
            pos = orig[pid].get_raw_data().index(a)
        if len(a) != len(b) or a == b:
            raise ValueError(("Invalid texture change", file, name))
        key = name.encode("utf-8")
        out.write(struct.pack("<qiH",pid,pos,len(key))+key)
        edits(out,a,b)


def generate(project, original, staging, rows, dest):
    images = targets(project)
    with dest.open("wb") as f:
        f.write(b"OZC1")
        for rel, old, *_ in rows:
            if old == "-":
                continue
            name = rel.removeprefix("Ignorance_Data/")
            path = original / rel
            target = staging / rel
            raw = BytesIO()
            if name.endswith(".resS"):
                textures(raw, path, target, images[name[:-5]], True)
            elif name.startswith("AssetBundles/"):
                textures(raw, path, target, images[name], False)
            elif name == "Managed/Assembly-CSharp.dll":
                data = path.read_bytes()
                pe = struct.unpack_from("<I", data, 60)[0]
                raw.write(b"M"+data[pe+8:pe+12])
                # Mono modules can be built with another module ID or build date.
                root=data.index(b"BSJB")
                p=root+16+struct.unpack_from("<I",data,root+12)[0]
                count=struct.unpack_from("<H",data,p+2)[0]
                p+=4
                for _ in range(count):
                    pos, length = struct.unpack_from("<II",data,p)
                    name_end=data.index(0,p+8)
                    if data[p+8:name_end]==b"#GUID" and length==16:
                        raw.write(data[root+pos:root+pos+16])
                        break
                    p=(name_end+4)&~3
                else:
                    raise ValueError("No module ID")
            else:
                serialized(raw,path,target)
            if raw.getvalue()[0:1] != b"M" and raw.getvalue()[1:5] == bytes(4):
                raise ValueError("No changed object in "+rel)
            packed = gzip.compress(raw.getvalue(),compresslevel=6,mtime=0)
            key = rel.encode("utf-8")
            f.write(struct.pack("<H",len(key))+key)
            f.write(struct.pack("<ii",len(packed),raw.tell())+sha256(packed).digest()+packed)
