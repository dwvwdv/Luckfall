"""產生 assets/fx 的像素特效圖格（需要 numpy 與 Pillow）。

用法：python3 tools/make_fx.py [輸出資料夾]
每張圖都是一列等寬的影格。白色的圖由遊戲以隊伍色著色。尺寸要和 client/Effects.cs 的常數一致。
"""
import math
import sys
from pathlib import Path

import numpy as np
from PIL import Image

OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).parent.parent / "assets/fx"
PAPER, SHADE, INK, SOFT = (0xF6, 0xEE, 0xD8), (0xCF, 0xC2, 0xA3), (0x1D, 0x1B, 0x22), (0x4A, 0x46, 0x50)
MIST, RED, DARK_RED = (0x7A, 0x74, 0x7A), (0xB8, 0x38, 0x2C), (0x7C, 0x22, 0x22)
ORANGE, GOLD, WHITE = (0xE0, 0x6A, 0x2C), (0xE8, 0xB0, 0x3C), (255, 255, 255)
JADE, MINT = (0x2F, 0x85, 0x74), (0x8F, 0xD0, 0xB8)


class Sheet:
    def __init__(self, width, height, frames):
        self.w, self.h = width, height
        self.px = np.zeros((height, width * frames, 4), np.uint8)
        y, x = np.mgrid[:height, :width]
        self.x, self.y = x - (width - 1) / 2, y - (height - 1) / 2
        self.r, self.a = np.hypot(self.x, self.y), np.arctan2(self.y, self.x)

    def put(self, frame, mask, color, alpha=255):
        self.px[:, frame * self.w:(frame + 1) * self.w][mask] = (*color, alpha)

    def frame(self, i):
        return self.px[:, i * self.w:(i + 1) * self.w]

    def save(self, name):
        OUT.mkdir(parents=True, exist_ok=True)
        Image.fromarray(self.px, "RGBA").save(OUT / f"{name}.png")


def art(rows, colors):
    """用文字畫小圖。"""
    px = np.zeros((len(rows), len(rows[0]), 4), np.uint8)
    for y, row in enumerate(rows):
        for x, ch in enumerate(row):
            if ch in colors:
                px[y, x] = (*colors[ch], 255)
    return px


def strip(name, frames):
    Image.fromarray(np.hstack(frames), "RGBA").save(OUT / f"{name}.png")


def blotch(shape, rng, cells):
    """0..1 的塊狀雜訊，讓煙邊緣像暈開的墨。"""
    grid = Image.fromarray((rng.random((cells, cells)) * 255).astype(np.uint8))
    return np.asarray(grid.resize((shape[1], shape[0]), Image.BICUBIC)) / 255


def blast():
    """爆炸：閃光、火球、白煙。外圈筆觸半徑 50，就是真實的爆炸半徑。"""
    rng = np.random.default_rng(7)
    s = Sheet(112, 112, 8)
    lobes = [(rng.uniform(0, math.tau), rng.uniform(.35, 1), rng.uniform(.7, 1.25)) for _ in range(20)]
    noise, fine = blotch(s.r.shape, rng, 14), blotch(s.r.shape, rng, 34)

    def cloud(reach, size, lift=0):
        d = np.full(s.r.shape, 9.0)
        for a, dist, k in lobes:
            dx, dy = s.x - math.cos(a) * dist * reach, s.y - math.sin(a) * dist * reach * .9 + lift
            d = np.minimum(d, np.hypot(dx, dy) / (size * k))
        return d + (noise - .5) * .35  # < 1 是煙的內部

    spikes = 1 + .45 * np.abs(np.cos(s.a * 4 + .4)) ** 3 + (noise - .5) * .3
    for limit, color in ((25, INK), (23, RED), (19, GOLD), (14, PAPER)):
        s.put(0, s.r < limit * spikes, color)
    for f, (reach, size, core) in enumerate([(26, 17, 1.0), (33, 16, .72)], 1):
        c = cloud(reach, size)
        body = s.r + (noise - .5) * 14
        for mask, color in (((c < 1) | (body < reach + 6), INK), ((c < .86) | (body < reach + 3), DARK_RED), ((c < .7) | (body < reach), RED),
                            (body < reach * 1.02 * core + 4, ORANGE), (body < reach * .8 * core + 2, GOLD), (body < reach * .5 * core, PAPER)):
            s.put(f, mask & (s.r < 49), color)
    # 煙：每團各自受光（左上亮、右下暗），向外滾開、上飄、縮小
    puffs = [(i * math.tau / 13 + rng.uniform(-.24, .24), rng.uniform(.72, 1.05), rng.uniform(.55, 1.3)) for i in range(13)]
    puffs += [(i * math.tau / 6 + .3, .45, rng.uniform(.9, 1.2)) for i in range(6)]
    for f, (reach, size, lift, alpha) in enumerate([(30, 14, 1, 255), (34, 13, 3, 245), (37, 11.5, 6, 215), (39, 9.5, 9, 170), (40, 7, 13, 115)], 3):
        body = np.zeros(s.r.shape, bool)
        for a, dist, k in sorted(puffs, key=lambda p: -p[1]):  # 內圈疊在外圈上
            # 內圈的煙先散，中間會空出來
            size_now = size * k * (1 if dist > .6 else max(0, 1.25 - (f - 3) * .3))
            if size_now < 4:
                continue
            dx, dy = s.x - math.cos(a) * dist * reach, s.y - math.sin(a) * dist * reach * .85 + lift
            # 越晚越扁、邊緣越碎，像被風拉開
            d = np.hypot(dx / (1 + (f - 3) * .12), dy * (1 + (f - 3) * .12)) / size_now + (fine - .5) * (.2 + (f - 3) * .22)
            light = d + (dx + dy) / size_now * .45
            inside = (d < 1) & (s.r < 54)
            body |= inside
            s.put(f, inside, MIST, alpha)
            s.put(f, inside & (light < 1.05), SHADE, alpha)
            s.put(f, inside & (light < .5), PAPER, alpha)
        near = np.pad(body, 1)
        rim = (near[:-2, 1:-1] | near[2:, 1:-1] | near[1:-1, :-2] | near[1:-1, 2:]) & ~body
        s.put(f, rim, SOFT, alpha)
        if f == 3:  # 火球最後的餘燼
            glow = s.r + (noise - .5) * 22
            for limit, color in ((21, RED), (17, ORANGE), (11, GOLD)):
                s.put(f, glow < limit, color)
    # 乾筆圓圈：越晚斷得越開
    wear = .5 + .5 * np.sin(s.a * 3 + 1) * np.cos(s.a * 7)
    for f, (thick, keep) in {1: (3, 1.1), 2: (3, 1.1), 3: (2, .95), 4: (2, .75), 5: (1, .55), 6: (1, .35)}.items():
        s.put(f, (np.abs(s.r - 50 + thick / 2) < thick / 2 + .1) & (wear < keep), RED)
    s.save("blast")


def reach_ring(name="reach", radius=50):
    """爆竹範圍圈（白色著色）：前兩格是行進虛線，第三格是快爆前的粗線。"""
    s = Sheet(radius * 2 + 2, radius * 2 + 2, 3)
    line = np.abs(s.r - radius + .4) < .55
    dash = (s.a / math.tau * radius * .64) % 1
    s.put(0, line & (dash < .5), WHITE)
    s.put(1, line & ((dash + .5) % 1 < .5), WHITE)
    s.put(2, np.abs(s.r - radius + 1) < 1.3, WHITE)
    s.save(name)


def zone():
    """聚運陣：八卦外圈（白色著色），半徑 84。卦象依先天八卦，內側是初爻。"""
    s = Sheet(170, 170, 1)
    s.put(0, (np.abs(s.r - 83) < 1.2) | (np.abs(s.r - 78) < .55) | (np.abs(s.r - 34) < .8), WHITE)
    trigrams = [0b000, 0b001, 0b101, 0b011, 0b111, 0b110, 0b010, 0b100]  # 坤震離兌乾巽坎艮，由下方起順時針
    for i, bits in enumerate(trigrams):
        ang = math.pi / 2 + i * math.tau / 8
        u, v = s.x * math.cos(ang) + s.y * math.sin(ang), -s.x * math.sin(ang) + s.y * math.cos(ang)
        for k in range(3):
            bar = (np.abs(u - 50 - k * 8) < 2.1) & (np.abs(v) < 12)
            if not bits >> k & 1:
                bar &= np.abs(v) > 2.6
            s.put(0, bar, WHITE)
        tick = ang + math.pi / 8
        s.put(0, (np.abs(-s.x * math.sin(tick) + s.y * math.cos(tick)) < .8) & (s.x * math.cos(tick) + s.y * math.sin(tick) > 38) & (s.r < 78), WHITE, 110)
    # 內部用稀疏網點上底，不遮住場景
    grid = (np.indices(s.r.shape).sum(0) % 4 == 0) & (np.indices(s.r.shape)[0] % 2 == 0)
    s.put(0, (s.r < 77) & grid & (s.frame(0)[..., 3] == 0), WHITE, 120)
    s.save("zone")


def taiji():
    """聚運陣中央旋轉的太極，十六格一圈。"""
    n, radius = 16, 20
    s = Sheet(44, 44, n)
    for f in range(n):
        t = f * math.tau / n
        x, y = s.x * math.cos(t) + s.y * math.sin(t), -s.x * math.sin(t) + s.y * math.cos(t)
        up, down = np.hypot(x, y + radius / 2), np.hypot(x, y - radius / 2)
        dark = ((x > 0) & (down > radius / 2)) | (up < radius / 2)
        dark = (dark & (up > 3)) | (down < 3)
        s.put(f, s.r < radius + 1.4, INK)
        s.put(f, s.r < radius, PAPER)
        s.put(f, (s.r < radius) & dark, INK)
    s.save("taiji")


def ward():
    """避劫護罩：前四格是流轉的光罩，後五格是擋下爆炸時碎開。"""
    s = Sheet(64, 64, 9)
    for f in range(4):
        spin = (s.a / math.tau * 3 + f / 4) % 1
        s.put(f, (s.r < 19) & (np.indices(s.r.shape).sum(0) % 2 == 0), JADE, 90)
        s.put(f, np.abs(s.r - 20) < 1.6, JADE)
        s.put(f, (np.abs(s.r - 20) < .8) & (spin < .6), MINT)
        s.put(f, (np.abs(s.r - 20) < 1.6) & (spin < .18), PAPER)
        s.put(f, (np.abs(s.r - 15) < .7) & (np.abs(s.a + 2.2) < .5), PAPER)
    rng = np.random.default_rng(3)
    cuts = np.sort(rng.uniform(-math.pi, math.pi, 13))
    shard = np.searchsorted(cuts, s.a) % 13
    speed = rng.uniform(.7, 1.3, 13)[shard]
    for f in range(5):
        r0 = 20 + f * 2.6 * speed
        gap = np.min(np.abs(s.a[..., None] - cuts), axis=-1) * s.r > f * 1.1
        thick = 2.6 - f * .5
        s.put(4 + f, (np.abs(s.r - r0) < thick) & gap & (s.r < 32), JADE)
        s.put(4 + f, (np.abs(s.r - r0) < thick - 1) & gap & (s.r < 32), PAPER if f < 2 else MINT)
        if f == 0:
            s.put(4, (s.r < 18) & (np.indices(s.r.shape).sum(0) % 2 == 0), PAPER, 200)
    s.save("ward")


def puff():
    """塵土與輕煙（白色著色），六格由濃到散。"""
    rng = np.random.default_rng(11)
    s = Sheet(16, 16, 6)
    fine = blotch(s.r.shape, rng, 8)
    for f, (size, spread, cut) in enumerate([(2.6, 1, 0), (3.4, 2, 0), (3.8, 3, .1), (3.6, 4, .3), (3, 4.6, .45), (2.2, 5, .55)]):
        d = np.minimum.reduce([np.hypot(s.x - ox * spread, s.y - oy * spread + f * .4) for ox, oy in ((-1, .3), (.9, .5), (.1, -.7))])
        s.put(f, (d < size) & (fine >= cut), (140, 140, 140))
        s.put(f, (d < size - 1.2) & (fine >= cut), WHITE)
    s.save("puff")


def pulse():
    """自然氣運將至與降臨的金色圓圈，六格向外擴散。"""
    s = Sheet(84, 84, 6)
    for f, r in enumerate((8, 16, 24, 31, 36, 40)):
        thick = 2.2 - f * .28
        s.put(f, np.abs(s.r - r) < thick + .8, INK, 150)
        s.put(f, np.abs(s.r - r) < thick, GOLD)
        s.put(f, (np.abs(s.r - r) < thick - .9) & (s.y < 0), PAPER)
    s.save("pulse")


def small():
    OUT.mkdir(parents=True, exist_ok=True)
    c = {"k": INK, "r": RED, "g": GOLD, "p": PAPER, "o": ORANGE, "w": WHITE, "s": SHADE}
    # 符紙：正面、側轉、薄邊、側轉
    strip("talisman", [art(rows, c) for rows in (
        ["kkkkkkkkk", "kgggggggk", "kgrrrrrgk", "kggrgrggk", "kgrrrrrgk", "kgggrgggk", "kggrrrggk", "kgrgrgrgk", "kgggrgggk", "kggrgrggk", "kgrgggrgk", "kgggggggk", "kkkkkkkkk"],
        [".kkkkkk..", ".kggggk..", ".kgrrrgk.", ".kggrggk.", ".kgrrrgk.", ".kggrggk.", ".kgrrggk.", ".kgrgrgk.", ".kggrggk.", ".kgrgrgk.", ".kggggk..", ".kggggk..", ".kkkkkk.."],
        ["...kkk...", "...kgk...", "...kgk...", "...krk...", "...kgk...", "...krk...", "...kgk...", "...krk...", "...kgk...", "...krk...", "...kgk...", "...kgk...", "...kkk..."],
        ["..kkkkkk.", "..kggggk.", ".kgrrrgk.", ".kggrggk.", ".kgrrrgk.", ".kggrggk.", ".kggrrgk.", ".kgrgrgk.", ".kggrggk.", ".kgrgrgk.", "..kggggk.", "..kggggk.", "..kkkkkk."],
    )])
    # 引信火花
    strip("spark", [art(rows, c) for rows in (
        ["...o...", ".g.g.g.", "..gpg..", "ogpppgo", "..gpg..", ".g.g.g.", "...o..."],
        ["o.....o", ".g.g.g.", "..ppp..", "..pppg.", ".gppp..", ".g...g.", "o..o..."],
        [".......", "..ogo..", ".ogpgo.", "..gppg.", ".ogpgo.", "..o.o..", "......."],
    )])
    strip("star", [art(rows, c) for rows in (
        ["...k...", "..kgk..", ".kgpgk.", "kgpppgk", ".kgpgk.", "..kgk..", "...k..."],
        [".......", "...k...", "..kgk..", ".kgpgk.", "..kgk..", "...k...", "......."],
    )])
    strip("crown", [art([
        "........k........", ".kk....kgk....kk.", "kggk...kpk...kggk", "kgpk..kgpgk..kgpk", ".kgkkkgpggkkkggk.",
        ".kgpgggpgggggggk.", ".kgpggggrggggggk.", ".kgpgggrrrgggggk.", ".kgpggggrggggggk.", ".koooooooooooook.", ".kkkkkkkkkkkkkkk."], c)])
    # 腳下色圈（白色著色，深色邊讓它在任何地面都看得到）
    s = Sheet(24, 10, 1)
    e = np.hypot(s.x / 11.5, s.y / 4.6)
    s.put(0, (e < 1.02) & (e > .5), INK, 170)
    s.put(0, (e < .92) & (e > .62), WHITE)
    s.save("foot")
    # 畫面外指標的底盤
    s = Sheet(31, 31, 1)
    s.put(0, s.r < 15.4, INK)
    s.put(0, s.r < 13.4, PAPER)
    s.put(0, (s.r < 13.4) & (s.r > 11.6) & (s.y > 0), SHADE)
    s.save("badge")


def tricks():
    """福袋與三種特殊爆竹的圖示，每格 16x16；沖天炮朝上，由遊戲轉向。"""
    c = {"k": (0, 0, 0), "r": (0xE0, 0x18, 0x18), "R": (0x9C, 0x10, 0x18), "g": (0xF0, 0xC0, 0x30), "o": (0xC8, 0x7C, 0x18), "p": (0xF8, 0xF0, 0xD8), "s": (0x80, 0x60, 0x20)}
    strip("tricks", [art(rows, c) for rows in (
        ["................", "....kkk..kkk....", "...krrRkkrrRk...", "...krrrRRrrRk...", "....krrrrrRk....", "....kggggggk....", "...kkoooooogk...", "..krrkkkkkkogk..",
         ".krrrrrrrrrkkRk.", ".krrrrggggrrrRk.", ".krrrgrrrrgrrRk.", ".krrrgrggrgrrRk.", ".krrrrggggrrRRk.", ".kRrrrrrrrrRRRk.", "..kRRRRRRRRRRk..", "...kkkkkkkkkk..."],
        ["........kk......", ".......kgsk.....", ".......ksk......", "...kkkkkskkkk...", "..kggggggggook..", ".krrrrrrrrrrRRk.", ".krprrrrrrrrRRk.", ".krprrggggrrRRk.",
         ".krprrgrrgrrRRk.", ".krrrrgrrgrrRRk.", ".krrrrggggrrRRk.", ".krrrrrrrrrrRRk.", ".krrrrrrrrrrRRk.", "..kggggggggook..", "...kkkkkkkkkk...", "................"],
        [".......kk.......", "......kggk......", ".....kggook.....", "....kkkkkkkk....", ".....krrRRk.....", ".....kprRRk.....", ".....kprRRk.....", ".....kggook.....",
         ".....krrRRk.....", "....kkrrRRkk....", "...kgkrrRRkok...", "...kgkrrRRkok...", "...kkkggookkk...", ".....kkkkkk.....", "......kpsk......", ".......kk......."],
        ["......kkkk......", ".....kgssgk.....", "..kkkkskkskkkk..", ".kggokskkskggok.", ".krrRkskkskrrRk.", ".kprRkkkkkkprRk.", ".kprRkggokkprRk.", ".krrRkrrRkkrrRk.",
         ".kggokprRkkggok.", "..kkkkprRkkkkk..", ".....krrRk......", ".....krrRk......", ".....kggok......", "......kkk.......", "................", "................"],
    )])


def flourish():
    """戴著稱號的人，爆竹炸出來的花樣。順序同 client/Flourish.cs，不能像氣運、爆竹或福袋，免得以為撿得到。"""
    c = {"k": INK, "r": (0xC8, 0x34, 0x2C), "g": (0xF0, 0xC0, 0x30), "o": (0xE8, 0x7A, 0x24), "p": (0xF8, 0xF0, 0xD8), "f": (0xF0, 0x8C, 0xA8), "F": (0xD0, 0x50, 0x78),
         "l": (0x7C, 0xC0, 0x4C), "L": (0x3C, 0x84, 0x3C), "b": (0x5C, 0xA8, 0xD8), "B": (0xB4, 0xDC, 0xF0), "v": (0xA0, 0x78, 0xD0), "V": (0xD8, 0xC0, 0xF4), "y": (0xF4, 0xDC, 0x78), "s": (0xB8, 0x88, 0x40), "n": MIST}
    strip("flourish", [art(rows, c) for rows in (
        # 牡丹、四葉草、火星、風車、雲、錦鯉
        ["...kkk...", ".kkfffkk.", "kffFfFffk", "kfFfgfFfk", "kffgggffk", "kfFfgfFfk", "kffFfFffk", ".kkfffkk.", "...kkk..."],
        [".kkk.kkk.", "klllklllk", "kllLlLllk", "klLlLlLlk", ".kllLllk.", "klLlLlLlk", "kllLlLllk", "klllkLllk", ".kkkkLkk."],
        ["....k....", "...kok...", "...kok...", ".kkogokk.", "koogpgook", ".kkogokk.", "...kok...", "...kok...", "....k...."],
        [".kkk.kk..", "kbbbkfFk.", ".kbbkffFk", "..kbkfffk", ".kkkgkkk.", "kfffkbk..", "kFffkbbk.", ".kFfkbbbk", "..kk.kkk."],
        [".........", "...kkk...", "..kpppkk.", ".kpppppBk", "kppBpppBk", "kpBBBppBk", "kBBBBBBBk", ".kkkkkkk.", "........."],
        [".........", "..kkk..k.", ".krrpkkrk", "krrppprrk", "kkrrpprrk", "krrppprrk", ".kpppkkrk", "..kkk..k.", "........."],
        # 竹葉、符紙、八卦、星斗、斗笠、令旗
        ["......kkk", "....kkllk", "...kllLlk", "..kllLlk.", ".kllLllk.", ".klLllk..", ".kLllk...", "kLkkk....", "kk......."],
        [".kkkkkkk.", ".kyyryyk.", ".kyrrryk.", ".kyyryyk.", ".kyrrryk.", ".kyryryk.", ".kyrrryk.", ".kyyyyyk.", ".kkkkkkk."],
        ["..kkkkk..", ".kpppnnk.", "kppppnnnk", "kppnppnnk", "kpppppnnk", "kpppnnpnk", "kpppnnnnk", ".kppnnnk.", "..kkkkk.."],
        ["....k....", "...kVk...", "...kVk...", "kkkVVVkkk", "kvVVVVVvk", ".kvVVVvk.", ".kVVvVVk.", "kVvkkkvVk", "kkk...kkk"],
        [".........", "....k....", "...kyk...", "..kysyk..", ".kysysyk.", "kysysysyk", "ksssssssk", ".kkkkkkk.", "........."],
        ["kk.......", "kskkkk...", "ksrrrrkk.", "ksrgrrrrk", "ksrrrrkk.", "kskkkk...", "ksk......", "ksk......", "kkk......"],
        # 皮影的花臉
        [".kkkkkkk.", "kvvvrvvvk", "kvpprppvk", "kppprpppk", "kpkkpkkpk", "kpppppppk", "kvppkppvk", ".kvrrrvk.", "..kkkkk.."],
        # 大紅彩球；皇冠是榜首的記號，不能用
        ["..kkkkk..", ".krrrrrk.", "krrgggrrk", "krgpgggrk", "krrgggrrk", ".krrrrrk.", "..kgkgk..", ".kggkggk.", ".kkk.kkk."],
        # 葫蘆
        ["....k....", "...kLk...", "..kpook..", "..koook..", "...krk...", "..koook..", ".kpooook.", ".koooosk.", "..kkkkk.."],
        # 弦月、甲蟲、斧頭
        ["...kkkk..", "..kyppk..", ".kyppk...", "kyypk....", "kyypk....", "kyyypk..k", ".kyyyppyk", "..kyyyyk.", "...kkkk.."],
        ["..k...k..", "k..kkk..k", ".kkrkrkk.", "kkvvkvvkk", ".kvVkVvk.", "kkvvkvvkk", ".kvvkvvk.", "k.kvkvk.k", "...kkk..."],
        ["...kkkk..", "..kBnnsk.", ".kBBnnsk.", "kpBBnnsk.", ".kpBBnsk.", "..kkkksk.", ".....ksk.", ".....ksk.", ".....kkk."],
    )])


def pals():
    """跟在身後的小東西，每種兩格，頭朝右。順序同 shared/Protocol/Pals.cs；不能像氣運、爆竹或福袋，免得以為撿得到。"""
    c = {"k": INK, "p": (0xF8, 0xF0, 0xD8), "P": (0xD8, 0xC8, 0xA8), "r": (0xC8, 0x34, 0x2C), "R": (0x90, 0x20, 0x28), "g": (0xF0, 0xC0, 0x30), "y": (0xFC, 0xF0, 0x90),
         "b": (0x5C, 0xA8, 0xD8), "B": (0xB4, 0xDC, 0xF0), "l": (0x7C, 0xC0, 0x4C), "L": (0x3C, 0x84, 0x3C), "o": (0xF0, 0x80, 0x30), "O": (0xF8, 0xB8, 0x60),
         "v": (0xA0, 0x78, 0xD0), "V": (0xD8, 0xC0, 0xF4), "n": MIST,
         "w": (0xD0, 0x98, 0x58), "W": (0x94, 0x5C, 0x34), "t": (0xC4, 0xA4, 0x40), "T": (0x84, 0x6C, 0x2C)}
    strip("pals", [art(rows, c) for rows in (
        # 紙鶴
        ["............", "...kk.......", "...kpk......", "....kpk..kk.", ".....kppkppk", "kk...kpppkkk", "kpkkkppppk..", ".kppPPppk...", "..kkPPPk....", "....kkk.....", "............", "............"],
        ["............", "............", "............", ".........kk.", "........kppk", "kk..kkkkpkkk", "kpkkppppkk..", ".kppPPPpk...", "..kkPPpk....", "...kPpk.....", "...kpk......", "....k......."],
        # 蜻蜓
        ["............", "....kk.kk...", "...kBBkBBk..", "...kBBkBBk..", "....kBkBkkk.", "kkkkkkkkklLk", "kLlLlLlLllLk", ".kkkkkkkkkk.", "............", "............", "............", "............"],
        ["............", "............", "............", "............", ".........kk.", "kkkkkkkkklLk", "kLlLlLlLllLk", ".kkkBkBkkkk.", "...kBBkBBk..", "...kBBkBBk..", "....kk.kk...", "............"],
        # 小燈籠
        [".....k......", ".....k......", "...kkkkk....", "..krrrrrk...", ".krrgggrrk..", ".krgyyygrk..", ".krgyyygrk..", ".krrgggrrk..", "..krrrrrk...", "...kkkkk....", "....g.g.....", "....g.g....."],
        [".....k......", ".....k......", "...kkkkk....", "..krrrrrk...", ".krrrgrrrk..", ".krrgygrrk..", ".krrgygrrk..", ".krrrgrrrk..", "..krrrrrk...", "...kkkkk....", ".....g.g....", "......g.g..."],
        # 螢火蟲
        ["............", "............", "......kk....", ".....kBBk...", "....kBBkkk..", "..kkkkkkRRk.", ".kyykkkkRRk.", "kyyyykkkkk..", "kyyyyk......", ".kyyk.......", "..kk........", "............"],
        ["............", "............", "............", "............", ".......kkk..", "..kkkkkkRRk.", ".kllkBBkRRk.", "klllkBBkkk..", "kllllkkk....", ".kllk.......", "..kk........", "............"],
        # 蝴蝶
        ["............", "..kk...kk...", ".kvvk.kvvk..", ".kvVvkvVvk..", ".kvVVkVVvk..", "..kvvkvvk...", "...kkkkk....", "..kvVkVvk...", "..kvvkvvk...", "...kk.kk....", "............", "............"],
        ["............", "....k.k.....", "...kvkvk....", "...kvkvk....", "...kVkVk....", "...kvkvk....", "....kkk.....", "...kvkvk....", "...kvkvk....", "....k.k.....", "............", "............"],
        # 泡泡裡的金魚
        ["...BBBBBB...", "..B......B..", ".B.p......B.", "B.p........B", "Bkk..kkkk..B", "BkokkoooOk.B", "B.kooooOkOkB", "BkokkoooOk.B", "Bkk..kkkk..B", ".B........B.", "..B......B..", "...BBBBBB..."],
        ["...BBBBBB...", "..B......B..", ".B.p......B.", "B.p........B", "B....kkkk..B", "BkkkkoooOk.B", "BkoooooOkOkB", "BkkkkoooOk.B", "B....kkkk..B", ".B........B.", "..B......B..", "...BBBBBB..."],
        # 紙鳶
        [".......kkkk.", "......kbbrrk", ".....kbbbrrk", "....kbbbkrrk", "....kppkbbk.", "....krpppk..", "....krrpk...", "...kkkkk....", "..k.........", ".r..........", "..r.........", ".r.........."],
        [".......kkkk.", "......kbbrrk", ".....kbbbrrk", "....kbbbkrrk", "....kppkbbk.", "....krpppk..", "....krrpk...", "...kkkkk....", "..k.........", "..r.........", ".r..........", "r..........."],
        # 小祥龍
        ["............", ".........g.g", "........kkkk", ".......kLLpk", "..kk...kLLLk", ".kLLk..kllk.", "kLkkLk.kLk..", "kk.kllkkLk..", "....kLLLk...", ".....klk....", "............", "............"],
        ["............", "............", ".........g.g", "........kkkk", "kk.....kLLpk", "kLk..kkkLLLk", ".kLkkLLkllk.", "..kLLkkLLk..", "...kk..kk...", "............", "............", "............"],
        # 小風車
        ["...kk..kkk..", "..krrkkbbk..", "..krrrkbbbk.", "...krrkbbk..", ".kkkkkykkkk.", ".kbbbkkrrrk.", "..kbbkkrrk..", "...kk.kkk...", ".....kPk....", ".....kPk....", ".....kPk....", "......k....."],
        ["....kkkk....", "...krrrrkk..", ".kkkrrrkbbk.", "kbbbkkkkbbbk", "kbbbbkykbbbk", ".kbbkkkkrkk.", "..kkkrrrrk..", "....kkkkk...", ".....kPk....", ".....kPk....", ".....kPk....", "......k....."],
        # 月兔
        [".......kk.kk", ".......kpkpk", ".......kpkpk", ".......kpkpk", "...kkkkkpppk", "..kppppppkpk", ".kpppppppppr", "kpppppppPkk.", "kpppPPppPk..", ".kpppkkppk..", "..kkk..kk...", "............"],
        ["............", ".....kk.kk..", ".....kpkkpk.", "......kpkpk.", "...kkkkkpppk", "..kppppppkpk", ".kpppppppppr", "kppppppppkk.", "kpppPPpppk..", ".kkkkkkkpk..", ".......kk...", "............"],
        # 貓頭鷹
        ["............", "..kk....kk..", "..kwkkkkwk..", "..kyywwyyk..", "..kykwwkyk..", ".kkyywoyykk.", "kwkwwoowwkwk", "kwwkPPPPkwwk", "kwwkPWPPkwwk", ".kkkPPWPkkk.", "...kkkkkk...", "....o..o...."],
        ["............", "k.kk....kk.k", "kkkwkkkkwkkk", "kwkyywwyykwk", "kwkykwwkykwk", ".kkyywoyykk.", "..kwwoowwk..", "..kkPPPPkk..", "...kPWPPk...", "...kPPWPk...", "...kkkkkk...", "....o..o...."],
        # 金龜子
        ["............", "....kkk.....", "...kBBBk....", "....kBBBk...", "..kkkkBkk...", ".kllLkkkkkk.", "kllllLkkvvk.", "klllLLkkvvkk", "kLLLLkkkkkk.", ".kkkkkk.k...", "..k..k..k...", "............"],
        ["............", "............", "............", "............", "..kkkkkkk...", ".kllLkkkkkk.", "kllllLkkvvk.", "klllBBkkvvkk", "kLLkBBBkkkk.", ".kkkkBBBk...", "..k..kkk....", "............"],
        # 木鵲：公輸般削木做的鳥
        ["............", "...kkk......", "...kwwk.....", "....kwwk.kk.", "kk...kwwkwwk", "kWkkkwwwwkwk", ".kWWWwwwwwwo", "..kWWWWwwwk.", "...kkgkkkk..", ".....k.k....", ".....k.k....", "............"],
        ["............", "............", "............", ".........kk.", "kk.....kkwwk", "kWkkkkkwwkwk", ".kWWWwwwwwwo", "..kWkkkkwwk.", "...kwwwkkk..", "..kwwwk.k...", "..kkkk..k...", "............"],
        # 小醒獅
        [".....kk.....", "..kkkggkkk..", ".krrkrrkrrk.", ".kpppkkpppk.", "kpkyykkyykpk", "kpkkykkykkpk", "krrppggpprrk", "krgrrrrrrgrk", ".kppppppppk.", "..krrrrrrk..", "...kkkkkk...", "............"],
        [".....kk.....", "..kkkggkkk..", ".krrkrrkrrk.", ".kpppkkpppk.", "kpkyykkyykpk", "kpkykkkkykpk", "krrppggpprrk", "krgrrrrrrgrk", ".kppppppppk.", ".kkkkkkkkkk.", "..kRrrrrRk..", "...kkkkkk..."],
        # 金蟾
        ["............", "............", ".......kkk..", "......ktrrk.", ".....kktrkk.", "...kkttttttk", "..ktgttttttk", ".kttttgtkkkk", ".kTttttppppk", "kTTkttpppkk.", "kttkkttkktk.", ".kkkkkkkkkk."],
        ["............", ".......kkk..", "......ktrrk.", ".....kktrkk.", "...kkttttttk", "..ktgttttttk", ".kttttgtkkkk", ".kTttttppppk", "kTTtttpppkk.", "ktkkkkkktk..", "kk.....kkk..", "............"],
        # 小鳳凰
        ["........g...", "....kk..gg..", "...koOk.kkk.", "...krookkrrk", "....krookrkk", "r....krrrrrg", "orrk.krrrrk.", ".oorkrrrrk..", "g..orrrrk...", ".gg.okkk....", "...g.k.k....", "............"],
        ["........g...", "........gg..", "........kkk.", ".......krrrk", "r......krkrk", "orrk.kkrrrrg", ".oorkrrrrk..", "...orookk...", "g.orrkoOk...", ".gg.okkoOk..", "...g..kkkk..", "............"],
    )])


def gu():
    """蠱師埋的蠱罐，16x14，底邊貼地：剛埋下只露出封口、長好後半截罐身露出土，封口的紅布底下有蠱蟲爬出來。
    紫釉配螢光綠，不能像氣運或福袋。"""
    c = {"k": INK, "v": (0x6A, 0x2F, 0x7A), "V": (0x9A, 0x5C, 0xB0), "d": (0x45, 0x13, 0x49), "l": (0xA8, 0xE0, 0x60),
         "r": RED, "R": (0xE0, 0x6A, 0x4C), "y": GOLD, "s": SHADE, "S": (0x9C, 0x8E, 0x70)}
    strip("gu", [art(rows, c) for rows in (
        ["................"] * 7 + ["......kkkk......", ".....krRrrk.....", ".....kyyyyk.....", "......kvdk......", "...kkkvvvdkkk...",
                                   "..kSssssssssSk..", "...kkkkkkkkkk..."],
        ["................", ".....kkkkkk.....", "....krRRrrrk.l..", "....krrrrrrkl...", ".....kyyyyk.....", "......kvdk......",
         "...kkVvvvvvkk...", "..kVVvvvvvvvdk..", ".kVvlvvlvvlvvdk.", ".kVvvlvvlvvlvdk.", ".kVvvvvvvvvvddk.",
         "kSkVvvvvvvvddkSk", "kSSkkkkkkkkkkSSk", ".kkkkkkkkkkkkkk."],
    )])


def timber():
    """木匠的木作，每格 16x16：牆的頂、中、底，台子的左端、中段、右端，拆開後兩側參差的斷口。"""
    wood, light, dark, nail = (0xC0, 0x80, 0x48), (0xE0, 0xA8, 0x68), (0x7A, 0x4A, 0x28), (0x4A, 0x46, 0x50)
    s = Sheet(16, 16, 8)
    x, y = (s.x + 7.5).astype(int), (s.y + 7.5).astype(int)
    for f in range(3):
        # 三片直板，板縫深、左緣亮；頂端削尖，高低錯開
        plank, across = x // 5, x % 5
        top = np.select([plank == 0, plank == 1, plank == 2], [3, 0, 2], 99) + np.abs(across - 2) if f == 0 else 0
        solid = (x < 15) & (y >= top)
        s.put(f, solid, wood)
        s.put(f, solid & (across == 1), light)
        s.put(f, solid & (across == 4), dark)
        s.put(f, solid & ((x == 0) | (y == top) & (f == 0)), INK)
        s.put(f, x == 15, INK, 255 if f else 0)
        s.put(f, (x == 15) & (y >= 5), INK)
        if f != 1:
            bar = (y >= 8) & (y <= 11)
            s.put(f, bar, light)
            s.put(f, (y == 7) | (y == 12), INK)
            s.put(f, bar & (y == 11), dark)
            s.put(f, bar & (across == 2) & (y == 9), nail)
            s.put(f, bar & ((x == 0) | (x == 15)), INK)
        if f == 2:
            s.put(f, y == 15, INK)
    for f in (3, 4, 5):
        board = y <= 5
        s.put(f, board, wood)
        s.put(f, y == 1, light)
        s.put(f, y == 4, dark)
        s.put(f, (y == 0) | (y == 5), INK)
        s.put(f, board & (x == (5 if f == 4 else 10)), dark)
        # 兩端往下撐一根斜木，看得出是臨時搭的
        side = x if f == 3 else 15 - x
        if f != 4:
            brace = (y > 5) & (y < 14) & (np.abs(side - (14 - y)) <= 2)
            s.put(f, brace, INK)
            s.put(f, (y > 5) & (y < 13) & (np.abs(side - (14 - y)) <= 1), wood)
            s.put(f, board & (side == 0), INK)
            s.put(f, (y == 3) & (side == 2), nail)
    for f in (6, 7):
        side = x if f == 6 else 15 - x
        reach = np.array([4, 5, 3, 6, 4, 2] + [0] * 10)[y]
        s.put(f, side < reach, wood)
        s.put(f, (side < reach) & (y == 1), light)
        s.put(f, (y <= 5) & (side == reach) | (side < reach) & ((y == 0) | (y == 5)), INK)
    s.save("timber")


for make in (gu, timber, tricks, flourish, pals, blast, reach_ring, zone, taiji, ward, puff, pulse, small):
    make()
# 大爆竹的半徑見 Tricks.BigPercent
reach_ring("reach_big", 80)
