"""Repack the existing translation from the 28 edited files in a staging tree.
The original font attribution is always kept from the verified release.
"""
import gzip
import shutil
import struct
import subprocess
import sys
from hashlib import sha256
from io import BytesIO
from pathlib import Path
from tempfile import TemporaryDirectory

import bsdiff4.core
import numpy as np
from build import BASE, MANIFEST_SHA, LAYOUT_SHA, OUTPUT, checked
from layout import generate
from setup_manifest import read_targets

def digest(data):
    return sha256(data).hexdigest()


def delta(original, localized):
    out = BytesIO()
    out.write(b"OZP1")
    if original is None:
        out.write(struct.pack("<BI",0,len(localized)))
        out.write(localized)
    elif len(original)==len(localized):
        xor = np.bitwise_xor(np.frombuffer(original,dtype=np.uint8),np.frombuffer(localized,dtype=np.uint8))
        blocks = [(i,xor[i:i+65536]) for i in range(0,len(xor),65536) if np.any(xor[i:i+65536])]
        out.write(struct.pack("<BII",1,len(localized),len(blocks)))
        for offs,block in blocks:
            out.write(struct.pack("<II",offs,len(block)))
            out.write(block.tobytes())
    else:
        controls,difference,extra=bsdiff4.core.diff(original,localized)
        if len(controls)%24:
            raise ValueError("Invalid BSDiff controls")
        out.write(struct.pack("<BII",2,len(localized),len(controls)//24))
        a_pos=e_pos=0
        for a,b,jump in struct.iter_unpack("8s8s8s",controls):
            a,b,jump=map(bsdiff4.core.decode_int64,(a,b,jump))
            if a<0 or b<0:
                raise ValueError("Invalid BSDiff command")
            out.write(struct.pack("<IIq",a,b,jump))
            out.write(difference[a_pos:a_pos+a]);a_pos+=a
            out.write(extra[e_pos:e_pos+b]);e_pos+=b
        if a_pos!=len(difference) or e_pos!=len(extra):
            raise ValueError("Incomplete BSDiff streams")
    return gzip.compress(out.getvalue(),compresslevel=7,mtime=0)


def main():
    project = BASE / "localization"
    original = project / "steam-original"
    staging = project / "staging"
    lines = checked("manifest.tsv", MANIFEST_SHA).read_text("utf-8-sig")
    rows = read_targets(lines)
    notice = "Ignorance_Data/StreamingAssets/OrwellZH/Font-LICENSE.txt"
    expected = {row[0] for row in rows} - {notice}
    staged = {p.relative_to(staging).as_posix() for p in staging.rglob("*") if p.is_file()}
    if len(rows) != 29 or len(expected) != 28 or staged != expected:
        raise ValueError(("Expected exactly the 28 localized targets", sorted(expected-staged), sorted(staged-expected)))
    if not (original / "Ignorance.exe").is_file():
        raise ValueError("The source game is missing Ignorance.exe")
    with TemporaryDirectory(prefix="package-", dir=BASE) as tmp:
        tmp = Path(tmp)
        resources = tmp / "resources"
        (resources / "payload").mkdir(parents=True)
        records = [lines.splitlines()[0]]
        for name, old, new, size, blob, packed in rows:
            if name == notice:
                shutil.copyfile(checked(blob, packed), resources/blob)
                records.append("\t".join((name, old, new, size, blob, packed)))
                continue
            src = original / name
            if old == "-":
                if src.exists():
                    raise ValueError(("Not a clean copy", name))
                before = None
            else:
                before = src.read_bytes()
                if digest(before) != old:
                    raise ValueError(("Wrong original", name))
            data = (staging/name).read_bytes()
            current = digest(data)
            if not data or current == old:
                raise ValueError(("No translated output", name))
            encoded = delta(before, data)
            key = "payload/" + digest((old+" "+current).encode("ascii"))[:32] + ".gz"
            (resources/key).write_bytes(encoded)
            records.append("\t".join((name,old,current,str(len(data)),key,digest(encoded))))
        new_manifest = ("\r\n".join(records)+"\r\n").encode("utf-8")
        read_targets(new_manifest.decode("utf-8"))
        (resources/"manifest.tsv").write_bytes(new_manifest)
        generate(project,original,staging,rows,resources/"layout.bin")
        for name in ("OrwellZh.cs","SetupWindow.cs","Compatible.cs","setup.manifest","setup_manifest.py"):
            shutil.copyfile(BASE/name,tmp/name)
        builder = (BASE/"build.py").read_text("utf-8-sig")
        if builder.count(MANIFEST_SHA) != 1:
            raise ValueError("Unexpected build.py")
        builder=builder.replace(LAYOUT_SHA,digest((resources/"layout.bin").read_bytes()))
        (tmp/"build.py").write_text(builder.replace(MANIFEST_SHA,digest(new_manifest)),encoding="utf-8")
        subprocess.run([sys.executable,"-B","build.py"],cwd=tmp,check=True)
        output = BASE / "out"
        output.mkdir(exist_ok=True)
        (tmp/OUTPUT.name).replace(output/OUTPUT.name)
        print(output/OUTPUT.name)

if __name__ == "__main__":
    main()
