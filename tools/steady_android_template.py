"""做一份奪運用的安卓匯出範本。

    python3 tools/steady_android_template.py 原本的.apk 新的.apk

匯出設定沒有這幾項，所以直接改範本裡編譯過的 AndroidManifest：

一、手機換桌布配色之類的設定時，系統會關掉畫面重建一個；Godot 的畫面一關，整個遊戲就跟著結束。
configChanges 列出「不必重建」的變動，Godot 的範本少列了幾種，這裡補齊。

二、讓瀏覽器點 luckfall://join/房號@伺服器 就打開遊戲，讀取的地方在 client/Handheld.cs。

三、遊戲開著時點連結要切回原本那一個。Godot 用的 singleInstancePerTask 安卓 12 才有，更舊的手機會再開一個，
遊戲就整個重來，所以改成每一版都認得的 singleTask。
"""
import struct
import sys
import zipfile

LISTED = 0x50003FF4
# 電信業者、觸控螢幕、螢幕色域、語法性別、系統配色與資源（assetsPaths）
ALL = LISTED | 0x0001 | 0x0002 | 0x0008 | 0x4000 | 0x8000 | 0x80000000

STRINGS, ATTRIBUTE_IDS, START, END = 0x0001, 0x0180, 0x0102, 0x0103
SCHEME = 0x01010027  # android:scheme 的編號
NONE = 0xFFFFFFFF
PER_TASK, SINGLE_TASK = 4, 2  # android:launchMode


def add_link(manifest):
    """在打開遊戲的入口（GodotAppLauncher）多加一段 intent-filter，並讓遊戲只開一個。"""
    chunks, at = [], 8
    while at < len(manifest):
        kind, _, size = struct.unpack_from("<HHI", manifest, at)
        chunks.append((kind, manifest[at:at + size]))
        at += size
    (first, pool), (second, ids) = chunks[:2]
    if (first, second) != (STRINGS, ATTRIBUTE_IDS):
        sys.exit("範本的 AndroidManifest 和預期不同")

    words, wide = read_strings(pool)
    # 前面幾個字串依序對應屬性的編號，新屬性只能插在那一段的最後，後面的字串都往後移一格
    known = (len(ids) - 8) // 4
    words.insert(known, "scheme")
    ids = struct.pack("<HHI", ATTRIBUTE_IDS, 8, len(ids) + 4) + ids[8:] + struct.pack("<I", SCHEME)

    def moved(index):
        return index if index == NONE or index < known else index + 1

    def number(word):
        if word not in words:
            words.append(word)
        return words.index(word)

    space = number("http://schemas.android.com/apk/res/android")

    def tag(name, line, attributes=()):
        body = struct.pack("<IIIIHHHHHH", line, NONE, NONE, number(name), 20, 20, len(attributes), 0, 0, 0)
        for key, value in attributes:
            body += struct.pack("<IIIHBBI", space, number(key), number(value), 8, 0, 3, number(value))
        opened = struct.pack("<HHI", START, 16, 8 + len(body)) + body
        return opened, struct.pack("<HHIIIII", END, 16, 24, line, NONE, NONE, number(name))

    body, launcher, added, single = [], False, 0, 0
    for kind, chunk in chunks[2:]:
        chunk = bytearray(chunk)
        shift(chunk, kind, moved)
        if kind == START:
            count = struct.unpack_from("<H", chunk, 28)[0]
            values = [struct.unpack_from("<I", chunk, 36 + 20 * i + 8)[0] for i in range(count)]
            if number("com.godot.game.GodotAppLauncher") in values:
                launcher = True
            for at in range(36, 36 + 20 * count, 20):
                if words[struct.unpack_from("<I", chunk, at + 4)[0]] == "launchMode" and struct.unpack_from("<I", chunk, at + 16)[0] == PER_TASK:
                    struct.pack_into("<I", chunk, at + 16, SINGLE_TASK)
                    single += 1
        if launcher and kind == END and words[struct.unpack_from("<I", chunk, 20)[0]] == "activity-alias":
            line = struct.unpack_from("<I", chunk, 8)[0]
            outer = tag("intent-filter", line)
            body.append(outer[0])
            for name, attributes in (("action", [("name", "android.intent.action.VIEW")]),
                                     ("category", [("name", "android.intent.category.DEFAULT")]),
                                     ("category", [("name", "android.intent.category.BROWSABLE")]),
                                     ("data", [("scheme", "luckfall")])):
                body += tag(name, line, attributes)
            body.append(outer[1])
            launcher, added = False, added + 1
        body.append(bytes(chunk))
    if added != 1:
        sys.exit("範本裡找不到打開遊戲的入口")
    if single != 1:
        sys.exit("範本的 launchMode 和預期不同")
    inside = write_strings(words, wide) + ids + b"".join(body)
    return manifest[:4] + struct.pack("<I", 8 + len(inside)) + inside


def shift(chunk, kind, moved):
    """把一段裡所有指向字串的編號換成新的。"""
    places = [12, 16, 20]  # 註解，以及命名空間與名稱（或前綴與網址）
    if kind == START:
        for i in range(struct.unpack_from("<H", chunk, 28)[0]):
            at = 36 + 20 * i
            places += [at, at + 4, at + 8]
            if chunk[at + 15] == 3:  # 值是字串
                places.append(at + 16)
    elif kind not in (0x0100, 0x0101, END):
        sys.exit(f"範本的 AndroidManifest 有沒看過的內容：{kind:#x}")
    for at in places:
        struct.pack_into("<I", chunk, at, moved(struct.unpack_from("<I", chunk, at)[0]))


def read_strings(pool):
    count, styles, flags, start = struct.unpack_from("<IIII", pool, 8)
    if styles:
        sys.exit("範本的字串帶有樣式，和預期不同")
    wide, words = not flags & 0x100, []
    for offset in struct.unpack_from(f"<{count}I", pool, 28):
        at = start + offset
        if wide:
            size = struct.unpack_from("<H", pool, at)[0]
            words.append(pool[at + 2:at + 2 + size * 2].decode("utf-16-le"))
        else:
            at += 2 if pool[at] & 0x80 else 1
            size, at = (pool[at] & 0x7F) << 8 | pool[at + 1] if pool[at] & 0x80 else pool[at], at + (2 if pool[at] & 0x80 else 1)
            words.append(pool[at:at + size].decode())
    return words, wide


def write_strings(words, wide):
    data, offsets = b"", []
    for word in words:
        offsets.append(len(data))
        if wide:
            data += struct.pack("<H", len(word)) + word.encode("utf-16-le") + b"\0\0"
        else:
            size = len(word.encode())
            if size > 127:
                sys.exit("範本的字串太長，和預期不同")
            data += bytes([len(word), size]) + word.encode() + b"\0"
    data += b"\0" * (-len(data) % 4)
    start = 28 + 4 * len(words)
    return struct.pack("<HHIIIIII", STRINGS, 28, start + len(data), len(words), 0, 0 if wide else 0x100, start, 0) + struct.pack(f"<{len(words)}I", *offsets) + data


source, target = sys.argv[1:]
with zipfile.ZipFile(source) as old, zipfile.ZipFile(target, "w") as new:
    for item in old.infolist():
        data = old.read(item)
        if item.filename == "AndroidManifest.xml":
            before = struct.pack("<I", LISTED)
            # Godot 換版後數字可能不同，要重新確認，不能悄悄略過
            if data.count(before) != 1:
                sys.exit("範本的 configChanges 和預期不同")
            data = add_link(data.replace(before, struct.pack("<I", ALL)))
        new.writestr(item, data)
