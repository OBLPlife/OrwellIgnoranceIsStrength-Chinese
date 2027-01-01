"""Read Orwell's Unity 5.6 English assets with its own shipped type metadata."""
from collections import Counter, defaultdict
from functools import cache
from pathlib import Path
import json
import re
import struct
import sys
import xml.etree.ElementTree as ET

import UnityPy
from UnityPy.helpers.TypeTreeGenerator import TypeTreeGenerator
from UnityPy.helpers.TypeTreeNode import TypeTreeNode

ROOT = Path(__file__).resolve().parent
DATA = ROOT / "steam-original/Ignorance_Data"
FILES = [f"level{i}" for i in range(5)] + ["resources.assets"] + [f"sharedassets{i}.assets" for i in range(5)]
IGNORE_CLASSES = {"TMP_FontAsset","TMP_StyleSheet","TMP_SpriteAsset","Image","RawImage","RectTransform",
                  "FlowStateConnection","EmptyState","AtClockTimeState","Selectable","Button","Scrollbar","Toggle",
                  "HorizontalLayoutGroup","VerticalLayoutGroup","GridLayoutGroup","ScrollRect","TMP_SubMeshUI",
                  "ChunkFlashAnimation","GraphicRaycaster","LayoutElement","ImageAsset"}

def dump(name, value):
    (ROOT / name).write_text(json.dumps(value, ensure_ascii=False, indent=1), encoding="utf-8")

def load(name):
    return json.loads((ROOT / name).read_text(encoding="utf-8-sig"))

@cache
def scripts():
    f=UnityPy.load(str(DATA/"globalgamemanagers.assets")).file
    return {o.path_id:o.read() for o in f.objects.values() if o.type.name=="MonoScript"}

@cache
def generator():
    g=TypeTreeGenerator("5.6.3f1")
    g.load_local_dll_folder(str(DATA/"Managed"))
    return g

@cache
def node(script_id):
    s=scripts()[script_id]
    cls=".".join(filter(None,(s.m_Namespace,s.m_ClassName)))
    source=generator().get_nodes(s.m_AssemblyName,cls)
    items=[dict(m_Level=x.m_Level,m_Type=x.m_Type,m_Name=x.m_Name,m_MetaFlag=x.m_MetaFlag) for x in source]
    for i,x in enumerate(items[:-3]):
        # The Mono type generator represents string[] as string containing another string array.
        if x["m_Type"]=="string" and items[i+3]["m_Name"]=="data" and items[i+3]["m_Type"]=="string":
            x["m_Type"]="vector"
    return TypeTreeNode.from_list(items)

def fields(d,p=()):
    if isinstance(d,str):
        if d.strip():
            yield p,d
    elif isinstance(d,dict):
        for k,v in d.items():
            if k not in {"m_Name","_stateName","m_OnCullStateChanged","m_Script","m_GameObject"}:
                yield from fields(v,(*p,k))
    elif isinstance(d,list):
        for i,v in enumerate(d):
            yield from fields(v,(*p,i))

def script_id(o):
    return struct.unpack_from("<q",o.get_raw_data(),20)[0]

def at(d,path):
    for k in path:
        d=d[k]
    return d

def index():
    samples=defaultdict(list); counts=Counter(); failed=Counter(); rows=[]
    for name in FILES:
        f=UnityPy.load(str(DATA/name)).file
        go={o.path_id:o.read().m_Name for o in f.objects.values() if o.type.name=="GameObject"}
        trans={}; owner={}
        for o in f.objects.values():
            if o.type.name in {"Transform","RectTransform"}:
                t=o.read();tgo=t.m_GameObject.path_id
                owner[tgo]=o.path_id; trans[o.path_id]=(tgo,t.m_Father.path_id)
        def hierarchy(gid):
            t=owner.get(gid,0); trail=[]
            while t in trans and len(trail)<45:
                gid,t=trans[t];trail.append(go.get(gid,"?"))
            return "/".join(reversed(trail))
        for o in f.objects.values():
            if o.type.name=="TextAsset":
                a=o.read()
                if a.m_Name in {"Language.en","Language"}:
                    for x in ET.fromstring(a.m_Script).findall("data"):
                        v=x.findtext("value")
                        if v:
                            rows.append([name,o.path_id,"ResX",["resx",x.attrib["name"]],v,a.m_Name+" "+x.attrib["name"]])
                continue
            if o.type.name!="MonoBehaviour":
                continue
            sid=script_id(o)
            if sid not in scripts():
                continue
            cl=scripts()[sid].m_ClassName
            if cl in IGNORE_CLASSES:
                continue
            try:
                tree=o.read_typetree(nodes=node(sid))
            except Exception as err:
                failed[(name,cl,str(err)[:70])]+=1;continue
            ctx=hierarchy(tree["m_GameObject"]["m_PathID"]) or tree.get("_stateName","")
            speaker=tree.get("_speaker") or tree.get("_speakerId") or tree.get("_personId") or ""
            if cl in {"NewCommentaryLineState","NewChatMessageState"}:
                parent=tree.get("_parentChatState") or tree.get("_parentCommentaryState")
                if parent and parent["m_PathID"] in f.objects:
                    pobj=f.objects[parent["m_PathID"]]
                    par=pobj.read_typetree(nodes=node(script_id(pobj)))
                    ctx=par.get("_stateName",ctx)
            ctx=" | ".join(str(x) for x in (speaker,ctx) if x)
            for p,v in fields(tree):
                key=cl+"."+ ".".join("*" if isinstance(k,int) else k for k in p)
                counts[key]+=1
                if len(samples[key])<4 and v[:150] not in samples[key]:
                    samples[key].append(v[:150])
                rows.append([name,o.path_id,cl,list(p),v,ctx])
        print(name,len(rows),flush=True)
    dump("raw-english.json",rows)
    dump("field-inventory.json",[{ "key":k,"n":counts[k],"examples":samples[k]} for k in sorted(counts)])
    dump("read-errors.json",[[*k,v] for k,v in failed.items()])

if __name__=="__main__":
    index()
