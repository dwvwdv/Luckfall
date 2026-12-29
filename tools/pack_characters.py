#!/usr/bin/env python3
"""把 PixelLab 的動作長條圖組進角色圖集。

用法：python3 tools/pack_characters.py 來源資料夾
來源放 <角色>/<動作>.png，每格 48x48 橫排、透明底、未調色的原圖。
沒提供的動作保留圖集裡現有的那一列。每一列都會重新對齊腳底，重跑結果不變。
名家裝放在 <角色>_master，第一次要把動作一起給，顏色會併成少數幾種，衣服才列得完、染得了；之後補的動作跟著那幾種顏色。
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageEnhance

CELL, COLUMNS, FOOT_ROW = 48, 9, 37  # FOOT_ROW 要等於 Art.FootY - 1
ROWS = ["idle", "run", "jump", "hurt", "throw", "cast", "victory", "rest", "swim", "salute", "laugh", "beg", "phew", "point"]
LATER = ("rest", "swim", "salute", "laugh", "beg", "phew", "point")  # 後來補畫的，顏色要跟著原本的走
SKINS = ["talisman_adept", "formation_master", "fortune_teller", "commoner", "shadow_puppeteer",
         "night_watchman", "gu_witch", "carpenter"]
ATLAS = Path(__file__).resolve().parent.parent / "assets/characters"


def grade(strip):
    """原圖偏灰，加飽和與亮度才壓得過水墨背景。"""
    alpha = strip.getchannel("A").point(lambda a: 255 if a >= 128 else 0)
    rgb = ImageEnhance.Brightness(ImageEnhance.Color(strip.convert("RGB")).enhance(1.45)).enhance(1.12)
    rgb.putalpha(alpha)
    return rgb


def settle(art, atlas):
    """顏色換成圖集裡最接近的。後來補畫的動作才不會深淺不同，衣服也才換得了色。"""
    known = np.unique(atlas[atlas[..., 3] > 0][:, :3], axis=0).astype(int)
    solid = art[..., 3] > 0
    if len(known) == 0:
        return
    seen, at = np.unique(art[solid][:, :3], axis=0, return_inverse=True)
    nearest = [known[(((known - c) * (3, 4, 2)) ** 2).sum(axis=1).argmin()] for c in seen.astype(int)]
    art[solid, :3] = np.array(nearest, np.uint8)[at.reshape(-1)]


def simplify(atlas, colors=40):
    """整張併成少數幾種顏色。"""
    solid = atlas[..., 3] > 0
    strip = Image.fromarray(atlas[solid][:, :3].reshape(1, -1, 3))
    atlas[solid, :3] = np.array(strip.quantize(colors, Image.Quantize.MAXCOVERAGE, dither=Image.Dither.NONE).convert("RGB"))[0]


def drop_specks(cell, smallest=5):
    """清掉和身體不相連的零星雜點。"""
    solid = cell[..., 3] > 0
    seen = np.zeros_like(solid)
    for start in zip(*np.nonzero(solid)):
        if seen[start]:
            continue
        seen[start], group, stack = True, [], [start]
        while stack:
            y, x = stack.pop()
            group.append((y, x))
            for ny in range(max(y - 1, 0), min(y + 2, CELL)):
                for nx in range(max(x - 1, 0), min(x + 2, CELL)):
                    if solid[ny, nx] and not seen[ny, nx]:
                        seen[ny, nx] = True
                        stack.append((ny, nx))
        if len(group) < smallest:
            for at in group:
                cell[at] = 0


def align(row):
    """整列一起平移，讓踩地的那幾格腳底落在 FOOT_ROW。"""
    lines = np.nonzero(row[..., 3].any(axis=1))[0]
    shift = FOOT_ROW - lines.max()
    if lines.min() + shift < 0:
        raise SystemExit("對齊後頭頂會超出格子")
    return np.roll(row, shift, axis=0)


def main(source):
    for skin in SKINS + [f"{s}_master" for s in SKINS]:
        path = ATLAS / f"{skin}.png"
        atlas = np.zeros((CELL * len(ROWS), CELL * COLUMNS, 4), np.uint8)
        fresh = not path.exists()
        if not fresh:
            old = np.array(Image.open(path).convert("RGBA"))
            atlas[: min(len(old), len(atlas))] = old[: len(atlas)]
        for i, name in enumerate(ROWS):
            row = atlas[i * CELL : (i + 1) * CELL]
            strip = source / skin / f"{name}.png"
            if strip.exists():
                art = np.array(grade(Image.open(strip).convert("RGBA")))
                if name in LATER and not (fresh and skin.endswith("_master")):
                    settle(art, atlas[: i * CELL])
                row[:] = 0
                row[:, : art.shape[1]] = art
            for x in range(0, row.shape[1], CELL):
                drop_specks(row[:, x : x + CELL])
            if row[..., 3].any():
                row[:] = align(row)
        atlas[atlas[..., 3] == 0] = 0
        if fresh and skin.endswith("_master"):
            simplify(atlas)
        Image.fromarray(atlas).save(path)


if __name__ == "__main__":
    main(Path(sys.argv[1]))
