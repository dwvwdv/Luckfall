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


def pluck(freq, length, bright=.5):
    """Karplus–Strong 撥弦，近似古箏。以整個週期為單位計算，再重新取樣到準確音高。"""
    period = max(2, round(RATE / freq))
    buf = lowpass(rng.uniform(-1, 1, period), 1500 + 6000 * bright)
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


def loop(name, length, layers, quality):
    """混成無縫循環：超出結尾的尾音疊回開頭。"""
    x = mix(length + 4, *layers)
    n = int(length * RATE)
    x[:len(x) - n] += x[n:]
    x = x[:n]
    tmp = OUT / f"{name}.tmp.wav"
    write(tmp, x, .7)
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", tmp, "-c:a", "libvorbis", "-q:a", str(quality), OUT / f"{name}.ogg"], check=True)
    tmp.unlink()


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    effects()
    music()
    shouts()
    splash()
    drafts()
    rush()
