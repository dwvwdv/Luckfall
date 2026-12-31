"""從 tools/icon_art.png（256x256 的滿版畫面）做出遊戲、網頁與安卓的圖示。"""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).parent.parent
INK = "#1d1b22"
LEFT, TOP, SIDE = 27, 3, 212  # 圖示取用的範圍
ANDROID, SEEN = 432, 288  # 安卓規定的大小；手機露出中間 288 像素，再依機種裁成圓形或圓角
ROOM = 232  # 裁成圓形會少掉四角，安卓取大一點的範圍


def rounded(size, inset, radius):
    mask = Image.new("L", (size * 4, size * 4))
    ImageDraw.Draw(mask).rounded_rectangle((inset * 4, inset * 4, (size - inset) * 4 - 1, (size - inset) * 4 - 1), radius * 4, fill=255)
    return mask.resize((size, size), Image.BOX)


def scaled(image, size):
    """放大非整數倍：先整數放大再縮，像素邊緣才不會糊掉也不會粗細不一。"""
    return image.resize((image.width * 6, image.height * 6), Image.NEAREST).resize((size, size), Image.BOX)


art = Image.open(ROOT / "tools/icon_art.png").convert("RGBA")
icon = Image.new("RGBA", (256, 256))
icon.paste(INK, (0, 0), rounded(256, 0, 52))
icon.paste(scaled(art.crop((LEFT, TOP, LEFT + SIDE, TOP + SIDE)), 256), (0, 0), rounded(256, 6, 46))
icon.save(ROOT / "assets/icon.png")
icon.save(ROOT / "backend/site/icon.png")

# 整張畫面放在背景層，原圖以外用最邊的顏色延伸；前景層留空，手機晃動圖示時才不會錯開
room = ROOM * ANDROID // SEEN
x0, y0 = LEFT + (SIDE - room) // 2, TOP + (SIDE - room) // 2
back = Image.new("RGBA", (room, room))
back.putdata([art.getpixel((min(max(x0 + x, 0), art.width - 1), min(max(y0 + y, 0), art.height - 1)))
              for y in range(room) for x in range(room)])
scaled(back, ANDROID).save(ROOT / "assets/android/icon_back.png")
Image.new("RGBA", (ANDROID, ANDROID)).save(ROOT / "assets/android/icon_front.png")
