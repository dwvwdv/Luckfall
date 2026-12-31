"""合成全部音效與背景音樂到 assets/audio。需要 numpy 與 ffmpeg；固定亂數種子，結果可重現。

用法：python3 tools/make_audio.py
"""
import subprocess
import wave
from pathlib import Path

import numpy as np

RATE = 44100
OUT = Path(__file__).resolve().parent.parent / "assets" / "audio"
rng = np.random.default_rng(8)


def seconds(n):
    return np.arange(int(n * RATE)) / RATE


def lowpass(x, cutoff):
    """在頻域套二階低通，cutoff 單位 Hz。"""
    f = np.fft.rfftfreq(len(x), 1 / RATE)
    return np.fft.irfft(np.fft.rfft(x) / (1 + (f / cutoff) ** 2), len(x))


def sweep(length, start, end, decay):
    t = seconds(length)
    freq = end + (start - end) * np.exp(-t * decay)
    return np.sin(2 * np.pi * np.cumsum(freq) / RATE)


def bell(length, base, partials, decay):
    """鑼、磬、鈴共用：非整數倍泛音，越高的泛音衰減越快。"""
    t = seconds(length)
    return sum(a * np.sin(2 * np.pi * base * r * t) * np.exp(-t * decay * r ** .6) for r, a in partials)


def pluck(freq, length, bright=.5, source=None):
    """Karplus–Strong 撥弦，近似古箏。以整個週期為單位計算，再重新取樣到準確音高。"""
    period = max(2, round(RATE / freq))
    buf = lowpass((source or rng).uniform(-1, 1, period), 1500 + 6000 * bright)
    buf -= buf.mean()
    rows = []
    # 週期只能是整數，加上平均造成的半格延遲，高音會明顯走音，需要校正
    ratio = freq * (period + .5) / RATE
    count = int(length * RATE)
    for _ in range(int(count * ratio) // period + 2):
        rows.append(buf)
        buf = .996 * (.5 * buf + .5 * np.roll(buf, 1))
    x = np.concatenate(rows)
    x = np.interp(np.arange(count) * ratio, np.arange(len(x)), x)
    return x * np.exp(-seconds(length) * 1.6)


def mix(length, *layers):
    """layers 為 (起始秒, 音量, 波形)。"""
    out = np.zeros(int(length * RATE))
    for at, gain, x in layers:
        i = int(at * RATE)
        n = min(len(x), len(out) - i)
        out[i:i + n] += gain * x[:n]
    return out


def write(path, x, peak):
    x = x / np.abs(x).max() * peak
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(RATE)
        w.writeframes((x * 32767).astype("<i2").tobytes())


def save(name, x, peak=.8):
    fade = min(len(x), int(.012 * RATE))
    x = x.copy()
    x[-fade:] *= np.linspace(1, 0, fade)
    write(OUT / f"{name}.wav", x, peak)


GONG = [(1, 1), (1.47, .7), (2.09, .55), (2.56, .4), (3.4, .3), (4.6, .18)]
CHIME = [(1, 1), (2.76, .5), (5.4, .25)]
# 宮調五聲音階：宮商角徵羽
SCALE = [0, 2, 4, 7, 9]


def note(degree, root=196.0):
    return root * 2 ** ((SCALE[degree % 5] + 12 * (degree // 5)) / 12)


def effects():
    noise = lambda n: rng.uniform(-1, 1, int(n * RATE))
    env = lambda n, k: np.exp(-seconds(n) * k)

    save("jump", sweep(.13, 260, 620, 14) * env(.13, 16), .35)
    save("place", mix(.16, (0, 1, sweep(.1, 420, 160, 40) * env(.1, 40)), (.02, .35, lowpass(noise(.12), 5000) * env(.12, 30))), .4)
    save("explode", mix(.75,
        (0, 1, lowpass(noise(.7), 900) * env(.7, 8) * 3), (0, .9, sweep(.4, 170, 45, 14) * env(.4, 9)),
        *[(.04 + i * .045, .5 - i * .05, lowpass(noise(.05), 7000) * env(.05, 90)) for i in range(7)]), .85)
    save("hit", mix(.35, (0, 1, sweep(.2, 300, 90, 25) * env(.2, 18)), (.05, .5, bell(.3, 1900, CHIME, 16)), (.12, .4, bell(.2, 2500, CHIME, 20))), .7)
    save("coin", mix(.22, (0, 1, bell(.2, 1568, CHIME, 24)), (.05, .8, bell(.17, 2093, CHIME, 24))), .4)
    save("natural", mix(1.6, (0, 1, bell(1.6, 784, CHIME, 3)), (.14, .7, bell(1.4, 1175, CHIME, 3)), (.28, .6, bell(1.3, 1568, CHIME, 3))), .5)
    save("skill_talisman", mix(.4, (0, 1, lowpass(noise(.3), 3500) * np.linspace(0, 1, int(.3 * RATE)) ** 2), (.24, 1, sweep(.15, 1400, 300, 30) * env(.15, 20))), .5)
    save("skill_formation", mix(1.1, (0, 1, bell(1.1, 147, GONG, 4)), (0, .5, sweep(.8, 200, 420, 3) * env(.8, 4))), .6)
    save("skill_fortune", mix(.7, *[(i * .05, .8 - i * .1, pluck(note(7 + i), .5, .9)) for i in range(5)]), .5)
    save("skill_roll", lowpass(noise(.26), 1400) * np.sin(np.linspace(0, np.pi, int(.26 * RATE))) ** 2, .4)
    save("ward", mix(.8, (0, 1, bell(.8, 1047, CHIME, 6)), (0, .5, bell(.6, 1397, CHIME, 8))), .6)
    save("tick", bell(.12, 880, [(1, 1), (3.1, .3)], 40), .4)
    save("start", mix(2.2, (0, 1, bell(2.2, 110, GONG, 1.9)), (0, .3, lowpass(noise(.2), 3000) * env(.2, 25))), .8)
    save("finish", mix(3, *[(at, g, bell(3 - at, f, GONG, 1.6)) for at, g, f in ((0, .8, 110), (.35, .8, 110), (.7, 1, 98))]), .8)
    save("click", mix(.07, (0, 1, sweep(.07, 900, 500, 60) * env(.07, 70))), .3)
    save("bag", mix(.5, *[(i * .06, .8, bell(.4, f, CHIME, 12)) for i, f in enumerate((1047, 1319, 1568))], (0, .4, lowpass(noise(.1), 4000) * env(.1, 40))), .5)
    save("rocket", mix(.6, (0, .7, sweep(.55, 500, 2400, 2) * env(.55, 4)), (0, .6, lowpass(noise(.55), 6000) * env(.55, 5))), .45)
    save("drum", mix(.45, (0, 1, sweep(.45, 190, 82, 22) * env(.45, 9)), (0, .3, bell(.2, 210, [(1, 1), (1.59, .6), (2.14, .4)], 22))), .6)


def blasts():
    """爆炸是全場最常聽到的聲音，另外做兩種乾的、一種水裡的、一種遠處的。用自己的亂數，單獨重做時結果也一樣。"""
    own = np.random.default_rng(61)
    noise = lambda n: own.uniform(-1, 1, int(n * RATE))
    env = lambda n, k: np.exp(-seconds(n) * k)

    def blast(body, decay, high, low, crackles, gap):
        """一團悶響、一記低音，再加零星的紙殼爆裂聲。"""
        return mix(.75, (0, 1, lowpass(noise(.7), body) * env(.7, decay) * 3), (0, .9, sweep(.4, high, low, 14) * env(.4, 9)),
            *[(.03 + i * gap * own.uniform(.7, 1.3), .5 - i * .4 / crackles, lowpass(noise(.05), 7000) * env(.05, 90)) for i in range(crackles)])

    save("explode_sharp", blast(1200, 10, 200, 52, 5, .035), .85)
    save("explode_crackle", blast(780, 7.5, 155, 42, 10, .05), .85)
    # 水把高音吃掉，隨後翻上來一串水泡
    save("explode_wet", mix(.9, (0, 1, lowpass(noise(.6), 260) * env(.6, 7) * 6), (0, 1, sweep(.5, 120, 38, 10) * env(.5, 7)),
        *[(.16 + i * .06, .22 - i * .02, sweep(.09, f, f * 2, 8) * np.sin(np.linspace(0, np.pi, int(.09 * RATE)))) for i, f in enumerate(own.uniform(190, 420, 8))]), .85)
    save("explode_far", lowpass(blast(600, 6, 140, 42, 3, .06), 420), .7)


def shouts():
    """喊話各有自己的短句，不看畫面也分得出是哪一句。放在最後產生，才不會改變其他音檔的亂數。"""
    phrase = lambda length, *notes: mix(length, *[(at, 1, pluck(note(d), length - at, .8)) for at, d in notes])
    save("shout_fortune", mix(.8, (0, 1, phrase(.8, (0, 5), (.09, 7), (.18, 10))), (.18, .12, bell(.6, 1568, CHIME, 7))), .45)
    save("shout_giveback", mix(.6, (0, 1, phrase(.6, (0, 4), (.1, 4), (.2, 1))), (.2, .5, sweep(.2, 220, 90, 18) * np.exp(-seconds(.2) * 16))), .45)
    save("shout_close", mix(.5, (0, .8, sweep(.22, 500, 1100, 9) * np.exp(-seconds(.22) * 12)), (.2, 1, phrase(.3, (0, 6)))), .4)
    save("shout_thanks", phrase(.7, (0, 7), (.14, 5)), .4)


def splash():
    """人或爆竹落水、出水。用自己的亂數，單獨重做時結果也一樣。"""
    spray = np.random.default_rng(21).uniform(-1, 1, int(.45 * RATE))
    env = lambda n, k: np.exp(-seconds(n) * k)
    # 先是一片水花，再冒兩個往上滑的水泡
    save("splash", mix(.5, (0, 1, (lowpass(spray, 2600) - lowpass(spray, 350)) * env(.45, 11) * 2),
        (.05, .5, sweep(.12, 280, 620, 9) * env(.12, 18)), (.15, .35, sweep(.1, 420, 880, 9) * env(.1, 22))), .4)


def drafts():
    """搭上氣流或走進橫風的風聲，以及穿過密道的聲音。同樣用自己的亂數。"""
    air = np.random.default_rng(33).uniform(-1, 1, int(.7 * RATE))
    swell = lambda n, peak: np.interp(np.linspace(0, 1, int(n * RATE)), [0, peak, 1], [0, 1, 0]) ** 1.5
    # 低頻的風聲先起，高頻的嘶聲晚一點才跟上，聽起來是往上捲
    save("whoosh", mix(.6, (0, 1, (lowpass(air, 900) - lowpass(air, 200))[:int(.6 * RATE)] * swell(.6, .3) * 2.5),
        (.08, .5, (lowpass(air, 4200) - lowpass(air, 1800))[:int(.5 * RATE)] * swell(.5, .55))), .35)
    # 先吸進去、再從另一邊吐出來，尾巴一聲磬
    save("passage", mix(.6, (0, .8, sweep(.16, 700, 160, 10) * swell(.16, .7)), (.14, .9, sweep(.2, 160, 760, 6) * swell(.2, .2)),
        (.18, .35, bell(.42, 988, CHIME, 9))), .4)


def topple():
    """屏風倒下：木框砸地，後面跟著兩下彈跳。用自己的亂數。"""
    own = np.random.default_rng(37)
    env = lambda n, k: np.exp(-seconds(n) * k)
    knock = lambda pitch: mix(.16, (0, 1, sweep(.16, pitch * 1.4, pitch, 40) * env(.16, 32)), (0, .7, lowpass(own.uniform(-1, 1, int(.1 * RATE)), 2600) * env(.1, 55)))
    save("topple", mix(.5, (0, .35, lowpass(own.uniform(-1, 1, int(.12 * RATE)), 1400) * env(.12, 18)), (.1, 1, knock(230)), (.21, .5, knock(290)), (.29, .28, knock(340))), .4)


def footsteps():
    """自己的腳步與落地。很輕，只補上踩到地面的感覺；用自己的亂數，單獨重做時結果也一樣。"""
    own = np.random.default_rng(71)
    env = lambda n, k: np.exp(-seconds(n) * k)
    sole = lambda n, cutoff: lowpass(own.uniform(-1, 1, int(n * RATE)), cutoff)
    save("step", mix(.09, (0, 1, sweep(.08, 210, 120, 50) * env(.08, 60)), (0, .8, sole(.06, 2200) * env(.06, 90))), .13)
    save("land", mix(.2, (0, 1, sweep(.2, 150, 65, 30) * env(.2, 24)), (0, .9, sole(.12, 1600) * env(.12, 40))), .32)


def wooden_steps():
    """踩在木板與竹排上的腳步與落地，比踩在地上多一聲空心的回響。用自己的亂數，單獨重做時結果也一樣。"""
    own = np.random.default_rng(113)
    env = lambda n, k: np.exp(-seconds(n) * k)
    sole = lambda n, cutoff: lowpass(own.uniform(-1, 1, int(n * RATE)), cutoff)
    ring = lambda n, pitch, k: np.sin(2 * np.pi * pitch * seconds(n)) * env(n, k)
    save("step_wood", mix(.12, (0, .9, ring(.11, 310, 48)), (0, .45, ring(.08, 745, 80)), (0, .5, sole(.03, 3200) * env(.03, 160))), .13)
    save("land_wood", mix(.24, (0, 1, ring(.22, 172, 22)), (0, .5, ring(.14, 415, 40)), (0, .6, sole(.06, 2400) * env(.06, 80)), (.07, .22, ring(.1, 230, 45))), .32)


def weather_steps():
    """踩在濕地與雪地上的腳步，和一般腳步一樣輕。用自己的亂數，單獨重做時結果也一樣。"""
    own = np.random.default_rng(97)
    env = lambda n, k: np.exp(-seconds(n) * k)
    band = lambda n, low, high: (lambda x: lowpass(x, high) - lowpass(x, low))(own.uniform(-1, 1, int(n * RATE)))
    # 啪的一聲，後面跟著兩滴落下的水
    save("step_wet", mix(.16, (0, 1, band(.09, 500, 3600) * env(.09, 50)), (0, .4, sweep(.07, 190, 110, 50) * env(.07, 60)),
        (.05, .22, sweep(.05, 700, 1300, 30) * env(.05, 70)), (.09, .14, sweep(.05, 950, 1700, 30) * env(.05, 80))), .15)
    # 雪被壓實，是一串細碎的咯吱聲
    grains = [(own.uniform(0, .085), own.uniform(.4, 1), band(.018, 900, 3000) * env(.018, 190)) for _ in range(16)]
    save("step_snow", mix(.14, (0, .5, band(.12, 300, 1500) * env(.12, 28)), *grains), .15)


def verdicts():
    """公布名次時的短曲：奪冠一段，其他名次一句。和 home 同調，接得上配樂；用自己的亂數。"""
    own = np.random.default_rng(81)
    skin = lambda f: sweep(.4, f * 2.2, f, 38) * np.exp(-seconds(.4) * 10)
    run = [(i * .11, .5 + i * .05, pluck(note(d), 1.6, .6, own)) for i, d in enumerate((5, 7, 8, 10, 12))]
    chord = [(.62 + i * .025, .75, pluck(note(d), 2.6, .6, own)) for i, d in enumerate((5, 8, 10, 13, 15))]
    drums = [(at, g, skin(f)) for at, g, f in ((0, .5, 110), (.22, .55, 110), (.44, .7, 110), (.62, 1, 70))]
    tune = sing([(0, .3, 10), (.3, .3, 12), (.6, 1.8, 15)], 1, FLUTE, .1, own)
    lead = [(.62, .16, tune * np.exp(-np.maximum(np.arange(len(tune)) / RATE - .8, 0) * 2.2))]
    save("victory", mix(3.4, *run, *chord, *drums, *lead, (.62, .35, bell(2.7, 196, GONG, 2)), (.62, .2, bell(2, 1568, CHIME, 3)), (.86, .16, bell(2, 1976, CHIME, 3))), .7)
    save("settled", mix(2.4, *[(at, g, pluck(note(d), 2, .35, own)) for at, g, d in ((0, .7, 9), (.24, .7, 7), (.5, .9, 5), (.52, .5, 0))], (.5, .1, bell(1.8, 784, CHIME, 3))), .4)


def cues():
    """操作提示：技能好了的一聲輕響、選單移動，與站在快爆的爆竹旁聽到的引信聲；用自己的亂數。"""
    own = np.random.default_rng(91)
    env = lambda n, k: np.exp(-seconds(n) * k)
    save("ready", mix(.5, (0, .7, bell(.45, 1175, CHIME, 11)), (.07, 1, bell(.42, 1760, CHIME, 9))), .28)
    save("move", mix(.06, (0, 1, sweep(.05, 620, 480, 60) * env(.05, 85))), .16)
    # 高頻的嘶聲越來越急，夾著火星的劈啪
    length = .7
    air = own.uniform(-1, 1, int(length * RATE))
    hiss = (lowpass(air, 9000) - lowpass(air, 3200)) * np.linspace(.35, 1, len(air)) ** 1.5
    sparks = [(own.uniform(0, length - .05), own.uniform(.3, .8), lowpass(own.uniform(-1, 1, int(.02 * RATE)), 7000) * env(.02, 260)) for _ in range(16)]
    save("fuse", mix(length, (0, 1, hiss), *sparks) * np.minimum(1, (length - seconds(length)) / .04), .3)


def scored():
    """炸到人：清脆一擊接三聲往上跳的銅錢，和自己被炸的悶響分得開。"""
    env = lambda n, k: np.exp(-seconds(n) * k)
    save("score", mix(.5, (0, .7, sweep(.07, 900, 380, 40) * env(.07, 45)), (.04, .6, bell(.3, 1319, CHIME, 15)), (.1, .7, bell(.32, 1760, CHIME, 14)), (.16, .9, bell(.34, 2349, CHIME, 12))), .45)


def arena():
    """場地自己的聲音：碰到風鈴、遠處夜空的煙火。"""
    own = np.random.default_rng(23)
    # 幾根竹管與銅管先後碰在一起
    tubes = [(i * .07 + own.uniform(0, .03), .9 - i * .15, bell(1.4, 1568 * r, [(1, 1), (2.76, .35), (5.4, .1)], 4)) for i, r in enumerate((1, 1.5, 1.2, 1.8))]
    taps = [(at, .25, lowpass(own.uniform(-1, 1, int(.03 * RATE)), 2600) * np.exp(-seconds(.03) * 260)) for at, _, _ in tubes]
    save("chime", mix(1.8, *tubes, *taps), .4)
    # 隔著幾條街，只剩低沉的一聲與零碎的劈啪
    boom = lowpass(own.uniform(-1, 1, int(.9 * RATE)), 260) * np.exp(-seconds(.9) * 7)
    crackle = [(.18 + own.uniform(0, .7), own.uniform(.02, .06), lowpass(own.uniform(-1, 1, int(.02 * RATE)), 3000) * np.exp(-seconds(.02) * 300)) for _ in range(26)]
    save("firework", mix(1.2, (0, 1 / np.abs(boom).max(), boom), *crackle), .6)


def spring():
    """溫泉：遠處的流水聲、噴發前的咕嘟聲、水柱沖出來的聲音。"""
    own = np.random.default_rng(16)
    # 越冒越急，音也越高
    bubbles = [(1.4 * k ** .6, .35 + .5 * k, sweep(.09, 170 + 170 * k + own.uniform(0, 60), 360 + 300 * k, 9) * np.exp(-seconds(.09) * 24)) for k in np.linspace(0, 1, 17)]
    low = lowpass(own.uniform(-1, 1, int(1.6 * RATE)), 150)
    save("simmer", mix(1.7, (0, .5 / np.abs(low).max(), low * np.linspace(0, 1, len(low)) ** 2), *bubbles), .4)
    air = own.uniform(-1, 1, int(2.2 * RATE))
    t = seconds(2.2)
    roar = lowpass(air, 1500) - lowpass(air, 160)
    hiss = lowpass(air, 5200) - lowpass(air, 2200)
    env = np.interp(t, [0, .06, .3, 1.8, 2.2], [0, 1, .6, .45, 0])
    save("geyser", mix(2.3, (0, 1 / np.abs(roar).max(), roar * env), (0, .35 / np.abs(hiss).max(), hiss * env), (0, .8, sweep(.3, 190, 60, 8) * np.exp(-seconds(.3) * 10))), .5)
    length = 12
    water = own.uniform(-1, 1, int(length * RATE))
    flow = lowpass(water, 1300) - lowpass(water, 380)
    drip = lambda: sweep(.08, own.uniform(420, 640), own.uniform(800, 1100), 9) * np.exp(-seconds(.08) * 30)
    ambient("brook", length, [(0, .5, flow / flow.std() * (.8 + .2 * np.sin(2 * np.pi * seconds(length) / 4))), *((own.uniform(0, length), own.uniform(1.5, 3), drip()) for _ in range(26))])


def cloud():
    """雲台：腳下的雲開始發抖，越抖越急，像一陣風把它吹散。長度對齊散開前的 1.5 秒。"""
    own = np.random.default_rng(17)
    t = seconds(1.6)
    air = own.uniform(-1, 1, len(t))
    soft = lowpass(air, 1800) - lowpass(air, 420)
    # 抖動由每秒 8 下加快到 16 下
    shiver = .55 + .45 * np.sin(2 * np.pi * (8 * t + 2.5 * t ** 2))
    env = np.interp(t, [0, .1, 1.35, 1.5, 1.6], [0, .35, .8, 1, 0])
    glint = [(.12 + .34 * i, .16, bell(.5, 1318 * r, [(1, 1), (2.76, .2)], 9)) for i, r in enumerate((1.5, 1.25, 1.12, 1))]
    save("fray", mix(1.7, (0, 1 / np.abs(soft).max(), soft * shiver * env), *glint), .4)


def music():
    """16 小節循環：古箏旋律、低音與木魚。尾音繞回開頭，接點才不會斷。"""
    beat, bars = 60 / 104, 16
    length = beat * 4 * bars
    phrases = [
        [(0, 5), (1, 7), (1.5, 8), (2, 9), (3, 7)], [(0, 8), (.5, 7), (1, 5), (2, 4), (3, 5)],
        [(0, 7), (1, 8), (1.5, 9), (2, 10), (3, 9), (3.5, 8)], [(0, 7), (2, 5), (2.5, 4), (3, 3)],
        [(0, 10), (.5, 9), (1, 8), (2, 9), (3, 7)], [(0, 8), (1, 7), (1.5, 5), (2, 7), (3.5, 8)],
        [(0, 9), (.5, 10), (1, 12), (2, 10), (3, 9)], [(0, 7), (.5, 8), (1, 7), (2, 5)],
    ]
    bass = [0, 3, 4, 2, 0, 3, 1, 0]
    layers = []
    for bar in range(bars):
        at, second = bar * 4 * beat, bar >= 8
        for b, d in phrases[bar % 8]:
            layers.append((at + b * beat, .55, pluck(note(d), 2.2, .55)))
            if second:  # 第二遍加輪指，避免聽起來完全重複
                layers.append((at + (b + .25) * beat, .22, pluck(note(d + 5), 1.2, .4)))
        for b in (0, 2, 2.5) if second else (0, 2):
            layers.append((at + b * beat, .6, pluck(note(bass[bar % 8], 98.0), 2.4, .15)))
        for b in (1, 3) if not second else (1, 1.5, 3, 3.75):
            layers.append((at + b * beat, .16, bell(.12, 620, [(1, 1), (2.3, .3)], 45)))
        if bar % 8 == 0:
            layers.append((at, .25, bell(3, 131, GONG, 1.8)))
    loop("music", length, layers, 3)


def rush():
    """最後衝刺疊在配樂上的戰鼓，長度與速度必須和 music 相同。用自己的亂數，單獨重做時結果也一樣。"""
    beat, bars = 60 / 104, 16
    own = np.random.default_rng(34)

    def taiko(high, decay):
        skin = lowpass(own.uniform(-1, 1, int(.05 * RATE)), 1800) * np.exp(-seconds(.05) * 90)
        return mix(.5, (0, 1, sweep(.5, high * 2.2, high, 38) * np.exp(-seconds(.5) * decay)), (0, .9, skin))

    layers = []
    for bar in range(bars):
        at = bar * 4 * beat
        # 低鼓撐重拍，中鼓連打；每四小節最後一拍滾奏帶進下一段
        for b, gain in ((0, 1), (1.5, .7), (2, .9), (3.5, .6)):
            layers.append((at + b * beat, gain, taiko(62, 9)))
        for step in range(8):
            layers.append((at + step * .5 * beat, .42 if step % 2 else .22, taiko(135, 18)))
        if bar % 4 == 3:
            for i in range(8):
                layers.append((at + (3 + i / 8) * beat, .2 + i * .06, taiko(170, 22)))
    loop("rush", beat * 4 * bars, layers, 2)


# 各泛音的音量
FLUTE = [1, .32, .12, .05, .02]
SUONA = [.55, 1, .9, .62, .5, .3, .22, .14, .08]
ERHU = [1, .75, .6, .42, .34, .2, .14, .1, .06, .04]


def sing(notes, beat, partials, breath, source):
    """笛子、二胡或嗩吶的一整條旋律：音與音之間滑過去，長音才加顫音。notes 為 (拍, 拍長, 音級)。"""
    end = max(at + held for at, held, _ in notes) * beat + .5
    t = seconds(end)
    pitch, loud = np.zeros(len(t)), np.zeros(len(t))
    for i, (at, held, degree) in enumerate(notes):
        a, b = int(at * beat * RATE), int((at + held) * beat * RATE)
        until = int(notes[i + 1][0] * beat * RATE) if i + 1 < len(notes) else len(t)
        since = np.arange(until - a) / RATE
        vibrato = .11 * np.clip((since - .25) / .3, 0, 1) * np.sin(2 * np.pi * 5.4 * since)
        pitch[a:until] = np.log2(note(degree)) * 12 + vibrato
        # 起音略強，之後慢慢收
        loud[a:b] = .72 + .28 * np.exp(-np.arange(b - a) / RATE * 3)
    pitch[:int(notes[0][0] * beat * RATE)] = np.log2(note(notes[0][2])) * 12
    smooth = lambda x, width: np.convolve(np.pad(x, (width, width), "edge"), np.hanning(width + 2)[1:-1] / np.hanning(width + 2).sum(), "same")[width:-width]
    pitch, loud = smooth(pitch, int(.05 * RATE)), smooth(loud, int(.07 * RATE))
    phase = 2 * np.pi * np.cumsum(2 ** (pitch / 12)) / RATE
    tone = sum(a * np.sin(phase * (n + 1)) for n, a in enumerate(partials))
    air = source.uniform(-1, 1, len(t))
    return (tone + breath * (lowpass(air, 5000) - lowpass(air, 1200))) * loud


def night():
    """夜晚與室內場地的配樂：同樣五個音改以羽音為主，二胡主奏。長度與速度必須和 music 相同，戰鼓才疊得上。"""
    beat, bars = 60 / 104, 16
    own = np.random.default_rng(51)
    phrases = [
        [(0, 1.5, 4), (1.5, .5, 5), (2, 2, 6)], [(0, 1, 7), (1, .5, 6), (1.5, .5, 5), (2, 1.8, 4)],
        [(0, 1.5, 6), (1.5, .5, 7), (2, 1, 9), (3, 1, 7)], [(0, .5, 6), (.5, .5, 5), (1, 2.7, 6)],
        [(0, 1.5, 9), (1.5, .5, 10), (2, 1, 9), (3, 1, 7)], [(0, 1, 6), (1, .5, 7), (1.5, .5, 6), (2, 1.8, 5)],
        [(0, 1, 4), (1, 1, 6), (2, .5, 7), (2.5, .5, 6), (3, 1, 5)], [(0, .5, 3), (.5, 3.2, 4)],
    ]
    bass = [-1, -1, 2, 2, -1, 1, 0, -1]
    lead = [(bar * 4 + b, held, d) for bar in range(bars) for b, held, d in phrases[bar % 8]]
    layers = [(0, .06, sing(lead, beat, ERHU, .05, own))]
    for bar in range(bars):
        at, second, low = bar * 4 * beat, bar >= 8, bass[bar % 8]
        # 古箏分解和弦不斷往前推；第二遍改成高八度的十六分音
        for step, d in enumerate((0, 2, 4, 2, 5, 4, 2, 4)):
            layers.append((at + step * .5 * beat, .3, pluck(note(low + 5 + d - 1), 1.1, .35, own)))
            if second and step % 2:
                layers.append((at + (step + .5) * .5 * beat, .13, pluck(note(low + 10 + d), .8, .3, own)))
        for b in (0, 1.5, 3) if second else (0, 2.5):
            layers.append((at + b * beat, .75, pluck(note(low, 98.0), 2.2, .12, own)))
        for b in (0, 2.5):
            layers.append((at + b * beat, .35, sweep(.4, 130, 58, 30) * np.exp(-seconds(.4) * 10)))
        for b in (1, 3):
            layers.append((at + b * beat, .1, bell(.12, 480, [(1, 1), (2.3, .3)], 45)))
        if bar % 8 == 0:
            layers.append((at, .25, bell(3, 98, GONG, 1.8)))
    loop("night", beat * 4 * bars, layers, 3)


def stream():
    """水邊、水底、雪地與竹林的配樂：以商音為主，笛子主奏，古箏的十六分音像流水。長度與速度必須和 music 相同。"""
    beat, bars = 60 / 104, 16
    own = np.random.default_rng(53)
    phrases = [
        [(0, 2.5, 6), (2.5, .5, 7), (3, 1, 8)], [(0, 1, 9), (1, .5, 8), (1.5, 2, 6)],
        [(0, 1.5, 8), (1.5, .5, 9), (2, 1, 11), (3, 1, 9)], [(0, .5, 8), (.5, .5, 9), (1, 2.6, 8)],
        [(0, 1.5, 11), (1.5, .5, 12), (2, 1, 11), (3, 1, 9)], [(0, 1, 8), (1, .5, 9), (1.5, .5, 8), (2, 1.6, 6)],
        [(0, 1, 5), (1, 1, 6), (2, .5, 8), (2.5, .5, 7), (3, 1, 5)], [(0, 3, 6)],
    ]
    bass = [1, -1, 3, 1, 4, 3, 0, 1]
    # 第二遍的前四小節笛子休息，換古箏奏同一段，聽起來像對答
    lead = [(bar * 4 + b, held, d) for bar in range(bars) if not 8 <= bar < 12 for b, held, d in phrases[bar % 8]]
    layers = [(0, .085, sing(lead, beat, FLUTE, .1, own))]
    for bar in range(bars):
        at, answer, low = bar * 4 * beat, 8 <= bar < 12, bass[bar % 8]
        # 一起一伏的流水，每拍的頭一個音稍重
        for step, d in enumerate((0, 2, 4, 5, 7, 5, 4, 2) * 2):
            layers.append((at + step * .25 * beat, .2 if step % 4 == 0 else .11, pluck(note(low + 5 + d), .9, .3, own)))
        if answer:
            for b, held, d in phrases[bar % 8]:
                layers.append((at + b * beat, .55, pluck(note(d), 2.4, .5, own)))
                if held >= 1.5:  # 長音輪指
                    layers += [(at + (b + .5 + i * .25) * beat, .2, pluck(note(d), .8, .4, own)) for i in range(int(held * 4) - 2)]
        for b in (0, 2.5):
            layers.append((at + b * beat, .65, pluck(note(low, 98.0), 2.4, .12, own)))
        layers.append((at, .3, sweep(.4, 120, 60, 30) * np.exp(-seconds(.4) * 10)))
        for b in (1, 2, 3.5):
            layers.append((at + b * beat, .07, bell(.1, 900, [(1, 1), (2.3, .3)], 55)))
        if bar % 4 == 0:
            layers.append((at, .07, bell(3, 784, CHIME, 1.6)))
    loop("stream", beat * 4 * bars, layers, 3, .58)


def fair():
    """市集、戲台與節慶場地的配樂：嗩吶和古箏一問一答，底下是鑼鼓。長度與速度必須和 music 相同。用自己的亂數。"""
    beat, bars = 60 / 104, 16
    own = np.random.default_rng(89)
    dong, qiang = luogu(own)
    phrases = [
        [(0, .5, 5), (.5, .5, 7), (1, 1, 8), (2, .5, 7), (2.5, .5, 8), (3, 1, 9)], [(0, .5, 8), (.5, .5, 7), (1, .5, 5), (1.5, .5, 7), (2, 1.6, 5)],
        [(0, .5, 5), (.5, .5, 7), (1, 1, 8), (2, .5, 9), (2.5, .5, 10), (3, 1, 9)], [(0, .5, 8), (.5, .5, 9), (1, .5, 8), (1.5, .5, 7), (2, 1.6, 8)],
        [(0, 1.5, 10), (1.5, .5, 9), (2, .5, 8), (2.5, .5, 9), (3, 1, 7)], [(0, 1.5, 9), (1.5, .5, 8), (2, .5, 7), (2.5, .5, 8), (3, 1, 5)],
        [(0, .5, 5), (.5, .5, 7), (1, .5, 8), (1.5, .5, 9), (2, .5, 8), (2.5, .5, 7), (3, 1, 6)], [(0, .5, 5), (.5, .5, 4), (1, 2.4, 5)],
    ]
    bass = [0, 0, 3, 3, 0, 2, 1, 0]
    # 第二遍的前四小節換古箏接話，嗩吶一直響會膩
    lead = [(bar * 4 + b, held, d) for bar in range(bars) if not 8 <= bar < 12 for b, held, d in phrases[bar % 8]]
    layers = [(0, .042, sing(lead, beat, SUONA, .03, own))]
    for bar in range(bars):
        at, answer, low = bar * 4 * beat, 8 <= bar < 12, bass[bar % 8]
        for b, held, d in phrases[bar % 8]:
            layers.append((at + b * beat, .5 if answer else .22, pluck(note(d), 1.6, .55, own)))
            if answer:
                layers.append((at + (b + .25) * beat, .22, pluck(note(d + 5), .9, .4, own)))
        # 反拍的和弦讓它跳起來
        for b in (.5, 1.5, 2.5, 3.5):
            layers += [(at + b * beat, .15, pluck(note(low + 5 + d), .5, .4, own)) for d in (0, 2)]
        for b in (0, 1.5, 2) if bar % 2 else (0, 2, 3.5):
            layers.append((at + b * beat, .6, pluck(note(low, 98.0), 1.8, .15, own)))
        # 咚、咚咚鏘；每四小節收一次「咚鏘咚鏘咚咚鏘」
        end = bar % 4 == 3
        for b, high in ((0, 120), (.5, 160), (1, 120), (2, 120), (2.5, 160)) if end else ((0, 120), (1, 160), (1.5, 160), (3, 160)):
            layers.append((at + b * beat, .2, dong(high)))
        for b in (1.5, 3) if end else (2,):
            layers.append((at + b * beat, .17 if end else .11, qiang()))
    loop("fair", beat * 4 * bars, layers, 3, .44)


def luogu(own):
    """鑼鼓的兩種聲音：「咚」與「鏘」。"""
    env = lambda n, k: np.exp(-seconds(n) * k)
    noise = lambda n: own.uniform(-1, 1, int(n * RATE))

    def dong(high):
        return mix(.4, (0, 1, sweep(.4, high * 1.9, high, 40) * env(.4, 13)), (0, .35, lowpass(noise(.04), 2500) * env(.04, 90)))

    def qiang():
        """小鑼尾音往上翹，再疊一片鈸。"""
        hiss = noise(.35)
        return mix(.7, (0, .55, sweep(.7, 560, 640, 9) * env(.7, 8)), (0, .3, bell(.7, 640, GONG, 7)), (0, .3, (hiss - lowpass(hiss, 4500)) * env(.35, 14)))

    return dong, qiang


def home():
    """主頁與大廳的配樂：慢板，笛子主奏，古箏只點幾個音。"""
    length, layers = homely(60 / 69)
    loop("home", length, layers, 3, .45)


def feast():
    """過年那幾天的主頁配樂：同一首曲子奏快一點，加上咚咚鏘的鑼鼓。用自己的亂數。"""
    beat = 60 / 92
    length, layers = homely(beat)
    dong, qiang = luogu(np.random.default_rng(73))

    # 咚咚鏘、咚咚鏘、咚鏘咚鏘咚咚鏘，四小節一輪
    drums = [0, 1, 4, 5, 8, 10, 12, 12.5, 13]
    gongs = [2, 6, 9, 11, 14]
    for bar in range(0, 12, 4):
        # 笛子休息的最後四小節換鑼鼓當主角
        loud = 1 if bar == 8 else .6
        for b in drums:
            layers.append(((bar * 4 + b) * beat, .34 * loud, dong(150 if b % 4 == 0 else 190)))
        for b in gongs:
            layers.append(((bar * 4 + b) * beat, (.3 if b < 14 else .4) * loud, qiang()))
    loop("feast", length, layers, 3, .45)


def homely(beat):
    """主頁曲子的長度與各聲部。"""
    bars = 12
    own = np.random.default_rng(52)
    phrases = [
        [(0, 2, 7), (2, 1, 8), (3, 1, 9)], [(0, 3.4, 7)],
        [(0, 1.5, 9), (1.5, .5, 10), (2, 1, 9), (3, 1, 8)], [(0, 3.4, 5)],
        [(0, 1, 5), (1, 1, 7), (2, 1.5, 8), (3.5, .5, 7)], [(0, 1, 5), (1, 2.4, 4)],
        [(0, 1.5, 3), (1.5, .5, 4), (2, 1, 5), (3, 1, 7)], [(0, 3.4, 5)],
        # 最後四小節笛子休息，只留古箏，循環時才有喘息
        [], [], [], [],
    ]
    chords = [(0, 3, 5, 7), (0, 2, 5, 9), (3, 5, 8, 10), (0, 3, 5, 9), (4, 7, 9, 12), (4, 6, 9, 11), (3, 6, 8, 10), (0, 3, 5, 7),
              (4, 7, 9, 12), (3, 5, 8, 10), (1, 4, 6, 8), (0, 3, 5, 10)]
    lead = [(bar * 4 + b, held, d) for bar in range(bars) for b, held, d in phrases[bar]]
    layers = [(0, .08, sing(lead, beat, FLUTE, .1, own))]
    for bar in range(bars):
        at, chord = bar * 4 * beat, chords[bar]
        for i, d in enumerate(chord):
            layers.append((at + (i * .5 if bar % 2 == 0 else i) * beat, .4, pluck(note(d), 3, .3, own)))
        layers.append((at, .5, pluck(note(chord[0], 98.0), 3.5, .1, own)))
        if not phrases[bar]:
            layers.append((at + 2.5 * beat, .3, pluck(note(chord[2] + 5), 2.5, .4, own)))
        if bar % 4 == 0:
            layers.append((at, .1, bell(4, 392, CHIME, 1)))
    return beat * 4 * bars, layers


def ambience():
    """各場地的環境聲，十二秒循環。"""
    length = 12
    own = np.random.default_rng(61)
    t = seconds(length)
    hiss = lambda: own.uniform(-1, 1, len(t))

    def swell(*waves):
        """起伏：週期都能整除總長，循環接點才連續。waves 為 (每輪幾次, 幅度, 相位)。"""
        return 1 + sum(a * np.sin(2 * np.pi * n * t / length + p) for n, a, p in waves)

    def scatter(count, gain, make):
        return [(own.uniform(0, length), gain * own.uniform(.4, 1), make()) for _ in range(count)]

    # 雨：細密的底噪加上近處的水滴
    def drop():
        f = own.uniform(900, 2600)
        return sweep(.06, f, f * 1.5, 40) * np.exp(-seconds(.06) * 90)
    noise = hiss()
    rain = (lowpass(noise, 7000) - lowpass(noise, 900)) * swell((1, .12, 0), (3, .08, 1))
    ambient("rain", length, [(0, .5, rain), *scatter(150, .5, drop)], .065)

    # 山風：幾段頻帶各自起伏，聽起來才像陣風而不是白噪音
    wind = 0
    for low, high, gain, waves in ((90, 260, 1, ((1, .5, 0), (2, .3, 2))), (300, 620, .55, ((2, .6, 1), (3, .35, 4))), (800, 1300, .22, ((1, .6, 3), (4, .35, 0)))):
        noise = hiss()
        band = lowpass(lowpass(noise, high), high) - lowpass(lowpass(noise, low), low)
        wind = wind + gain * band / band.std() * swell(*waves)
    ambient("wind", length, [(0, 1, wind)])

    # 蟲鳴：兩隻蟋蟀輪流叫，底下一層很輕的夜風
    def cricket(base):
        chirp = np.sin(2 * np.pi * base * seconds(.045)) * np.hanning(len(seconds(.045)))
        return mix(.3, *((i * .062, 1, chirp) for i in range(4)))
    noise = hiss()
    layers = [(0, .12, lowpass(noise, 500) / lowpass(noise, 500).std())]
    for base, every, start, gain in ((4300, .8, 0, .5), (3750, 1.5, .35, .35)):
        layers += [(start + i * every, gain * own.uniform(.7, 1), cricket(base)) for i in range(int(length / every)) if own.random() < .8]
    ambient("crickets", length, layers)

    # 鳥叫：幾聲一組的滑音，疏疏落落
    def bird():
        base = own.uniform(2300, 3600)
        calls = [(i * own.uniform(.13, .17), own.uniform(.6, 1), sweep(.1, base * own.uniform(1.1, 1.35), base * own.uniform(.85, 1), 25) * np.hanning(len(seconds(.1)))) for i in range(own.integers(2, 6))]
        return mix(1.1, *calls)
    noise = hiss()
    ambient("birds", length, [(0, .1, lowpass(noise, 700) / lowpass(noise, 700).std()), *scatter(11, .8, bird)])

    # 火堆：低沉的轟轟聲加上劈啪
    def crackle():
        return lowpass(own.uniform(-1, 1, int(.03 * RATE)), 5000) * np.exp(-seconds(.03) * own.uniform(150, 500))
    noise = hiss()
    roar = lowpass(noise, 240)
    ambient("fire", length, [(0, .16, roar / roar.std() * swell((2, .25, 0), (5, .2, 1))), *scatter(110, 1.3, crackle)])


def deep():
    """海底：低沉的水聲慢慢起伏，偶爾冒一串氣泡。"""
    length = 12
    own = np.random.default_rng(83)
    t = seconds(length)
    noise = own.uniform(-1, 1, len(t))
    low = lowpass(lowpass(noise, 320), 320)
    swell = 1 + .35 * np.sin(2 * np.pi * t / length) + .2 * np.sin(2 * np.pi * 3 * t / length + 1)

    def bubbles():
        # 氣泡越往上越小，音高跟著往上
        base = own.uniform(320, 620)
        return mix(1.2, *((i * own.uniform(.07, .12), own.uniform(.5, 1), sweep(.07, base * (1 + i * .12), base * (1.5 + i * .12), 20) * np.hanning(len(seconds(.07)))) for i in range(own.integers(3, 8))))
    ambient("deep", length, [(0, .5, low / low.std() * swell), *((own.uniform(0, length), own.uniform(1.2, 2.4), bubbles()) for _ in range(14))])


def ambient(name, length, layers, level=.1):
    """環境聲統一成相同的平均響度，峰值太高的壓下來。"""
    x = mix(length + 2, *layers)
    n = int(length * RATE)
    # 頻域濾波的底噪本來就首尾相接，只有零星聲響的尾音要疊回開頭
    x[:len(x) - n] += x[n:]
    x = x[:n]
    x = np.tanh(x / x.std() * level / .5) * .5
    tmp = OUT / f"{name}.tmp.wav"
    write(tmp, x, np.abs(x).max())
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", tmp, "-c:a", "libvorbis", "-q:a", "2", OUT / f"{name}.ogg"], check=True)
    tmp.unlink()


def loop(name, length, layers, quality, peak=.7):
    """混成無縫循環：超出結尾的尾音疊回開頭。"""
    x = mix(length + 4, *layers)
    n = int(length * RATE)
    x[:len(x) - n] += x[n:]
    x = x[:n]
    tmp = OUT / f"{name}.tmp.wav"
    write(tmp, x, peak)
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", tmp, "-c:a", "libvorbis", "-q:a", str(quality), OUT / f"{name}.ogg"], check=True)
    tmp.unlink()



def shadow():
    """皮影師的分影：兩下梆子，後面跟著一聲滑開的回音，像有兩個人。用自己的亂數。"""
    own = np.random.default_rng(53)
    env = lambda n, k: np.exp(-seconds(n) * k)
    clap = lambda pitch: mix(.12, (0, 1, sweep(.12, pitch * 1.2, pitch, 50) * env(.12, 45)), (0, .4, lowpass(own.uniform(-1, 1, int(.05 * RATE)), 5000) * env(.05, 90)))
    save("skill_shadow", mix(.6, (0, 1, clap(980)), (.11, .7, clap(1240)), (.1, .5, sweep(.4, 520, 780, 5) * env(.4, 8)), (.17, .3, sweep(.4, 540, 800, 5) * env(.4, 8))), .5)


def stamp():
    """蓋章：木印落在紙上的一記悶響，前面一點紙聲，後面是桌面的餘震。用自己的亂數。"""
    own = np.random.default_rng(67)
    env = lambda n, k: np.exp(-seconds(n) * k)
    paper = lowpass(own.uniform(-1, 1, int(.07 * RATE)), 3500) * env(.07, 60)
    save("stamp", mix(.4, (0, .35, paper), (.05, 1, sweep(.3, 210, 95, 30) * env(.3, 16)), (.05, .5, sweep(.08, 900, 520, 60) * env(.08, 55)), (.05, .3, paper)), .6)


def lots():
    """搖籤筒：一把竹籤在筒裡沙沙碰撞，一秒後跳出一支，落在桌上清脆一聲。用自己的亂數。"""
    own = np.random.default_rng(83)
    env = lambda n, k: np.exp(-seconds(n) * k)
    def tap(pitch, length=.05, decay=70):
        grain = lowpass(own.uniform(-1, 1, int(length * RATE)), 5000) * env(length, decay * 1.6)
        return .7 * bell(length, pitch, [(1, 1), (2.7, .4)], decay) + .5 * grain
    # 與 LotCup 的晃動同速（每秒約 12 次到底），每次碰出好幾下，愈搖愈急
    clicks = [(at / 12.1 + own.uniform(0, .05), (.35 + .3 * at / 12) * own.uniform(.5, 1), tap(own.uniform(900, 1900))) for at in range(12) for _ in range(4)]
    save("lots", mix(1.45, *clicks, (1.0, .9, tap(1250, .16, 26)), (1.0, .5, sweep(.12, 520, 300, 30) * env(.12, 30)), (1.14, .35, tap(1420, .1, 40))), .5)


def more_shouts():
    """後來加的十二句喊話，順序同 Shouts.Lines。旋律跟著語氣走：逗人的跳著走、撤退往下跑、求救一高一低。用自己的亂數。"""
    own = np.random.default_rng(71)
    env = lambda n, k: np.exp(-seconds(n) * k)
    # 每個音是（起始秒, 音階）；ring 是每個音留多長，短的聽起來急
    phrase = lambda length, ring, *notes: mix(length, *[(at, 1, pluck(note(d), min(ring, length - at), .8, own)[:int(ring * RATE)] * env(min(ring, length - at), 1.2 / ring)) for at, d in notes])
    knock = sweep(.12, 520, 190, 40) * env(.12, 34)
    drum = sweep(.3, 190, 82, 22) * env(.3, 11)
    # 笑聲與哀嚎用滑音，帶一點泛音才不像電子錶
    voice = lambda length, start, end, decay: sweep(length, start, end, decay) + .35 * sweep(length, start * 2, end * 2, decay)
    swell = lambda n: np.sin(np.linspace(0, np.pi, int(n * RATE))) ** .7

    save("shout_catchme", phrase(.75, .3, (0, 8), (.1, 6), (.2, 8), (.3, 6), (.42, 10)), .4)
    save("shout_dontrun", mix(.5, (0, .7, knock), (.13, .7, knock), (0, 1, phrase(.5, .35, (0, 3), (.13, 3)))), .45)
    save("shout_together", mix(.75, (0, .8, drum), (.15, .8, drum), (.3, 1, drum), (0, .8, phrase(.75, .45, (0, 2), (.15, 4), (.3, 7)))), .5)
    save("shout_retreat", phrase(.6, .25, (0, 9), (.06, 8), (.12, 7), (.18, 6), (.24, 5), (.3, 4)), .52)
    save("shout_pretty", mix(.8, (0, 1, phrase(.8, .6, (0, 9), (.12, 12))), (.12, .3, bell(.6, 2093, CHIME, 7)), (.22, .22, bell(.5, 2637, CHIME, 8))), .52)
    save("shout_sorry", phrase(.9, .7, (0, 5), (.26, 3)), .38)
    save("shout_wait", phrase(.75, .3, (0, 6), (.17, 6), (.34, 6), (.44, 7)), .5)
    save("shout_help", mix(.75, *[(i * .18, 1, voice(.17, *((620, 930) if i % 2 == 0 else (930, 620)), 12) * swell(.17)) for i in range(4)]), .24)
    save("shout_haha", mix(.6, *[(i * .15, 1 - i * .12, voice(.13, 760 - i * 90, 430 - i * 60, 16) * swell(.13)) for i in range(3)]), .28)
    save("shout_noway", mix(.85, (0, .8, voice(.2, 500, 440, 10) * swell(.2)), (.24, 1, voice(.55, 440, 190, 5) * swell(.55))), .26)
    save("shout_spareme", phrase(.85, .22, (0, 5), (.08, 5), (.16, 5), (.24, 5), (.32, 5), (.44, 2)), .4)
    save("shout_again", mix(.85, (0, 1, phrase(.85, .4, (0, 5), (.12, 7), (.24, 5), (.36, 7), (.5, 10))), (.5, .5, drum)), .45)


def trades():
    """更夫倒更、蠱師埋蠱、木匠動土，以及踩破蠱罐、木牆被炸壞。用自己的亂數。"""
    own = np.random.default_rng(88)
    env = lambda n, k: np.exp(-seconds(n) * k)
    noise = lambda n: own.uniform(-1, 1, int(n * RATE))
    # 倒著放的鑼越來越響，收在一聲梆子上
    swell = (bell(.55, 294, GONG, 5) * env(.55, 2))[::-1]
    clap = mix(.14, (0, 1, sweep(.14, 1250, 1040, 50) * env(.14, 40)), (0, .4, lowpass(noise(.04), 5000) * env(.04, 90)))
    save("skill_rewind", mix(.75, (0, .7, swell), (.02, .35, sweep(.5, 260, 900, -2.2) * np.linspace(0, .6, int(.5 * RATE)) ** 2), (.55, 1, clap)), .5)
    # 兩下撥土，再冒三個泡
    dig = lambda n: (lowpass(noise(n), 1500) - lowpass(noise(n), 250)) * np.sin(np.linspace(0, np.pi, int(n * RATE))) ** 1.5
    bubble = lambda f: sweep(.09, f, f * 1.9, 18) * np.sin(np.linspace(0, np.pi, int(.09 * RATE)))
    save("skill_bury", mix(.62, (0, 1, dig(.13)), (.15, .8, dig(.12)), (.3, .45, bubble(320)), (.39, .4, bubble(430)), (.49, .35, bubble(560))), .28)
    # 木槌兩下，第二下較重
    knock = lambda f, n=.2: mix(n, (0, 1, sweep(n, f * 1.5, f, 45) * env(n, 26)), (0, .5, sweep(n, f * 2.7, f * 2.5, 45) * env(n, 45)), (0, .5, lowpass(noise(.03), 3500) * env(.03, 110)))
    save("skill_build", mix(.42, (0, .75, knock(330)), (.17, 1, knock(262, .24))), .55)
    # 陶罐喀地裂開，冒出一口蠱氣，接著一串蠱蟲窸窣爬開
    puff = noise(.45)
    # 另用一組亂數，後面木屑的聲音才不會跟著變
    bugs = np.random.default_rng(89)
    crack = mix(.1, (0, 1, sweep(.1, 720, 380, 40) * env(.1, 38)), (0, .6, sweep(.1, 1530, 1210, 40) * env(.1, 60)), (0, .5, lowpass(bugs.uniform(-1, 1, int(.02 * RATE)), 6000) * env(.02, 150)))
    tick = lambda: (lambda n: n - lowpass(n, 3000))(bugs.uniform(-1, 1, int(.012 * RATE))) * env(.012, 260)
    skitter = [(.07 + i * .028 + bugs.uniform(0, .015), .55 * .92 ** i, tick()) for i in range(11)]
    save("gu_jar", mix(.5, (0, .55, crack), (.03, .75, (lowpass(puff, 3800) - lowpass(puff, 600)) * env(.45, 9)), *skitter), .5)
    # 木板斷裂：一聲悶響與散落的碎片
    chips = [(.03 + i * .055 + own.uniform(0, .03), .55 * .82 ** i, knock(own.uniform(420, 900), .1)) for i in range(7)]
    save("splinter", mix(.6, (0, 1, knock(150, .25)), (0, .7, lowpass(noise(.09), 6000) * env(.09, 45)), *chips), .6)


def bowl():
    """聚寶盆：搶到時銅盆一響、錢嘩啦啦落進去；掉到地上時盆子轉著圈越轉越快才停。"""
    own = np.random.default_rng(97)
    metal = [(1, 1), (2.32, .5), (3.9, .3), (5.6, .15)]
    coins = [(.05 + i * .045 + own.uniform(0, .015), .34 * .9 ** i, bell(.25, own.uniform(2400, 3900), [(1, 1), (1.47, .6)], 26)) for i in range(11)]
    save("bowl", mix(.9, (0, 1, bell(.9, 392, metal, 5)), (.12, .5, bell(.7, 587, metal, 6)), *coins), .5)
    # 每次碰地的間隔越來越短，聲音也越來越輕
    at, gap, knocks = 0, .16, []
    for i in range(12):
        knocks.append((at, .85 ** i, bell(.3, 330 * (1 + .04 * (i % 2)), metal, 20)))
        at += gap
        gap *= .8
    save("bowl_drop", mix(1, *knocks), .45)


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    effects()
    music()
    shouts()
    splash()
    drafts()
    rush()
    night()
    stream()
    fair()
    home()
    ambience()
    deep()
    footsteps()
    weather_steps()
    wooden_steps()
    topple()
    verdicts()
    cues()
    scored()
    arena()
    spring()
    shadow()
    trades()
    cloud()
    stamp()
    lots()
    more_shouts()
    feast()
    blasts()
    bowl()
