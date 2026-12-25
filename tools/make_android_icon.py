"""從 assets/icon.png 做出安卓的圖示：前景是紙白圓片與元寶，背景是整片朱紅，外形由手機自己裁。"""
from pathlib import Path
from PIL import Image

ASSETS = Path(__file__).parent.parent / "assets"
SIZE, CELL = 432, 11  # 安卓規定的大小；中央 264 像素一定不會被裁掉，剛好放 24 格
small = Image.open(ASSETS / "icon.png").convert("RGBA").resize((32, 32), Image.NEAREST)
red = small.getpixel((3, 16))
disc = small.crop((4, 4, 28, 28))
disc.putdata([(0, 0, 0, 0) if p == red else p for p in disc.get_flattened_data()])
front = Image.new("RGBA", (SIZE, SIZE))
front.paste(disc.resize((24 * CELL, 24 * CELL), Image.NEAREST), ((SIZE - 24 * CELL) // 2,) * 2)
front.save(ASSETS / "android/icon_front.png")
Image.new("RGBA", (SIZE, SIZE), red).save(ASSETS / "android/icon_back.png")
