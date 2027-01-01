"""Rebuild the single installer from unpacked source with Windows and Python 3.11+."""
import hashlib
import os
from pathlib import Path
import subprocess
import tempfile

from setup_manifest import read_targets

BASE = Path(__file__).resolve().parent
OUTPUT = BASE / "Orwell_Ignorance_Is_Strength_ZH_CN_Setup.exe"
MANIFEST_SHA = "2ffe4facd0e339abd118bbdc0ebd0ec14de8e70474f2c6c398d69bc5c9305f0b"
LAYOUT_SHA = "9545520a59428fda4d8ac45c64fe7dcf0608fc1f7ac04ffa343eb0a459671b60"


def checked(name, digest):
    path = BASE / "resources" / name
    with path.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != digest:
            raise ValueError("Unexpected installer data: " + name)
    return path


def main():
    manifest = checked("manifest.tsv", MANIFEST_SHA)
    assets = {"manifest.tsv":manifest}
    for *_, name, digest in read_targets(manifest.read_text("utf-8-sig")):
        assets[name] = checked(name, digest)
    assets["layout.bin"] = checked("layout.bin", LAYOUT_SHA)
    compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    with tempfile.TemporaryDirectory(dir=BASE) as folder:
        program = Path(folder) / OUTPUT.name
        subprocess.run([
            str(compiler), "/nologo", "/utf8output", "/codepage:65001", "/target:winexe", "/platform:anycpu",
            "/optimize+", "/warnaserror+", "/define:EMBEDDED", "/out:" + str(program),
            "/win32manifest:" + str(BASE / "setup.manifest"),
            "/reference:System.Core.dll", "/reference:System.Windows.Forms.dll", "/reference:System.Drawing.dll",
            *[f"/resource:{path},{name},private" for name, path in assets.items()],
            str(BASE / "OrwellZh.cs"), str(BASE / "SetupWindow.cs"), str(BASE / "Compatible.cs")
        ], check=True)
        program.replace(OUTPUT)
    print(OUTPUT.name, len(assets), "embedded resources")


if __name__ == "__main__":
    main()
