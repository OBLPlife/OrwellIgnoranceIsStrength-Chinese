"""Supplementary lettering for advertising, film posters and the quoted blog page."""
from pathlib import Path
import sys
import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from render_labels import clear_ink, lettering, flat_label, font_at


def left(im, text, x, y, width, height, ink, family="sans", weight=500):
    bounds = font_at(family, weight, height * 4).getbbox(text)
    full_w = bounds[2] - bounds[0]
    full_h = bounds[3] - bounds[1]
    glyph_width = min(width, height * full_w / full_h)
    lettering(im, text, (x + glyph_width/2, y), width, height, ink, family, weight)


def vertical_fill(im, box):
    x0, y0, x1, y1 = box
    upper = np.array(im.crop((x0, y0-1, x1, y0)), dtype=float)
    lower = np.array(im.crop((x0, y1, x1, y1+1)), dtype=float)
    mix = np.linspace(0, 1, y1-y0+2, dtype=float)[1:-1,None,None]
    im.paste(Image.fromarray(np.rint(upper*(1-mix) + lower*mix).astype("u1")), (x0, y0))


def movie(im):
    # The article wraps the poster in a wide image. Its left-hand artwork is a scaled export
    # of the full 862x1024 Timelines poster. Never draw into the extra right-hand column.
    sx, sy = ((1., 1.) if im.size == (862,1024) else (670/862, 797/1024))
    def box(bounds):
        return tuple(round(v * (sx if i % 2 == 0 else sy)) for i,v in enumerate(bounds))
    def label(content, pos, width, height, family, weight):
        lettering(im, content, (round(pos[0]*sx), round(pos[1]*sy)), round(width*sx),
                  round(height*sy), "#19191a", family, weight)
    # The poster is drawn with flat polygons, and its black type has a light antialiasing
    # fringe. Fill the ink from flat neighbouring polygons rather than blurring the hair,
    # which is considerably lighter than the strokes of the title.
    for bounds in [(91,43,763,116), (238,135,624,208), (139,859,725,920),
                   (146,928,728,967), (283,967,590,1004)]:
        area = box(bounds)
        pixels = np.array(im.crop(area))
        tone = np.mean(pixels[:,:,:3], axis=2)
        strokes = pixels[:,:,:3].max(axis=2) < 47
        replace = ndimage.binary_dilation(strokes, structure=np.ones((3,3)), iterations=5)
        variation = ndimage.maximum_filter(tone, size=5) - ndimage.minimum_filter(tone, size=5)
        clean = (~replace) & (variation < 6)
        if not strokes.any() or not clean.any():
            raise ValueError("Film poster no longer matches the expected flat artwork")
        nearest = ndimage.distance_transform_edt(~clean, return_distances=False, return_indices=True)
        pixels[replace] = pixels[tuple(nearest)][replace]
        im.paste(Image.fromarray(pixels), area[:2])
    label("一百道灰影", (430,119), 723, 84, "serif", 560)
    label("2018年情人节", (431,891), 616, 44, "sans", 700)
    label("编剧、导演　Sumishii Aran", (431,948), 614, 26, "sans", 550)
    label("Rhubarb Productions 出品", (431,985), 566, 23, "sans", 510)


def thought(im, complete):
    # The two real captures crop at different heights and preserve different tint layers.
    dy = 83 if complete else 0
    if complete:
        vertical_fill(im, (345,29,1016,74))
        lettering(im, "思想是自由的！", (688,51), 612, 42, "#252323", weight=370)
    clear_ink(im, (309,124+dy,950,255+dy), lambda p: p[:,:,:3].max(axis=2)<150, radius=3)
    clear_ink(im, (811,247+dy,975,283+dy), lambda p: p[:,:,:3].max(axis=2)<154, radius=2)
    left(im, "“自由若有意义，那便是人们有权", 320, 167+dy, 619, 27, "#453e33", "serif", 470)
    left(im, "把别人不愿听的话说出来。”", 320, 215+dy, 619, 27, "#453e33", "serif", 470)
    lettering(im, "——乔治·奥威尔", (872,266+dy), 189, 18, "#51483e", "serif", 500)
    vertical_fill(im, (39,331+dy,980,438+dy))
    # Strokes in the original masthead form an open wire mesh. Add the same type of
    # lattice inside the Chinese characters so the newspaper keeps its visual identity.
    mask = Image.new("L", (360,109))
    font = font_at("sans", 830, 108)
    glyph = font.getmask("思潮")
    glyph_im = Image.frombytes("L", glyph.size, bytes(glyph))
    glyph_im.thumbnail((350,101), Image.Resampling.LANCZOS)
    mask.paste(glyph_im, ((mask.width-glyph_im.width)//2,(mask.height-glyph_im.height)//2))
    from PIL import ImageFilter
    edge = np.asarray(mask, dtype=np.int16) - np.asarray(mask.filter(ImageFilter.MinFilter(3)), dtype=np.int16)
    yy, xx = np.indices((109,360))
    lines = (xx%10==0) | ((xx+yy)%14==0) | ((xx-yy)%13==0)
    opacity = np.maximum(np.maximum(edge,0), np.where(lines,np.asarray(mask)*.92,0)).astype("u1")
    ink = Image.new("RGBA", mask.size, "#534b44")
    ink.putalpha(Image.fromarray(opacity))
    im.alpha_composite(ink, (332,328+dy))
    low_dy = 81 if complete else 0
    low_y = 477+low_dy
    im.paste(im.getpixel((860,low_y)), (245,low_y,860,min(654+low_dy,im.height-4)))
    left(im, "总览", 252, 500+low_dy, 460, 30, "#cdd9dd", weight=680)
    left(im, "欢迎来到“思潮”博客。请选择下方文章。", 252, 570+low_dy, 668, 22, "#d2dfe3", weight=570)
    left(im, "第20篇　自由并不自由！", 252, 637+low_dy, 610, 21, "#d2dee3", weight=430)
    if complete:
        im.paste(im.getpixel((876,743)), (245,735,850,758))
        left(im, "第19篇　失控（已归档）", 252, 748, 610, 19, "#d2dee3", weight=430)


def render(key, source):
    im = source.convert("RGBA")
    if key.startswith("film-"):
        movie(im)
    elif key.startswith("thought-"):
        thought(im, key == "thought-headlines")
    elif key == "advert-rhosen":
        clear_ink(im, (48,250,246,318), lambda p: p[:,:,0]<149, radius=2)
        lettering(im, "罗森科技", (146,286), 197, 38, "#152d31", weight=400)
        clear_ink(im, (8,913,285,1014), lambda p: p[:,:,:3].min(axis=2)>160, radius=3)
        lettering(im, "从一比特开始，", (146,947), 265, 28, "#edf7ee", weight=510)
        lettering(im, "让愿景成真。", (146,990), 265, 30, "#edf7ee", weight=510)
    elif key == "advert-university":
        flat_label(im, (22,127,137,179), im.getpixel((23,139)), "斯特利根", (79,141),
                   105, 19, "#f8f5ed", "serif", 640)
        lettering(im, "大学", (79,166), 103, 19, "#f8f5ed", "serif", 640)
        flat_label(im, (9,217,285,267), im.getpixel((10,229)), "与未来同窗。", (146,245),
                   258, 31, "#344d74", weight=640)
    elif key == "advert-bank":
        flat_label(im, (70,18,290,83), "white", "第一", (173,52), 181, 53, "#367d94", weight=870)
        flat_label(im, (4,88,290,129), "white", "国民银行", (146,105), 268, 35, "#135671", weight=700)
        flat_label(im, (13,189,284,298), im.getpixel((19,195)), "把安心", (146,223),
                   248, 35, "#07526a", weight=570)
        lettering(im, "存进保险柜。", (146,273), 262, 34, "#07526a", weight=570)
    elif key == "advert-singular":
        clear_ink(im, (20,37,276,207), lambda p: p[:,:,:3].min(axis=2)>189, radius=3)
        lettering(im, "今天，", (146,82), 247, 46, "white", weight=700)
        lettering(im, "正适合心动。", (146,150), 263, 44, "white", weight=700)
        # The white heart and S are the wordmark. Keep both on the original salmon footer.
        orig = im.copy()
        im.paste(im.getpixel((8,957)), (29,929,265,1021))
        bounds = (34,931,103,1003)
        im.paste(orig.crop(bounds), bounds[:2])
        lettering(im, "独秀", (170,975), 135, 48, "white", "serif", 540, 4)
    elif key.startswith("gym-"):
        headline = key == "gym-headlines"
        bx, by = (-7,22) if headline else (0,0)
        def region(bounds):
            return tuple(v + (bx if idx%2==0 else by) for idx,v in enumerate(bounds))
        clear_ink(im, region((557,176,788,271)),
                  lambda p: (p[:,:,0]-p[:,:,1] > 42) & (p[:,:,0] > 118), radius=2)
        lettering(im, "全新开业", (671+bx,228+by), 228, 38, "#ae432d", weight=560)
        px, py = (-10,26) if headline else (0,0)
        bottom = 536 if headline else 491
        poster = [(508+px,357+py),(624+px,350+py),(622+px,bottom),(505+px,bottom)]
        ImageDraw.Draw(im).polygon(poster, fill="#211d1b")
        lettering(im, "懂训练，", (563+px,393+py), 100, 28, "#fff0d5", weight=850, angle=3)
        lettering(im, "找 GYM！", (564+px,447+py), 103, 27, "#fff0d5", weight=850, angle=3)
    else:
        raise KeyError(key)
    return im
