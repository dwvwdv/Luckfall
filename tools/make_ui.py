"""產生 assets/ui 的介面圖：紙牌、按鈕、焦點框、技能圖示、金冠、滑鼠指標與標題。需要 Pillow。

用法：python3 tools/make_ui.py [Yuji Boku 字型.ttf]
標題字用 Yuji Boku（SIL OFL 1.1，https://github.com/Kinutafontfactory/Yuji）轉成點陣；省略字型時只重做其他圖。
圖都以 1x 繪製再放大兩倍，和遊戲畫面的像素大小一致。
"""
import math
import random
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent.parent / "assets"
OUT = ROOT / "ui"
PAPER, SHADE, INK, SOFT = "#e6dcc3", "#cfc2a3", "#1d1b22", "#4a4650"
RED, RED_DARK, RED_LIGHT = "#b8382c", "#7f2620", "#d4604a"
JADE, JADE_LIGHT, GOLD, GOLD_DARK = "#2f8574", "#55a895", "#e0a030", "#97671d"
CLEAR = (0, 0, 0, 0)


def rgba(c):
    return tuple(int(c[i:i + 2], 16) for i in (1, 3, 5)) + (255,)


def save(im, name):
    im.resize((im.width * 2, im.height * 2), Image.Resampling.NEAREST).save(OUT / f"{name}.png")


def frame(name, fill, border, light, dark, inner=None):
    """24x24 九宮格：缺角外框、上緣亮下緣暗，inner 是內側細線的顏色。"""
    im = Image.new("RGBA", (24, 24), CLEAR)
    d = ImageDraw.Draw(im)
    d.rectangle((0, 0, 23, 23), fill=fill, outline=border)
    d.line((1, 1, 22, 1), fill=light)
    d.line((1, 22, 22, 22), fill=dark)
    if inner:
        d.rectangle((3, 3, 20, 20), outline=inner)
    for sx, sy in ((0, 0), (1, 0), (0, 1), (1, 1)):
        def put(x, y, c):
            im.putpixel((23 - x if sx else x, 23 - y if sy else y), c)
        # 角落向內缺兩格，像傳統牌匾
        for x, y in ((0, 0), (1, 0), (0, 1)):
            put(x, y, CLEAR)
        for x, y in ((2, 0), (0, 2), (2, 1), (1, 2), (1, 1)):
            put(x, y, rgba(border))
        if inner:
            for x, y in ((3, 3), (4, 3), (3, 4)):
                put(x, y, rgba(fill))
            put(4, 4, rgba(inner))
    save(im, name)


def focus():
    """手把焦點：畫在按鈕外圍的金框，四角加厚。中央透明。"""
    im = Image.new("RGBA", (28, 28), CLEAR)
    d = ImageDraw.Draw(im)
    d.rectangle((0, 0, 27, 27), outline=INK)
    d.rectangle((1, 1, 26, 26), outline=GOLD)
    d.rectangle((2, 2, 25, 25), outline=GOLD)
    d.rectangle((3, 3, 24, 24), outline=INK)
    for sx in (0, 1):
        for sy in (0, 1):
            for x, y in ((3, 3), (4, 3), (5, 3), (3, 4), (3, 5)):
                im.putpixel((27 - x if sx else x, 27 - y if sy else y), rgba(GOLD))
            im.putpixel((27 if sx else 0, 27 if sy else 0), CLEAR)
    save(im, "focus")


def outlined(im):
    """替不透明像素外圍補一圈墨線。"""
    src = im.copy()
    for y in range(im.height):
        for x in range(im.width):
            near = any(0 <= x + a < im.width and 0 <= y + b < im.height and src.getpixel((x + a, y + b))[3]
                       for a, b in ((1, 0), (-1, 0), (0, 1), (0, -1)))
            if near and not src.getpixel((x, y))[3]:
                im.putpixel((x, y), rgba(INK))
    return im


def skills():
    """八個 24x24 技能圖示，順序同 Profession：符紙、八卦、護盾、旋風、分身、倒轉的月、蠱罐、木牆與鎚子。"""
    sheet = Image.new("RGBA", (192, 24), CLEAR)

    talisman = Image.new("RGBA", (24, 24), CLEAR)
    d = ImageDraw.Draw(talisman)
    d.rectangle((6, 1, 17, 22), fill="#f0d890")
    d.line((17, 2, 17, 22), fill=GOLD)
    d.rectangle((6, 1, 17, 3), fill=RED)
    for line in (((8, 6), (15, 6)), ((12, 5), (12, 9)), ((9, 9), (14, 9)), ((14, 9), (9, 13)), ((9, 13), (14, 13)),
                 ((14, 13), (9, 17)), ((9, 17), (15, 17)), ((12, 17), (12, 20))):
        d.line(line, fill=RED)
    d.polygon(((15, 22), (14, 18), (17, 13), (18, 17), (20, 15), (21, 19), (19, 22)), fill=RED)
    d.polygon(((16, 22), (17, 18), (19, 19), (19, 22)), fill=GOLD)

    bagua = Image.new("RGBA", (24, 24), CLEAR)
    d = ImageDraw.Draw(bagua)
    d.polygon(((7, 1), (16, 1), (22, 7), (22, 16), (16, 22), (7, 22), (1, 16), (1, 7)), fill=JADE, outline=GOLD)
    for x, y, dx, dy in ((10, 3, 1, 0), (10, 20, 1, 0), (3, 10, 0, 1), (20, 10, 0, 1)):
        d.line((x, y, x + dx * 3, y + dy * 3), fill=PAPER)
    for x, y, s in ((5, 6, -1), (17, 5, 1), (5, 17, 1), (17, 18, -1)):
        d.line((x, y, x + 1, y + s), fill=PAPER)
    d.ellipse((6, 6, 17, 17), fill=PAPER, outline=INK)
    d.chord((6, 6, 17, 17), -90, 90, fill=INK)
    d.rectangle((10, 7, 13, 11), fill=PAPER)
    d.rectangle((10, 12, 13, 16), fill=INK)
    d.rectangle((11, 9, 12, 10), fill=INK)
    d.rectangle((11, 13, 12, 14), fill=PAPER)

    ward = Image.new("RGBA", (24, 24), CLEAR)
    d = ImageDraw.Draw(ward)
    d.polygon(((3, 4), (11, 1), (12, 1), (20, 4), (20, 12), (17, 18), (12, 22), (11, 22), (6, 18), (3, 12)), fill=GOLD)
    d.polygon(((5, 6), (11, 3), (12, 3), (18, 6), (18, 12), (15, 17), (12, 20), (11, 20), (8, 17), (5, 12)), fill=JADE)
    d.polygon(((5, 6), (11, 3), (11, 20), (8, 17), (5, 12)), fill=JADE_LIGHT)
    d.polygon(((11, 6), (12, 6), (16, 11), (12, 16), (11, 16), (7, 11)), fill=PAPER)
    d.rectangle((10, 10, 13, 12), fill=GOLD)

    roll = Image.new("RGBA", (24, 24), CLEAR)
    for i in range(700):
        t = i / 700
        angle, r, size = t * math.tau * 1.6, 1.5 + t * 8, .6 + t * 1.2
        x, y = 11.5 + math.cos(angle) * r, 11.5 + math.sin(angle) * r
        for px in range(24):
            for py in range(24):
                if (px - x) ** 2 + (py - y) ** 2 <= size * size:
                    roll.putpixel((px, py), rgba("#f0c860" if (px - 11.5) ** 2 + (py - 11.5) ** 2 < r * r else GOLD))

    # 前面一個實的皮影人，後面錯開一個淡的
    shadow = Image.new("RGBA", (24, 24), CLEAR)
    d = ImageDraw.Draw(shadow)
    for x, y, robe, face, trim in ((7, 0, "#9298c8", "#c8c4d4", "#b4a890"), (0, 2, "#4d508f", PAPER, GOLD)):
        d.rectangle((x + 3, y + 1, x + 5, y + 3), fill=INK if x == 0 else SOFT)
        d.rectangle((x + 10, y + 1, x + 12, y + 3), fill=INK if x == 0 else SOFT)
        d.rectangle((x + 4, y + 2, x + 11, y + 8), fill=INK if x == 0 else SOFT)
        d.rectangle((x + 5, y + 5, x + 10, y + 9), fill=face)
        d.point(((x + 6, y + 7), (x + 9, y + 7)), fill=INK)
        d.polygon(((x + 5, y + 10), (x + 10, y + 10), (x + 14, y + 18), (x + 12, y + 20), (x + 3, y + 20), (x + 1, y + 18)), fill=robe)
        d.rectangle((x + 4, y + 13, x + 11, y + 14), fill=trim)

    # 一彎月，外圍繞著往回轉的箭頭
    rewind = Image.new("RGBA", (24, 24), CLEAR)
    d = ImageDraw.Draw(rewind)
    d.arc((1, 1, 22, 22), -60, 200, fill="#547aa3", width=3)
    d.polygon(((16, 0), (16, 8), (9, 4)), fill="#7fb0dc")
    d.ellipse((6, 7, 16, 17), fill="#f8dc78")
    d.ellipse((10, 5, 19, 14), fill=CLEAR)

    # 紅布封口的紫釉蠱罐，罐身一道綠紋，一隻蠱蟲從封口底下爬出來
    jar = Image.new("RGBA", (24, 24), CLEAR)
    d = ImageDraw.Draw(jar)
    d.ellipse((2, 6, 21, 23), fill="#6a2f7a")
    d.chord((4, 9, 11, 20), 110, 250, fill="#9a5cb0")
    d.chord((12, 7, 21, 22), -75, 75, fill="#451349")
    d.rectangle((8, 5, 15, 8), fill="#6a2f7a")
    d.rectangle((6, 1, 17, 4), fill=RED)
    d.rectangle((7, 1, 9, 2), fill="#e06a4c")
    d.rectangle((7, 5, 16, 5), fill=GOLD)
    for x in range(4, 20):
        d.point((x, 14 + (1 if (x // 2) % 2 else 0)), fill="#a8e060")
    d.rectangle((18, 6, 19, 7), fill="#7cc04c")
    d.point(((20, 5), (17, 8)), fill="#7cc04c")

    # 三塊木板立成的牆，前面斜著一把鎚子
    timber = Image.new("RGBA", (24, 24), CLEAR)
    d = ImageDraw.Draw(timber)
    for x, top in ((2, 4), (8, 2), (14, 5)):
        d.rectangle((x, top, x + 5, 22), fill="#c08048", outline="#7a4a28")
        d.line((x + 2, top + 3, x + 2, 19), fill="#a06838")
    d.rectangle((1, 9, 20, 11), fill="#e0a868", outline="#7a4a28")
    d.line((9, 21, 18, 12), fill=INK, width=4)
    d.line((9, 21, 18, 12), fill="#f0d890", width=2)
    d.polygon(((13, 8), (17, 5), (23, 12), (19, 15)), fill="#8d95a8", outline=INK)

    for i, icon in enumerate((talisman, bagua, ward, roll, shadow, rewind, jar, timber)):
        sheet.paste(outlined(icon), (i * 24, 0))
    save(sheet, "skills")


def crown():
    rows = ["......oo......", ".....oggo.....", "o.....gg.....o", "go...gggg...og", "ggo.gggggg.ogg",
            "gggggggggggggg", "gggrggrrggrggg", "gggggggggggggg", "dddddddddddddd"]
    colors = {"o": GOLD, "g": GOLD, "r": RED, "d": GOLD_DARK}
    im = Image.new("RGBA", (16, 11), CLEAR)
    for y, row in enumerate(rows):
        for x, c in enumerate(row):
            if c != ".":
                im.putpixel((x + 1, y + 1), rgba(colors[c]))
    save(outlined(im), "crown")


def title(font_path):
    """紅日乾筆圓、墨色大字、紙色描邊，加一枚印章。"""
    rnd = random.Random(7)
    w, h = 220, 122
    im = Image.new("RGBA", (w, h), CLEAR)
    # 紅日：水平筆觸，越靠右越乾
    cx, cy, r = 110, 58, 56
    for y in range(cy - r, cy + r + 1):
        half = int((r * r - (y - cy) ** 2) ** .5)
        left, right = cx - half - rnd.randint(0, 2), cx + half + rnd.randint(0, 4)
        dry = rnd.random()
        for x in range(left, right + 1):
            t = (x - left) / max(1, right - left)
            if t > .7 and dry < (t - .7) * 2.2 and (x // 5 + y) % 3:
                continue
            im.putpixel((x, y), rgba(RED if (y * 7 + x // 9) % 11 else "#c24836"))
    glyphs = Image.new("L", (w, h), 0)
    font = ImageFont.truetype(font_path, 104)
    d = ImageDraw.Draw(glyphs)
    d.fontmode = "1"
    d.text((6, -22), "奪", font=font, fill=255)
    d.text((108, -14), "運", font=font, fill=255)
    g = glyphs.load()
    for y in range(h):
        for x in range(w):
            if not g[x, y] and any(0 <= x + a < w and 0 <= y + b < h and g[x + a, y + b]
                                   for a in (-2, -1, 0, 1, 2) for b in (-2, -1, 0, 1, 2) if abs(a) + abs(b) < 4):
                im.putpixel((x, y), rgba(PAPER))
    for y in range(h):
        streak = rnd.random() < .12
        for x in range(w):
            if g[x, y]:
                im.putpixel((x, y), rgba("#34303a" if streak and x % 17 < 12 else INK))
    # 印章
    stamp = Image.new("RGBA", (30, 30), RED)
    s = ImageDraw.Draw(stamp)
    s.fontmode = "1"
    s.rectangle((1, 1, 28, 28), outline=PAPER)
    small = ImageFont.truetype(str(ROOT / "fonts/fusion_pixel_12px_zh_tw.ttf"), 12)
    for ch, at in zip("鴻運當頭", ((15, 2), (15, 14), (3, 2), (3, 14))):
        s.text(at, ch, font=small, fill=PAPER)
    for _ in range(16):
        stamp.putpixel((rnd.choice((0, 29, rnd.randint(0, 29))), rnd.randint(0, 29)), CLEAR)
    im.alpha_composite(stamp, (188, 90))
    save(im, "title")
    # 引擎載入時的開場畫面，照 16:9 等比放大到整個螢幕；深色底由 project.godot 填滿
    splash = Image.new("RGBA", (640, 360), rgba(INK))
    splash.alpha_composite(im, ((640 - im.width) // 2, (360 - im.height) // 2))
    splash.convert("RGB").save(ROOT / "splash.png", optimize=True)


def cursor():
    """滑鼠指標：朱砂箭頭鑲紙白邊，亮暗場景都看得見。尖端在 (0, 0)。"""
    im = Image.new("RGBA", (13, 18), CLEAR)
    shape = [1, 2, 3, 4, 5, 6, 7, 8, 9, 6, 6]
    body = {(x + 1, y + 1) for y, wide in enumerate(shape) for x in range(wide)}
    body -= {(1, 11), (2, 11), (3, 11), (3, 10), (1, 10 + 1)}
    body |= {(4, 11), (5, 11), (5, 12), (6, 12), (5, 13), (6, 13), (6, 14), (7, 14)}
    for x, y in body:
        edge = any((x + a, y + b) not in body for a, b in ((1, 0), (-1, 0), (0, 1), (0, -1)))
        im.putpixel((x, y), rgba(PAPER if edge else RED))
    save(outlined(im), "cursor")


OUT.mkdir(exist_ok=True)
frame("plate", PAPER, INK, "#f3ecd9", SHADE, SHADE)
frame("plate_dark", INK, INK, SOFT, "#121016", SOFT)
frame("button", "#2a2730", INK, "#5d5866", "#131117", None)
frame("button_hover", "#47424f", INK, "#7d7788", "#26232b", None)
frame("button_pressed", "#131117", INK, "#0c0b0f", "#2a2730", None)
frame("button_disabled", "#8d8777", "#6b6659", "#9b9584", "#7d7768", None)
frame("main", RED, INK, RED_LIGHT, RED_DARK, None)
frame("main_hover", "#cf4a3a", INK, "#ea8268", RED_DARK, None)
frame("main_pressed", RED_DARK, INK, "#5c1a16", RED, None)
frame("quiet", "#dccfb0", INK, "#efe5cb", "#b3a583", None)
frame("quiet_hover", "#f3ecd9", INK, "#ffffff", SHADE, None)
frame("quiet_pressed", "#b3a583", INK, "#8f8265", SHADE, None)
frame("inset", "#d3c6a6", SOFT, "#b3a583", "#efe5cb", None)
frame("card", "#dccfb0", INK, "#efe5cb", "#b3a583", "#b3a583")
frame("card_on", JADE, INK, JADE_LIGHT, "#1f5b50", GOLD)
focus()
crown()
cursor()
skills()
if len(sys.argv) > 1:
    title(sys.argv[1])
