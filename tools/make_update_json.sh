#!/bin/sh
# 產生自動更新要讀的 update.json，和安裝檔放在同一個資料夾。
#   tools/make_update_json.sh 版本 安裝檔所在的資料夾
set -eu
version=$1 dir=$2
protocol=$(sed -n 's/.*public const byte Version = \([0-9]*\);.*/\1/p' "$(dirname "$0")/../shared/Net/Wire.cs")
test -n "$protocol"
file() { printf '"%s":{"name":"%s","size":%s,"sha256":"%s"}' "$1" "$2" "$(stat -c %s "$dir/$2")" "$(sha256sum "$dir/$2" | cut -c1-64)"; }
# 安卓版要有簽章金鑰才做得出來，沒有就不列
android= apk=Luckfall-$version-android.apk
[ ! -e "$dir/$apk" ] || android=,$(file android "$apk")
printf '{"version":"%s","protocol":%s,"files":{%s,%s%s}}\n' "$version" "$protocol" \
  "$(file windows "Luckfall-$version-windows.zip")" "$(file linux "Luckfall-$version-linux.tar.gz")" "$android" > "$dir/update.json"
cat "$dir/update.json"
