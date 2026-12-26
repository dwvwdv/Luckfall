#!/bin/bash
# 在已經開機的安卓模擬器上實際玩一次，由 CI 執行。
#   tests/android.sh x86_64.apk 截圖資料夾
# 需要 adb，以及可以執行這個專案的 godot（當伺服器）。
set -eu
apk=$1 shots=$2
app=com.lazyrhythm.luckfall
mkdir -p "$shots"
launch() { # 參數以逗號隔開
  adb shell am force-stop $app
  adb logcat -c
  if [ -n "${1:-}" ]; then adb shell am start -W -n $app/com.godot.game.GodotApp --esa command_line_params "$1"; else adb shell am start -W -n $app/com.godot.game.GodotAppLauncher; fi
}
log() { adb logcat -d -s godot:V AndroidRuntime:E DEBUG:F DOTNET:V; }
wait_for() { # 字樣 秒數
  for _ in $(seq "$2"); do ! log | grep -q "$1" || return 0; sleep 1; done
  echo "等不到「$1」"; log | tail -80
  echo "系統紀錄"; adb logcat -d -v time | grep -iE "luckfall|godot|ActivityManager|ActivityTaskManager|WindowManager|lowmemory|libc |vulkan|EGL" | tail -150; adb exec-out screencap -p > "$shots/failed.png"; return 1
}
# 模擬器的軟體繪圖裝不下 Godot 的 3D 著色器，這個 2D 遊戲用不到，不算錯
# 別的程式當掉也會寫進紀錄，只看遊戲自己的
clean() { ! log | awk 'NR==FNR { if ($6 ~ /^godot/) mine[$3]; next } $6 !~ /^AndroidRuntime/ || $3 in mine' <(log) - | grep -v "SceneShaderGLES3: Program linking failed\|ERROR: Method/function failed" | grep -E "ERROR|Exception|FATAL|檢查更新"; }
shot() { adb exec-out screencap -p > "$shots/$1.png"; }

adb install -r "$apk"
# 只有系統管理者能直接開內部的畫面，Godot 也只收那裡來的參數
adb root
adb wait-for-device
sdk=$(adb shell getprop ro.build.version.sdk | tr -d '\r')
adb shell settings put secure immersive_mode_confirmations confirmed
adb shell cmd package resolve-activity --brief $app
read -r wide tall < <(adb shell wm size | sed 's/.*: \([0-9]*\)x\([0-9]*\).*/\1 \2/' | tr -d '\r')
# 遊戲固定橫放，座標以介面的 720 高換算
[ "$wide" -gt "$tall" ] || { t=$wide; wide=$tall; tall=$t; }
at() { echo "$(($1 * tall / 720)) $(($2 * tall / 720))"; }
view=$((wide * 720 / tall))
echo "螢幕 ${wide}x$tall，介面寬 $view"

# 每一段都跑完才算總帳，一次看得到全部的問題
bad=0
part() { echo "$1"; "$2" & wait $! || { echo "沒過：$1"; bad=1; }; }

demo() {
launch "--,--demo,--seed=5,--speed=20,--quit-on-finish"
wait_for MATCH_FINISHED 180
clean
}

online() {
godot --headless -- --server --port=7800 --match-seconds=15 --quit-on-finish > server.log 2>&1 & server=$!
sleep 5
launch "--,--connect=10.0.2.2,--port=7800,--name=Phone,--demo,--quit-on-finish"
wait_for MATCH_FINISHED 120
clean
wait $server
cat server.log
}

# 從線上配對登入後端，等不到人就由電腦補位，再加密連進遊戲伺服器打完。10.0.2.2 是模擬器眼中的這台電腦
matched() {
. backend/.env
LUCKFALL_BACKEND_URL=http://127.0.0.1:7350 LUCKFALL_HTTP_KEY=$NAKAMA_HTTP_KEY LUCKFALL_TICKET_SECRET=$TICKET_SECRET LUCKFALL_PUBLIC_HOST=10.0.2.2 \
  timeout 240 godot --headless -- --server --port=7777 --match-seconds=15 --quit-on-finish > matched.log 2>&1 & server=$!
sleep 5
launch "--,--online=http://10.0.2.2:7350,--name=Phone,--demo,--ready-at=2,--quit-on-finish"
wait_for MATCH_FINISHED 180 || { cat matched.log; return 1; }
clean
wait $server
cat matched.log
}

fingers() {
launch
sleep 15
shot 1-menu
adb shell input tap $(at 236 385); sleep 4
shot 2-solo
adb shell input tap $(at $((view / 2 + 150)) 665); sleep 25 # 模擬器很慢，等倒數完
shot 3-start
adb shell input swipe $(at 170 560) $(at 250 560) 3000 & sleep 2
shot 4-walk
wait $!
adb shell input tap $(at $((view - 112)) 608); sleep 1
adb shell input tap $(at $((view - 282)) 632); sleep 1
shot 5-bomb
adb shell input keyevent BACK; sleep 2
shot 6-back
# 切出去再回來，還要停在暫停
adb shell input keyevent HOME; sleep 3
adb shell am start -n $app/com.godot.game.GodotAppLauncher; sleep 5
shot 7-resumed
sleep 15
shot 8-resumed-later
# 手機換了桌布配色，遊戲也要還在；剛開機時系統自己也會套一次
pid=$(adb shell pidof $app)
adb shell "settings put secure theme_customization_overlay_packages '{\"android.theme.customization.system_palette\":\"FF3300\",\"android.theme.customization.accent_color\":\"FF3300\",\"android.theme.customization.color_source\":\"preset\"}'"
sleep 12
test "$(adb shell pidof $app)" = "$pid" || { echo "換配色後遊戲被關掉"; adb logcat -d -b events | grep -E "configuration_changed|wm_relaunch|wm_finish|am_proc_died" | tail; return 1; }
adb shell input tap $(at $((view / 2 - 146)) 445); sleep 5
shot 9-continue
adb logcat -d -v time | grep -iE "godot|EGL|GLSurface" | tail -30
adb shell pidof $app
clean
}

# 好友頁的「傳給朋友」要打開系統的分享清單
share() {
launch "--,--online=http://10.0.2.2:7350,--name=Phone"
# 登入要多久不一定，多按幾次「取消」；回到主頁後那個位置沒有按鈕
for _ in $(seq 10); do sleep 3; adb shell input tap $(at $((view / 2 + 167)) 480); done
adb shell input tap $(at $((view / 2)) 633); sleep 6
shot 10-friends
adb shell input tap $(at $((view / 2 - 69)) 217); sleep 8
shot 11-share
adb shell dumpsys activity activities | grep -i "ResumedActivity" | tee share.log
grep -qiE "chooser|resolver" share.log || { echo "沒有打開分享清單"; log | tail -40; return 1; }
adb shell input keyevent BACK; sleep 3
shot 12-shared
adb shell pidof $app
clean
}

# 結算存成圖片，再按一次把圖片與動圖傳給朋友
picture() {
# 有人一次炸到兩個人才有動圖；改了職業或電腦的打法後，這個種子可能要換一個有的
launch "--,--demo,--seed=1,--speed=20,--match-seconds=60"
sleep 75
shot 13-result
adb shell input tap $(at $((view / 2 + 441)) 595)
# 安卓 10 以前不讓遊戲寫相簿，圖片存在遊戲自己的資料夾
pictures=/sdcard/Pictures/奪運/
[ "$sdk" -ge 30 ] || pictures=/sdcard/Android/data/$app/files/Pictures/奪運/
for _ in $(seq 30); do sleep 4; ! adb shell ls $pictures | grep -q gif || break; done
sleep 4
adb shell ls -l $pictures | tee pictures.log
shot 14-saved
grep -q "\.png" pictures.log
grep -q "\.gif" pictures.log
if [ "$sdk" -ge 30 ]; then # 相簿要看得到
  adb shell content query --uri content://media/external/images/media --projection _data | tee pictures.log
  grep -q "奪運.*png" pictures.log
  grep -q "奪運.*gif" pictures.log
fi
adb shell input tap $(at $((view / 2 + 441)) 595); sleep 8
shot 15-send
adb shell dumpsys activity activities | grep -i "ResumedActivity" | tee share.log
grep -qiE "chooser|resolver" share.log || { echo "沒有打開分享清單"; log | tail -40; return 1; }
adb shell input keyevent BACK; sleep 3
adb shell pidof $app
clean
}

part "用手指操作" fingers
part "結算圖片存起來並分享" picture
part "自動打完一場" demo
part "和電腦上的伺服器連線打一場" online
# 後端要先用 docker compose 開好，沒有就略過
[ ! -e backend/.env ] || { part "登入後端配對打一場" matched; part "把好友代碼傳給朋友" share; }
exit $bad
