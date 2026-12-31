#!/usr/bin/env python3
"""README 的職業合照 docs/images/professions.webp，直接用遊戲的立繪、角色圖集與字型排。新增職業時在 JOBS 補一筆。"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent.parent
JOBS = [
    ("talisman_adept", "符師", "催符", "一口氣引爆自己的爆竹"),
    ("formation_master", "陣師", "聚運陣", "吸來氣運，拖慢旁人"),
    ("fortune_teller", "算命師", "避劫", "算準時機擋下一次爆炸"),
    ("commoner", "凡人", "翻滾", "滾得快，爆竹也多一個"),
    ("shadow_puppeteer", "皮影師", "分影", "放出真假難辨的分身"),
    ("night_watchman", "更夫", "倒更", "回到三秒前站的地方"),
    ("gu_witch", "蠱師", "埋蠱", "埋下蠱罐，踩破就慢"),
    ("carpenter", "木匠", "動土", "立牆、搭台、拆平台"),
]
CELL, ZOOM, COLUMNS, W, H, GAP = 48, 2, 4, 336, 256, 12
TALL = 96  # 立繪一格的大小，與 Art.Standing 相同
PAPER, FRAME, INK, RED = "#e6dcc4", "#d3c6a5", "#2a2632", "#b5342b"
CHEER = [2, 3, 4, 5, 6]  # 圖集第 7 列的勝利動作，與 Art.cs 的 Pose.Victory 相同


def font(size: int) -> ImageFont.FreeTypeFont:
    return ImageFont.truetype(ROOT / "assets/fonts/fusion_pixel_12px_zh_tw.ttf", size)


def main() -> None:
    rows = -(-len(JOBS) // COLUMNS)
    base = Image.new("RGB", (COLUMNS * (W + GAP) + GAP, rows * (H + GAP) + GAP), INK)
    draw = ImageDraw.Draw(base)
    draw.fontmode = "1"
    spots = []
    portraits = Image.open(ROOT / "assets/characters/portraits.png").convert("RGBA")
    for i, (skin, name, skill, line) in enumerate(JOBS):
        x, y = GAP + i % COLUMNS * (W + GAP), GAP + i // COLUMNS * (H + GAP)
        draw.rectangle((x, y, x + W - 1, y + H - 1), fill=PAPER)
        draw.rectangle((x + 12, y + 12, x + 203, y + 203), fill=FRAME)
        big = portraits.crop((i * TALL, 0, (i + 1) * TALL, TALL)).resize((TALL * 2, TALL * 2), Image.Resampling.NEAREST)
        base.paste(big, (x + 12, y + 12), big)
        draw.text((x + 216, y + 24), name, INK, font(36))
        draw.text((x + 216, y + 76), skill, RED, font(24))
        draw.text((x + 14, y + 216), line, INK, font(24))
        spots.append((Image.open(ROOT / f"assets/characters/{skin}.png").convert("RGBA"), (x + 216, y + 128)))
    frames = []
    for step in range(len(CHEER)):
        frame = base.copy()
        for sheet, at in spots:
            left, top = CHEER[step] * CELL + 8, 6 * CELL + 4
            body = sheet.crop((left, top, left + 32, top + 36)).resize((32 * ZOOM, 36 * ZOOM), Image.Resampling.NEAREST)
            frame.paste(body, at, body)
        frames.append(frame)
    out = ROOT / "docs/images/professions.webp"
    frames[0].save(out, save_all=True, append_images=frames[1:], duration=160, loop=0, lossless=True)
    print(out, base.size, out.stat().st_size)


if __name__ == "__main__":
    main()
