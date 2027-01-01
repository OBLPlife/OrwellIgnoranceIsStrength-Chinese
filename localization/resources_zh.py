"""Write Chinese to the English slots in a staged Unity data directory."""
from collections import Counter, defaultdict
from hashlib import sha256
from pathlib import Path
from xml.etree import ElementTree as ET
from xml.sax.saxutils import escape
import argparse
import json
import re

import UnityPy
from atlas import add_fonts
from catalog import MARK, catalog, restore
from game_text import DATA, FILES, ROOT, at, dump, load, node, script_id, scripts

OUT = ROOT / "staging/Ignorance_Data"
ELEMENT = re.compile(r'(<data\b[^>]*\bname="([^"]+)"[^>]*>(?:(?!</data>).)*?<value(?![^>]*\/>)[^>]*>)((?:(?!</data>).)*?)(</value>)', re.S)


def utf16_length(value):
    return len(value.encode("utf-16-le")) // 2


def assign(tree, path, value):
    at(tree, path[:-1])[path[-1]] = value


def localize_xml(text, entries):
    keys = {p[-1]: (original, translated) for p, original, translated in entries}
    original_xml = ET.fromstring(text)
    current = {el.attrib["name"]: el.findtext("value") for el in original_xml.findall("data")}
    for key, (original, _) in keys.items():
        if current[key] != original:
            raise ValueError(("resx source", key))
    rewritten = ELEMENT.sub(lambda m: m[1] + (escape(keys[m[2]][1]) if m[2] in keys else m[3]) + m[4], text)
    after = {el.attrib["name"]: el.findtext("value") for el in ET.fromstring(rewritten).findall("data")}
    if after != {key: keys.get(key, (None, value))[1] for key, value in current.items()}:
        raise ValueError("ResX round trip changed its keys or values")
    return rewritten


def grouped_locations(vocabulary):
    groups = defaultdict(lambda: defaultdict(list))
    for loc in load("locations.json"):
        translated = restore(loc["parts"], vocabulary)
        if loc["file"] == "level3" and loc["pid"] == 36332 and loc["path"] == ["m_text"]:
            if loc["source"] != "April 12, 2017":
                raise ValueError(("weather date", loc["source"]))
            translated = "2017-04-12"
        groups[loc["file"]][loc["pid"]].append((loc["path"], loc["source"], translated))
    return groups


def collect_spans(files, groups, corrections):
    expected, unresolved = {}, []
    for name, f in files.items():
        for obj in f.objects.values():
            if obj.type.name != "MonoBehaviour":
                continue
            sid = script_id(obj)
            if sid not in scripts() or scripts()[sid].m_ClassName != "UpdateProfileState":
                continue
            t = obj.read_typetree(nodes=node(sid))
            data = t["_data"]
            value_path = ["_data", "value", "_text", 1]
            drop_path = ["_data", "DropTextLocalized", "_text", 1]
            original_value, original_drop = at(t, value_path), at(t, drop_path)
            if not original_drop:
                continue
            entries = {tuple(p): tr for p, _, tr in groups[name].get(obj.path_id, [])}
            value = entries.get(tuple(value_path), original_value)
            drop = entries.get(tuple(drop_path), original_drop)
            correction = corrections.get(name + "/" + str(obj.path_id), {})
            value = correction.get("value", value)
            drop = correction.get("drop", drop)
            a = data["DragTextStartIndex"]["_textIndex"][1]
            b = data["DragTextEndIndex"]["_textIndex"][1]
            if correction.get("original"):
                expected[name, obj.path_id] = {"original": True, "value": original_value, "drop": original_drop, "a": a, "b": b}
                continue
            needle = correction.get("span", drop)
            offsets = [m.start() for m in re.finditer(re.escape(needle), value)] if needle else []
            position = correction.get("occurrence", 0)
            if len(offsets) == 1 or ("occurrence" in correction and position < len(offsets)):
                i = offsets[position]
                expected[name, obj.path_id] = dict(value=value, drop=drop, a=utf16_length(value[:i]), b=utf16_length(value[:i+len(needle)])-1, span=needle)
            else:
                unresolved.append(dict(file=name, pid=obj.path_id, label=t.get("_stateName", ""), original=original_value,
                                       originalDrop=original_drop, originalRange=[a,b], value=value, drop=drop, hits=len(offsets)))
    return expected, unresolved


def build(mode):
    words = catalog()
    groups = grouped_locations(words)
    only = ["resources.assets"] if mode == "spans" else FILES
    files = {name: UnityPy.load(str(DATA/name)).file for name in only}
    fix_path = ROOT / "translations/spans.json"
    corrections = json.loads(fix_path.read_text("utf-8")) if fix_path.is_file() else {}
    spans, unresolved = collect_spans(files, groups, corrections)
    (ROOT/"review").mkdir(exist_ok=True)
    dump("review/span-questions.json", unresolved)
    print("Profile drags resolved", len(spans), "need review", len(unresolved), flush=True)
    if mode == "spans" or unresolved:
        return not unresolved
    metrics = Counter()
    expected = []
    changed_files = set()
    glyphtext = set("".join(MARK.sub("", s) for s in words.values()))
    dynamic = ROOT/"translations/managed.json"
    if dynamic.is_file():
        for row in json.loads(dynamic.read_text("utf-8-sig")):
            glyphtext.update(row["zh"])
    cap = ROOT/"translations/captions.json"
    if cap.is_file():
        glyphtext.update(cap.read_text("utf-8-sig"))
    for name, objects in groups.items():
        f = files[name]
        for pid, entries in objects.items():
            obj = f.objects[pid]
            if obj.type.name == "TextAsset":
                asset = obj.read()
                if asset.m_Name == "Language":
                    metrics["editor template excluded"] += len(entries)
                    continue
                if asset.m_Name != "Language.en":
                    raise ValueError(("unexpected ResX", asset.m_Name))
                updated = localize_xml(asset.m_Script, entries)
                if updated != asset.m_Script:
                    asset.m_Script = updated
                    asset.save()
                    changed_files.add(name)
                expected.extend((name,pid,p,tr) for p,_,tr in entries)
                continue
            schema = node(script_id(obj))
            tree = obj.read_typetree(nodes=schema)
            mutated = False
            span = spans.get((name,pid))
            for path, original, zh in entries:
                if at(tree,path) != original:
                    raise ValueError(("original mismatch", name,pid,path))
                if span and path in (["_data","value","_text",1],["_data","DropTextLocalized","_text",1]):
                    zh = span["value" if path[1] == "value" else "drop"]
                expected.append((name,pid,path,zh))
                glyphtext.update(zh)
                if zh != original:
                    assign(tree,path,zh)
                    mutated = True
                    metrics["changed fields"] += 1
            if span:
                for path,key in ((["_data","DragTextStartIndex","_textIndex",1],"a"),(["_data","DragTextEndIndex","_textIndex",1],"b")):
                    if at(tree,path) != span[key]:
                        assign(tree,path,span[key])
                        mutated = True
                        metrics["changed endpoints"] += 1
                    expected.append((name,pid,path,span[key]))
            if mutated:
                obj.save_typetree(tree,nodes=schema)
                changed_files.add(name)
    fonts = add_fonts(files, glyphtext)
    changed_files.update(fonts["sourceFonts"])
    dump("review/font-coverage.json", fonts)
    OUT.mkdir(parents=True,exist_ok=True)
    for name in sorted(changed_files):
        raw = files[name].save()
        path = OUT/name
        path.write_bytes(raw)
        print("Written",name,len(raw),flush=True)
    dump("review/verify-fields.json",expected)
    dump("review/verify-spans.json",[dict(file=n,pid=pid,**v) for (n,pid),v in spans.items()])
    metrics.update({"checked paths":len(expected),"source slots":sum(len(v)for objs in groups.values() for v in objs.values())})
    dump("review/resource-metrics.json",dict(metrics))
    return True


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=("spans","build"))
    raise SystemExit(0 if build(parser.parse_args().mode) else 1)

