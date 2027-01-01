"""Assemble independently translated worksheets and the baoyu review editions."""
import json
import re
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parent
MARK = re.compile(r"⟦([0-9]+)⟧")
ROW = re.compile(r"^\*\*([0-9a-f]{12})\*\* .*", re.MULTILINE)


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def catalog(reviewed=True, polished=True):
    fixes = {}
    if reviewed:
        fixes = read_json(ROOT / "translations/revisions.json")
    polish = read_json(ROOT / "translations/polish.json") if reviewed and polished else {}
    result = {}
    for source in sorted((ROOT / "source-batches").glob("*.json")):
        group = source.stem
        rows = read_json(source)
        translations = {}
        for sheet in sorted((ROOT / "translations").glob(group + "*.tsv")):
            if not re.fullmatch(re.escape(group) + r"(?:-\d+)?", sheet.stem):
                continue
            for line in sheet.read_text(encoding="utf-8-sig").splitlines():
                number, value = line.split("\t", 1)
                n = int(number)
                if n in translations or not value.strip():
                    raise ValueError((sheet, n))
                translations[n] = value
        if set(translations) != {r["n"] for r in rows}:
            raise ValueError(f"Incomplete or surplus ordinals in {group}")
        for row in rows:
            key = row["id"]
            en = row["en"]
            zh = translations[row["n"]]
            zh = en if zh == "=" else zh
            if reviewed:
                zh = fixes.get("units", {}).get(group + "/" + str(row["n"]), zh)
                for english, old, new in fixes.get("terms", []):
                    if english.lower() in en.lower():
                        zh = zh.replace(old, new)
                zh = polish.get(group + "/" + str(row["n"]), zh)
            if key in result or Counter(MARK.findall(en)) != Counter(MARK.findall(zh)):
                raise ValueError((key, group, row["n"], en, zh))
            result[key] = zh
    return result


def restore(parts, words):
    buf = []
    for part in parts:
        if isinstance(part, str):
            buf.append(part)
        else:
            value = MARK.sub(lambda m: part["tags"][int(m[1])], words[part["id"]])
            buf.extend((part["pre"], value, part["post"]))
    return "".join(buf)


def write_edition(words, filename, chunk_suffix=None):
    folder = ROOT / "baoyu"
    seen = []
    chunks = []
    for p in sorted((folder / "chunks").glob("chunk-[0-9][0-9].md")):
        original = p.read_text(encoding="utf-8")
        def replace(m):
            key = m[1]
            seen.append(key)
            return f"**{key}** {words[key]}"
        translated = ROW.sub(replace, original).strip()
        if chunk_suffix:
            (p.parent / (p.stem + chunk_suffix + ".md")).write_text(translated + "\n", encoding="utf-8")
        chunks.append(translated)
    if set(seen) != set(words) or len(seen) != len(words):
        raise ValueError("Markdown chunk coverage differs from source sheets")
    (folder / filename).write_text("\n\n".join(chunks) + "\n", encoding="utf-8")
    print(f"{filename}: {len(seen)} units across {len(chunks)} files", flush=True)


if __name__ == "__main__":
    import sys
    if sys.argv[-1] == "draft":
        write_edition(catalog(False), "03-draft.md", "-draft")
    elif sys.argv[-1] == "revised":
        write_edition(catalog(polished=False), "05-revision.md")
    elif sys.argv[-1] == "final":
        write_edition(catalog(), "translation.md", "-zh")

