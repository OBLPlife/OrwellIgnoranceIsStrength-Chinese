"""Independently reopen the saved Unity objects, XML and font tables."""
import re
from collections import Counter, defaultdict
from pathlib import Path
from xml.etree import ElementTree as ET
import UnityPy
from game_text import DATA, FILES, ROOT, at, dump, load, node, script_id, scripts


def verify(data):
    counts = Counter()
    expected = defaultdict(lambda: defaultdict(list))
    for name, pid, keys, value in load("review/verify-fields.json"):
        expected[name][pid].append((keys,value))
    font = load("review/font-coverage.json")
    cjk = set()
    for values in expected.values():
        for fields in values.values():
            for _, value in fields:
                if isinstance(value, str):
                    cjk.update(ord(c) for c in value if "\u3400" <= c <= "\u9fff")
    spans = {(r["file"],r["pid"]):r for r in load("review/verify-spans.json")}
    font_source = "sharedassets0.assets"
    found_fonts = []
    for name in FILES:
        disk = data/name
        file = UnityPy.load(str(disk if disk.is_file() else DATA/name)).file
        for pid, fields in expected[name].items():
            obj = file.objects[pid]
            if obj.type.name == "TextAsset":
                xml = ET.fromstring(obj.read().m_Script)
                tree = {"resx":{tag.get("name"):tag.findtext("value") for tag in xml.findall("data")}}
            else:
                tree = obj.read_typetree(nodes=node(script_id(obj)))
            for keys, value in fields:
                actual = at(tree,keys)
                if actual != value:
                    raise ValueError((name,pid,keys,str(value)[:100],str(actual)[:100]))
                counts["fields"] += 1
                if isinstance(actual,str):
                    if re.search("⟦[0-9]+⟧", actual):
                        raise ValueError(("unresolved editor marker", name,pid,keys))
                    counts["interactive link tags"] += actual.lower().count("<link=")
            s = spans.get((name,pid))
            if s:
                src = tree["_data"]
                encoded = src["value"]["_text"][1].encode("utf-16-le")
                i = src["DragTextStartIndex"]["_textIndex"][1]
                j = src["DragTextEndIndex"]["_textIndex"][1]
                selected = encoded[2*i:2*(j+1)].decode("utf-16-le")
                if selected != s["span"] or min(i,j) < 0 or j < i:
                    raise ValueError(("incorrect interactive range",pid))
                counts["ranges"] += 1
        if name == font_source:
            for pid in font["fontAssets"]:
                d = file.objects[pid].read_typetree(nodes=node(467))
                table = {g["id"]:g for g in d["m_glyphInfoList"]}
                tex = file.objects[d["atlas"]["m_PathID"]].read_typetree()
                material = file.objects[d["material"]["m_PathID"]].read_typetree()
                tex_ref = dict(material["m_SavedProperties"]["m_TexEnvs"])["_MainTex"]["m_Texture"]
                if tex_ref != d["atlas"] or not cjk.issubset(table):
                    raise ValueError("The fallback table or material is incomplete")
                w,h = tex["m_Width"],tex["m_Height"]
                raw = tex["image data"]
                if len(raw)!=w*h or tex["m_TextureFormat"]!=1:
                    raise ValueError("Unexpected Alpha8 font dimensions")
                for code in cjk:
                    g = table[code]
                    x,y,gw,gh = (int(g[k]) for k in ("x","y","width","height"))
                    if not (gw and gh and 0<=x<x+gw<=w and 0<=y<y+gh<=h):
                        raise ValueError(("glyph rectangle",code))
                    if not any(max(raw[(h-1-row)*w+x:(h-1-row)*w+x+gw])>=128 for row in range(y,y+gh)):
                        raise ValueError(("blank glyph",code))
                found_fonts.append(d["m_Name"])
        for obj in file.objects.values():
            if name not in font["sourceFonts"] or obj.type.name!="MonoBehaviour" or script_id(obj)!=467:
                continue
            if name==font_source and obj.path_id in font["fontAssets"]:
                continue
            d=obj.read_typetree(nodes=node(467))
            ref=d["fallbackFontAssets"][0]
            ext=name if not ref["m_FileID"] else file.externals[ref["m_FileID"]-1].path
            if ext!=font_source or ref["m_PathID"] not in font["fontAssets"]:
                raise ValueError(("incorrect fallback",name,obj.path_id,ref))
            counts["original fonts with fallback"]+=1
    if counts["ranges"]!=len(spans) or len(found_fonts)!=2:
        raise ValueError(counts)
    result=dict(counts, uniqueHan=len(cjk), checkedFonts=found_fonts)
    dump("review/readback.json",result)
    print(result)

if __name__ == "__main__":
    import sys
    verify(Path(sys.argv[1]) if len(sys.argv)>1 else ROOT/"staging/Ignorance_Data")

