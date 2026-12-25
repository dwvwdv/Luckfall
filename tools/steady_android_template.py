"""做一份不會被系統重建畫面的安卓匯出範本。

    python3 tools/steady_android_template.py 原本的.apk 新的.apk

手機換桌布配色之類的設定時，系統會關掉畫面重建一個；Godot 的畫面一關，整個遊戲就跟著結束。
AndroidManifest 的 configChanges 列出「不必重建」的變動，Godot 的範本少列了幾種，
而匯出設定沒有這一項，所以直接改範本裡編譯過的那個數字。
"""
import struct
import sys
import zipfile

LISTED = 0x50003FF4
# 電信業者、觸控螢幕、螢幕色域、語法性別、系統配色與資源（assetsPaths）
ALL = LISTED | 0x0001 | 0x0002 | 0x0008 | 0x4000 | 0x8000 | 0x80000000

source, target = sys.argv[1:]
with zipfile.ZipFile(source) as old, zipfile.ZipFile(target, "w") as new:
    for item in old.infolist():
        data = old.read(item)
        if item.filename == "AndroidManifest.xml":
            before = struct.pack("<I", LISTED)
            # Godot 換版後數字可能不同，要重新確認，不能悄悄略過
            if data.count(before) != 1:
                sys.exit("範本的 configChanges 和預期不同")
            data = data.replace(before, struct.pack("<I", ALL))
        new.writestr(item, data)
