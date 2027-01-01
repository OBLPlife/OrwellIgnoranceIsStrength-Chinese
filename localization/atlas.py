"""Build TMP 1.x signed-distance glyph atlases with the locally installed Noto Sans SC."""
import copy
from pathlib import Path
import sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy.ndimage import distance_transform_edt
from fontTools.ttLib import TTFont
from game_text import node, script_id

FACE=Path("C:/Windows/Fonts/NotoSansSC-VF.ttf")
SIZE=40
SCALE=2
PAD=6

def raster(codepoints,weight):
    font=ImageFont.truetype(str(FACE),SIZE*SCALE)
    font.set_variation_by_axes([weight])
    atlas_size=2048 if len(codepoints)<1100 else 4096
    atlas=Image.new("L",(atlas_size,atlas_size))
    x=y=1
    rowheight=0
    glyphs=[]
    for code in sorted(codepoints):
        c=chr(code); left,top,right,bottom=font.getbbox(c,anchor="ls")
        tile=Image.new("L", (max(1,right-left)+PAD*SCALE*2,max(1,bottom-top)+PAD*SCALE*2))
        ImageDraw.Draw(tile).text((PAD*SCALE-left,PAD*SCALE-top),c,font=font,anchor="ls",fill=255)
        ink=tile.getbbox()
        if not ink:
            glyphs.append(dict(id=code,x=0.,y=0.,width=0.,height=0.,xOffset=0.,yOffset=0.,xAdvance=font.getlength(c)/SCALE,scale=1.))
            continue
        x0,y0,x1,y1=ink
        ink_mask=tile.crop(ink)
        w=(ink_mask.width+SCALE-1)//SCALE;h=(ink_mask.height+SCALE-1)//SCALE
        tile=Image.new("L",((w+2*PAD)*SCALE,(h+2*PAD)*SCALE))
        tile.paste(ink_mask,(PAD*SCALE,PAD*SCALE))
        mask=np.asarray(tile)>=128
        distance=distance_transform_edt(mask)-distance_transform_edt(~mask)
        sdf=np.clip(128+distance*127/(PAD*SCALE),0,255).astype(np.uint8)
        tile=Image.fromarray(sdf).resize((w+2*PAD,h+2*PAD),Image.Resampling.BOX)
        if x+tile.width+1>atlas_size:
            x=1;y+=rowheight+1;rowheight=0
        if y+tile.height+1>atlas_size:
            raise ValueError("Glyph atlas is full")
        atlas.paste(tile,(x,y))
        glyphs.append(dict(id=code,x=float(x+PAD),y=float(y+PAD),width=float(w),height=float(h),
                           xOffset=(left+x0-PAD*SCALE)/SCALE,yOffset=-(top+y0-PAD*SCALE)/SCALE,
                           xAdvance=font.getlength(c)/SCALE,scale=1.))
        x+=tile.width+1;rowheight=max(rowheight,tile.height)
    return atlas,glyphs

def hash_name(name):
    value=0
    for c in name:
        value=((value*33)^ord(c)) & 0xffffffff
    return value if value<2**31 else value-2**32

def add_clone(f, source, pid, data, schema=None):
    if pid in f.objects: raise ValueError("Font path collision")
    obj=copy.copy(source);obj.path_id=pid
    obj.save_typetree(data,nodes=schema);f.objects[pid]=obj
    return obj

def add_fonts(files, chars):
    target_name='sharedassets0.assets';f=files[target_name]
    with TTFont(FACE,fontNumber=0,lazy=True) as sf:
        cmap=sf.getBestCmap()
        missing=sorted({c for c in chars if ord(c)>126 and c not in '\u200b\ufeff\u200d\ufe0f\u2060' and ord(c) not in cmap})
        needed={ord(c) for c in chars if ord(c)>126 and ord(c) in cmap}
    if missing: print('Missing in the selected source typeface:',repr(''.join(missing)),flush=True)
    relevant={}
    for name,file in files.items():
        fonts=[obj for obj in file.objects.values() if obj.type.name=='MonoBehaviour' and script_id(obj)==467]
        if fonts: relevant[name]=fonts
    template=f.objects[19].read_typetree(nodes=node(467))
    texsrc=f.objects[template['atlas']['m_PathID']]
    matsrc=f.objects[template['material']['m_PathID']]
    pids=[]
    for idx,weight in enumerate((420,670)):
        base=max(f.objects)+1;pf,pt,pm=base,base+1,base+2
        name="Orwell Independent SC "+("Regular" if idx==0 else "Bold")
        im,glyphs=raster(needed,weight)
        t=texsrc.read_typetree(); t.update(m_Name=name+" Atlas",m_Width=im.width,m_Height=im.height,
                            m_CompleteImageSize=im.width*im.height,m_TextureFormat=1,m_MipCount=1)
        t['image data']=im.transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes()
        t['m_StreamData']={'offset':0,'size':0,'path':''}
        add_clone(f,texsrc,pt,t)
        m=matsrc.read_typetree();m['m_Name']=name+' Material';sp=m['m_SavedProperties']
        for key,param in sp['m_TexEnvs']:
            if key=='_MainTex':param['m_Texture']={'m_FileID':0,'m_PathID':pt}
        floats={'_TextureWidth':float(im.width),'_TextureHeight':float(im.height),'_GradientScale':float(PAD+1)}
        sp['m_Floats']=[(key,floats.get(key,value)) for key,value in sp['m_Floats']]
        add_clone(f,matsrc,pm,m)
        d=copy.deepcopy(template);d.update(m_Name=name,hashCode=hash_name(name),materialHashCode=hash_name(m['m_Name']),m_glyphInfoList=glyphs)
        d['atlas']={'m_FileID':0,'m_PathID':pt};d['material']={'m_FileID':0,'m_PathID':pm}
        d['m_fontInfo'].update(Name=name,PointSize=float(SIZE),Scale=1.,CharacterCount=len(glyphs),Padding=float(PAD),
                        Ascender=37.,CapHeight=30.,Descender=-6.,LineHeight=46.,AtlasWidth=float(im.width),AtlasHeight=float(im.height))
        d['m_kerningInfo']['kerningPairs']=[];d['fallbackFontAssets']=[]
        add_clone(f,f.objects[19],pf,d,node(467));pids.append(pf)
    for name,fonts in relevant.items():
        file=files[name]
        which=0 if name==target_name else next(i+1 for i,ext in enumerate(file.externals) if ext.path==target_name)
        for ob in fonts:
            d=ob.read_typetree(nodes=node(467))
            idx=int(any(x in d["m_Name"].lower() for x in ("bold","black","heavy","semibold")))
            d['fallbackFontAssets'].insert(0,{'m_FileID':which,'m_PathID':pids[idx]})
            ob.save_typetree(d,nodes=node(467))
    return {'family':str(FACE),'characters':len(needed),'missing':missing,'fontAssets':pids,
            'sourceFonts':{n:len(v) for n,v in relevant.items()}}
