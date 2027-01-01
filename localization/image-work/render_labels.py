"""Recreate localized lettering from the player's original decoded textures."""
from functools import lru_cache
from pathlib import Path
import os

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy import ndimage


@lru_cache(None)
def font_at(family, weight, size):
    fonts = Path(os.environ.get("ORWELL_CJK_FONTS", "C:/Windows/Fonts"))
    name = {"sans": "NotoSansSC-VF.ttf", "serif": "NotoSerifSC-VF.ttf"}[family]
    font = ImageFont.truetype(str(fonts / name), size)
    font.set_variation_by_axes([weight])
    return font


def lettering(im, text, center, max_width, height, ink, family="sans", weight=500, angle=0):
    font = font_at(family, weight, height * 4)
    bounds = font.getbbox(text)
    mask = Image.new("L", (bounds[2] - bounds[0], bounds[3] - bounds[1]))
    ImageDraw.Draw(mask).text((-bounds[0], -bounds[1]), text, fill=255, font=font)
    ratio = min(max_width / mask.width, height / mask.height)
    mask = mask.resize((round(mask.width * ratio), round(mask.height * ratio)), Image.Resampling.LANCZOS)
    if angle:
        mask = mask.rotate(angle, resample=Image.Resampling.BICUBIC, expand=True)
    glyph = Image.new("RGBA", mask.size, ink)
    glyph.putalpha(mask)
    im.alpha_composite(glyph, (round(center[0] - mask.width / 2), round(center[1] - mask.height / 2)))


def clear_ink(im, box, predicate, *, radius=1, polygon=None):
    """Fill old letter pixels from the adjacent texture, preserving untouched paper and artwork."""
    layer = np.array(im.crop(box))
    mask = predicate(layer.astype(np.int16))
    if polygon:
        stencil = Image.new("L", (layer.shape[1], layer.shape[0]))
        ImageDraw.Draw(stencil).polygon([(x - box[0], y - box[1]) for x, y in polygon], fill=255)
        mask &= np.asarray(stencil) > 0
    if not mask.any():
        raise ValueError(f"No source letters match area {box}")
    if radius:
        mask = ndimage.binary_dilation(mask, structure=np.ones((3, 3), dtype=bool), iterations=radius)
    if mask.all():
        raise ValueError(f"No source background in area {box}")
    distance, nearest = ndimage.distance_transform_edt(mask, return_indices=True)
    values = layer.astype(np.float32)
    values[mask] = values[tuple(nearest)][mask]
    pad = np.pad(values, ((1, 1), (1, 1), (0, 0)), mode="edge")
    row, col = np.where(mask)
    row, col = row+1, col+1
    for _ in range(min(220, max(24, round(distance.max()**2 * 1.6)))):
        pad[row, col] = (pad[row-1, col] + pad[row+1, col] + pad[row, col-1] + pad[row, col+1]) * .25
    layer[mask] = np.rint(pad[row, col]).astype("u1")
    im.paste(Image.fromarray(layer), box[:2])


def flat_label(im, box, background, text, center, width, height, ink, family="sans", weight=500):
    im.paste(background, box)
    lettering(im, text, center, width, height, ink, family, weight)


def document(im, key):
    is_army = key == "cover-calvary"
    is_secret = key != "cover-ignorance"
    marking = "秘密 / NOFORGN" if is_secret else "绝密 // SI // ORCON // NOFORN"
    for y in (25, 665):
        clear_ink(im, (130, y - 11, 419, y + 12), lambda p: p[:, :, 1] < 192, radius=4)
        lettering(im, marking, (274, y), 310, 13, (54, 54, 50))
    clear_ink(im, (132, 348, 416, 452), lambda p: p[:, :, 1] < 191, radius=5)
    if is_army:
        lettering(im, "军事报告", (274, 375), 246, 24, "#181817")
        lettering(im, "国邦陆军", (274, 404), 234, 21, "#181817")
    else:
        lettering(im, "国邦安全情报局", (274, 399), 266, 25, "#181817")
    clear_ink(im, (183, 505, 365, 600), lambda p: p[:, :, 1] < 192, radius=4)
    titles = {"cover-ignorance": ("无知", "10.2.6", "3.2.7"),
              "cover-calvary": ("髑髅地", "2.1.0", "2.0.0"),
              "cover-flying-dog": ("飞犬", "5.1.2", "1.0.0")}
    title, version, rev = titles[key]
    lettering(im, title, (274, 529), 200, 23, "#171715")
    lettering(im, f"版本 {version}", (274, 559), 210, 14, "#181817")
    lettering(im, f"修订 {rev}", (274, 581), 210, 14, "#181817")


def watergate_banner(im):
    # Recover the fractured capsule between the two words, including the small fragments.
    # Percentages follow the two differently sized exports of the same artwork.
    w, h = im.size
    original = im.copy()
    left, top = 0.341, 0.14
    silhouette = [(left, .32), (.344, .25), (.352, top), (.364, top), (.378, .19),
                  (.405, .42), (.437, .18), (.451, top), (.463, .15), (.471, .26),
                  (.470, .35), (.464, .42), (.457, .52), (.435, .63), (.431, .66),
                  (.430, .78), (.382, .78), (.379, .64), (.357, .48), (.343, .37)]
    stencil = Image.new("L", im.size)
    ImageDraw.Draw(stencil).polygon([(round(x*w), round(y*h)) for x, y in silhouette], fill=255)
    background = im.getpixel((round(.2*w), round(.22*h)))
    im.paste(background, (round(.04*w), round(.12*h), round(.96*w), round(.81*h)))
    im.paste(original, (0, 0), stencil)
    color = "#ea79a7" if w > 900 else "#ef3983"
    lettering(im, "沃特盖特", (.207*w, .52*h), round(.26*w), round(.38*h), color, weight=350)
    lettering(im, "制药", (.62*w, .52*h), round(.24*w), round(.38*h), color, weight=350)


def render(key, source):
    im = source.convert("RGBA")
    if key.startswith("cover-"):
        document(im, key)
    elif key == "show-conflict":
        flat_label(im, (10, 4, 298, 46), "#000000", "查看冲突", (154, 25), 248, 32, "#f0eb5a", weight=400)
    elif key == "connection-ended":
        # The dotted line animates into the status. Keep it and preserve the status's left alignment.
        im.paste((255, 255, 255, 0), (164, 31, 419, 66))
        lettering(im, "通话已结束。", (244, 50), 158, 23, "white", weight=680)
    elif key.startswith("timelines-"):
        schemes = {
            "timelines-web": ((48, 43, 395, 132), (222, 86), 325, 73),
            "timelines-bookmark": ((40, 39, 221, 90), (130, 65), 157, 39),
            "timelines-graph": ((134, 62, 353, 119), (242, 94), 209, 45)}
        box, center, width, height = schemes[key]
        flat_label(im, box, im.getpixel(box[:2]), "时光线", center, width, height, "#fefcee", weight=780)
    elif key.startswith("party-"):
        large = key == "party-web"
        box = (34, 311, 331, 377) if large else (27, 201, 233, 248)
        center = (183, 347) if large else (130, 226)
        flat_label(im, box, "white", "执政党", center, 242 if large else 172, 43 if large else 31,
                   "#1f5c95", "serif", 620)
    elif key.startswith("parges-army-"):
        large = key == "parges-army-web"
        box = (103, 246, 549, 314) if large else (52, 147, 208, 166)
        center = (325, 280) if large else (130, 156)
        flat_label(im, box, im.getpixel(box[:2]), "帕尔盖斯陆军", center, 400 if large else 146,
                   45 if large else 16, "#18261c", weight=760)
    elif key == "singular-web":
        original = np.array(im)
        components, _ = ndimage.label(original[:, :, 3] > 12)
        edge = np.flatnonzero(components[:, 0])
        if not len(edge):
            raise ValueError("Missing left edge of Singular emblem")
        symbol = components == components[edge[0], 0]
        if symbol.sum() < 6000 or symbol.sum() > 12000:
            raise ValueError("Singular emblem changed")
        keep = ndimage.binary_dilation(symbol, iterations=2)
        original[:, :, 3][~keep] = 0
        im = Image.fromarray(original)
        lettering(im, "独秀", (403, 132), 328, 133, "#eb6d85", "serif", 540, 5)
    elif key == "raban-wallpaper":
        # The red geometric print is mirrored vertically. Its empty lower half supplies the
        # original pattern behind the masthead without touching the fist or the black rivets.
        reflected = im.transpose(Image.Transpose.FLIP_TOP_BOTTOM)
        for box in [(195, 161, 835, 222), (278, 222, 744, 260)]:
            sample = np.asarray(im.crop(box))
            letters = ndimage.binary_dilation(sample[:, :, 1] > 60, iterations=3)
            stencil = Image.fromarray(letters.astype("u1") * 255)
            im.paste(reflected.crop(box), box[:2], stencil)
        lettering(im, "人民之声", (512, 193), 600, 57, "#fcf5e9", "serif", 850)
        lettering(im, "把该说的话大声说出来", (512, 244), 450, 24, "#e5d3bf", "serif", 540)
    elif key.startswith("opinion-"):
        web = key == "opinion-web"
        box = (14, 31, 502, 97) if web else (482, 260, 947, 325)
        center = (258, 61) if web else (715, 290)
        flat_label(im, box, im.getpixel(box[:2]), "国邦评论", center, 380 if web else 358,
                   51 if web else 45, "#575756", weight=650)
    elif key.startswith("watergate-banner-"):
        watergate_banner(im)
    elif key == "watergate-bookmark":
        clear_ink(im, (30, 155, 234, 228), lambda p: p[:, :, 0] - p[:, :, 1] > 9, radius=1)
        lettering(im, "沃特盖特制药", (130, 191), 195, 28, "#da7099", weight=450)
    elif key == "school-bookmark":
        for box, title, center, height in [((69, 32, 197, 71), "普拉瓦", (130, 52), 26),
                                           ((58, 198, 204, 232), "中学", (130, 214), 22)]:
            clear_ink(im, box, lambda p: p[:, :, 0] < 150, radius=3)
            lettering(im, title, center, 155, height, "#08534f", "serif", 750)
    elif key == "immigration-bookmark":
        for box, title, center in [((3, 4, 257, 41), "国邦移民", (130, 23)),
                                   ((6, 219, 254, 255), "数据库", (130, 238))]:
            flat_label(im, box, im.getpixel(box[:2]), title, center, 200, 28, "white", "serif", 720)
    elif key == "prava-bookmark":
        clear_ink(im, (22, 208, 240, 250), lambda p: p[:, :, 0] < 150, radius=3)
        lettering(im, "普拉瓦市", (130, 230), 184, 25, "#152e43", "serif", 690)
    elif key == "soteria-bookmark":
        flat_label(im, (2, 190, 258, 251), "white", "开放索特里亚", (130, 219), 227, 29,
                   "#ed6084", weight=400)
    elif key == "save-parges-bookmark":
        # A two-tier poster banner gives the longer Chinese place name its own line.
        d = ImageDraw.Draw(im)
        d.rectangle((0, 155, 259, 199), fill="#842a33")
        d.polygon([(0, 155), (82, 155), (15, 200), (0, 200)], fill="#993039")
        d.polygon([(200, 155), (259, 155), (259, 200), (227, 200)], fill="#722834")
        d.rectangle((0, 200, 259, 259), fill="#af292d")
        d.polygon([(0, 200), (35, 200), (73, 259), (0, 259)], fill="#c13235")
        d.polygon([(206, 200), (259, 233), (259, 259), (235, 259)], fill="#a12429")
        lettering(im, "拯救", (130, 178), 154, 33, "white", "serif", 800)
        lettering(im, "帕尔盖斯", (130, 223), 208, 34, "white", "serif", 800)
    elif key == "case-map":
        for box, loc, center, height, cut in [
                ((52, 111, 283, 240), "国邦", (171, 177), 51, 114),
                ((357, 255, 589, 322), "帕尔盖斯", (475, 290), 46, 116),
                ((87, 304, 161, 322), "邦顿", (123, 313), 14, 126),
                ((466, 395, 541, 416), "特里弗利斯", (504, 405), 13, 126)]:
            clear_ink(im, box, lambda p: p[:, :, 0] < cut, radius=4 if height > 16 else 1)
            lettering(im, loc, center, box[2] - box[0] - 6, height, "#3e3736", weight=760)
    elif key == "award-ilya":
        # Only the first metal-plate line changes. The two lines with the account handle and year stay intact.
        polygon = [(208,591), (411,544), (417,569), (214,616)]
        clear_ink(im, (200, 536, 425, 624), lambda p: p[:,:,:3].min(axis=2)>88, polygon=polygon)
        lettering(im, "《血之手》玩家俱乐部奖", (312, 581), 199, 17, "#fff9ef", "serif", 750, 13)
    elif key == "rally-blabber":
        sign = [(0, 41), (206, 26), (211, 58), (0, 78)]
        clear_ink(im, (0, 16, 215, 80), lambda p: p[:,:,:3].max(axis=2)<134, polygon=sign, radius=2)
        lettering(im, "拯救帕尔盖斯！", (105, 51), 197, 25, "#151312", "serif", 880, 6)
    elif key == "rally-socialite":
        clear_ink(im, (164, 122, 332, 227), lambda p: p[:,:,:3].min(axis=2)>125, radius=3)
        lettering(im, "我们就是", (246, 145), 158, 25, "#fff9ea", "serif", 800)
        lettering(im, "人民之声", (246, 192), 168, 41, "#fff9ea", "serif", 880)
        sign = [(409,261), (484,251), (486,267), (412,276)]
        clear_ink(im, (405, 247, 490, 279), lambda p: p[:,:,:3].max(axis=2)<132, polygon=sign)
        lettering(im, "拯救帕尔盖斯！", (450, 264), 71, 10, "#1a1716", "serif", 800, 7)
    else:
        raise KeyError(key)
    return im
