#!/bin/bash
# 匯出安卓版 APK。
#   tools/export_android.sh 輸出.apk [CPU]
# CPU 預設 arm64-v8a（手機），x86_64 給模擬器測試用。
# 需要 ANDROID_HOME（或 ANDROID_SDK_ROOT）、Java 17 以上、Python 3 與安卓的匯出範本。
# 簽章用 LUCKFALL_KEYSTORE（檔案路徑）、LUCKFALL_KEYSTORE_PASSWORD 與 LUCKFALL_KEYSTORE_ALIAS（預設 luckfall）；
# 金鑰本身的密碼要和檔案的密碼相同。沒給就臨時做一把，
# 那種 APK 可以安裝，但和正式版的簽章不同，不能互相覆蓋更新。
set -euo pipefail
cd "$(dirname "$0")/.."
out=$(realpath -m "$1") cpu=${2:-arm64-v8a}
sdk=${ANDROID_HOME:-${ANDROID_SDK_ROOT:?要設定 ANDROID_HOME}}
java=${JAVA_HOME:-$(dirname "$(dirname "$(readlink -f "$(command -v java)")")")}
temp=$(mktemp -d)
cp export_presets.cfg "$temp/presets"
trap 'cp "$temp/presets" export_presets.cfg; rm -rf "$temp"' EXIT

if [ -z "${LUCKFALL_KEYSTORE:-}" ]; then
  echo "沒有正式的簽章金鑰，臨時做一把"
  LUCKFALL_KEYSTORE=$temp/temporary.keystore LUCKFALL_KEYSTORE_PASSWORD=temporary LUCKFALL_KEYSTORE_ALIAS=luckfall
  "$java/bin/keytool" -genkeypair -keystore "$LUCKFALL_KEYSTORE" -storepass temporary -alias luckfall -keyalg RSA -keysize 2048 -validity 365 -dname "CN=Luckfall Test" 2> /dev/null
fi
export GODOT_ANDROID_KEYSTORE_RELEASE_PATH=$LUCKFALL_KEYSTORE GODOT_ANDROID_KEYSTORE_RELEASE_USER=${LUCKFALL_KEYSTORE_ALIAS:-luckfall} GODOT_ANDROID_KEYSTORE_RELEASE_PASSWORD=$LUCKFALL_KEYSTORE_PASSWORD

# SDK 與 Java 的位置只能寫在編輯器設定裡；已經有設定就不動
settings=${XDG_CONFIG_HOME:-$HOME/.config}/godot/editor_settings-4.8.tres
if ! grep -qs android_sdk_path "$settings"; then
  mkdir -p "$(dirname "$settings")"
  printf '[gd_resource type="EditorSettings" format=3]\n\n[resource]\nexport/android/java_sdk_path = "%s"\nexport/android/android_sdk_path = "%s"\n' "$java" "$sdk" > "$settings"
fi

# 安卓以 version/code 判斷新舊，由版本號換算：1.2.3 是 10203
IFS=. read -r major minor patch < <(sed -n 's#^config/version="\(.*\)"#\1#p' project.godot)
sed -i "s#^version/code=.*#version/code=$((major * 10000 + minor * 100 + patch))#; s#^architectures/\(.*\)=.*#architectures/\1=false#; s#^architectures/$cpu=.*#architectures/$cpu=true#" export_presets.cfg
# 換過 configChanges 的範本，見 steady_android_template.py
python3 tools/steady_android_template.py "${XDG_DATA_HOME:-$HOME/.local/share}/godot/export_templates/$(godot --version | sed 's/\.official.*//')/android_release.apk" "$temp/template.apk"
sed -i "s#^gradle_build/use_gradle_build=.*#&\ncustom_template/release=\"$temp/template.apk\"#" export_presets.cfg
mkdir -p "$(dirname "$out")"
rm -f "$out"
godot --headless --export-release Android "$out" 2>&1 | grep -v "^ADDING\|first_scan"
test -s "$out"
rm -f "$out.idsig"
