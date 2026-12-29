"""從 tools/icon_art.png（64x64 的爆竹怪抱元寶，透明底）做出遊戲、網頁與安卓的圖示。"""
import math
from pathlib import Path
from PIL import Image, ImageColor, ImageFilter

ROOT = Path(__file__).parent.parent
RED, ORANGE, INK, PAPER = "#d8342b", "#ef5a35", "#1d1b22", "#fff3d6"
ANDROID, CELL = 432, 4  # 安卓規定的大小；手機露出中間 288 像素，一格 4 像素最有份量，裁成圓形時只切到火花的尖端


def rays(size, center, scale=1):
    """紅橘相間的放射底。"""
    image = Image.new("RGBA", (size, size), RED)
    for y in range(size):
        for x in range(size):
            turn = math.atan2(y + 0.5 - center[1], x + 0.5 - center[0]) / math.tau * 16 + 0.25
            if math.floor(turn) % 2 == 0:
                image.putpixel((x, y), ImageColor.getcolor(ORANGE, "RGBA"))
    return image.resize((size * scale,) * 2, Image.NEAREST)


def rounded(size, inset, radius):
    mask = Image.new("L", (size, size))
    for y in range(size):
        for x in range(size):
            dx = max(inset + radius - x - 0.5, x + 0.5 - (size - inset - radius), 0)
            dy = max(inset + radius - y - 0.5, y + 0.5 - (size - inset - radius), 0)
            if dx * dx + dy * dy <= radius * radius:
                mask.putpixel((x, y), 255)
    return mask


art = Image.open(ROOT / "tools/icon_art.png").convert("RGBA")
solid = art.getchannel("A").point(lambda a: 255 if a > 127 else 0)
hero = Image.new("RGBA", art.size)
hero.paste(PAPER, (0, 0), solid.filter(ImageFilter.MaxFilter(3)))  # 紙白外框，縮小後黑色身體才不會糊進底色
hero.paste(art, (0, 0), solid)

icon = Image.new("RGBA", (64, 64))
icon.paste(INK, (0, 0), rounded(64, 0, 13))
icon.paste(rays(64, (32, 34)), (0, 0), rounded(64, 3, 10))
icon.alpha_composite(hero)
icon = icon.resize((256, 256), Image.NEAREST)
icon.save(ROOT / "assets/icon.png")
icon.save(ROOT / "backend/site/icon.png")

front = Image.new("RGBA", (ANDROID, ANDROID))
front.paste(hero.resize((64 * CELL,) * 2, Image.NEAREST), ((ANDROID - 64 * CELL) // 2,) * 2)
front.save(ROOT / "assets/android/icon_front.png")
rays(ANDROID // CELL, (54, 56), CELL).save(ROOT / "assets/android/icon_back.png")
