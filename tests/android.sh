#!/bin/bash
# 在已經開機的安卓模擬器上實際玩一次，由 CI 執行。
#   tests/android.sh x86_64.apk 截圖資料夾 [同一把金鑰簽的更新版.apk]
# 需要 adb，以及可以執行這個專案的 godot（當伺服器）。
set -eu
apk=$1 shots=$2 newer=${3:-}
app=com.lazyrhythm.luckfall
mkdir -p "$shots"
# 模擬器偶爾關不掉，CI 會一直等到逾時。測完一分鐘後還在就強制結束，不影響測試的結果
if [ -n "${CI:-}" ]; then
  trap 'setsid sh -c "sleep 60; pkill -9 \"qemu-system|crashpad_handle|netsimd\"" > /dev/null 2>&1 < /dev/null &' EXIT
fi
launch() { # 參數以逗號隔開
  calm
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
# 打開遊戲，等主頁真的畫出來才往下。剛開機時一格可能卡十幾秒，那時點的兩下會擠在同一格，後一下就不見了
# 上一段沒打完的局會讓遊戲直接接著打、不到主頁，先清掉
home() { adb shell am force-stop $app; adb shell rm -f /data/data/$app/files/interrupted.cfg; launch; wait_for MENU_SHOWN 90; sleep "${1:-3}"; }
# 模擬器的軟體繪圖裝不下 Godot 的 3D 著色器，這個 2D 遊戲用不到，不算錯
# 別的程式當掉也會寫進紀錄，只看遊戲自己的
# 系統的當機紀錄只看遊戲自己的：有寫過 godot 的程序，或當機紀錄寫著是這個程式（Godot 還沒開始寫就當掉時）。兩次都看同一份紀錄
clean() { local seen; seen=$(log); ! awk -v app="$app" 'NR==FNR { if ($6 ~ /^godot/ || index($0, "Process: " app ",")) mine[$3]; next } $6 !~ /^AndroidRuntime/ || $3 in mine' <(printf '%s\n' "$seen") <(printf '%s\n' "$seen") | grep -v "SceneShaderGLES3: Program linking failed\|ERROR: Method/function failed" | grep -E "ERROR|Exception|FATAL|檢查更新"; }
# 模擬器剛開好時很慢，系統桌面偶爾會跳出「沒有回應」的視窗，蓋住遊戲又吃掉點按；把那個程式停掉，視窗就會跟著關。遊戲自己沒有回應的話要留著
calm() {
  for other in $(adb shell dumpsys window windows | grep -o "Application Not Responding: [A-Za-z0-9._]*" | sed 's/.*: //' | sort -u); do
    [ "$other" != $app ] || continue
    echo "$other 沒有回應，把它停掉"; adb shell am force-stop "$other"; sleep 2
  done
}
shot() { calm; adb exec-out screencap -p > "$shots/$1.png"; }

adb install -r "$apk"
# 只有系統管理者能直接開內部的畫面，Godot 也只收那裡來的參數
# 剛開機時偶爾連不上，等一下再試
adb root || { sleep 10; adb root; }
adb wait-for-device
sdk=$(adb shell getprop ro.build.version.sdk | tr -d '\r')
adb shell settings put secure immersive_mode_confirmations confirmed
# 只擋得住之後才跳出來的視窗，已經開著的由 calm 關掉
adb shell settings put global hide_error_dialogs 1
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
# 等不到時看伺服器那邊有沒有人進來，才分得出是手機連不上還是對局沒打完
wait_for MATCH_FINISHED 120 || { kill $server 2> /dev/null || true; cat server.log; return 1; }
clean
wait $server
cat server.log
}

# 從線上配對登入後端，等不到人就由電腦補位，再加密連進遊戲伺服器打完。10.0.2.2 是模擬器眼中的這台電腦
# .env 是給 docker compose 讀的，值裡可以有空白，不能直接當成指令稿載入；只拿這裡要的兩個
env_of() { sed -n "s/^$1=//p" backend/.env | tail -1; }
matched() {
LUCKFALL_BACKEND_URL=http://127.0.0.1:7350 LUCKFALL_HTTP_KEY=$(env_of NAKAMA_HTTP_KEY) LUCKFALL_TICKET_SECRET=$(env_of TICKET_SECRET) LUCKFALL_PUBLIC_HOST=10.0.2.2 \
  timeout 240 godot --headless -- --server --port=7777 --match-seconds=15 --quit-on-finish > matched.log 2>&1 & server=$!
sleep 5
launch "--,--online=http://10.0.2.2:7350,--name=Phone,--demo,--ready-at=2,--quit-on-finish"
wait_for MATCH_FINISHED 180 || { cat matched.log; return 1; }
clean
wait $server
cat matched.log
}

# 在單機頁按「開始」。模擬器慢的時候頁面還沒擺好，點按會落空，沒開打就再按一次；安卓 10 以前沒有字樣可看
start_solo() {
for _ in 1 2 3 4; do
  adb shell input tap $(at $((view / 2 + 150)) 665)
  [ "$sdk" -ge 29 ] || return 0
  for _ in $(seq 20); do ! log | grep -q EDGES_KEPT || return 0; sleep 1; done
done
echo "按了「開始」沒有開打"; return 1
}

fingers() {
home
shot 1-menu
adb shell input tap $(at 236 385); sleep 4
shot 2-solo
start_solo; sleep 25 # 模擬器很慢，等倒數完
shot 3-start
# 按下「開始」會存設定；沒有就是點按沒送到遊戲
adb shell ls /data/data/$app/files | grep -q settings.cfg || { echo "沒有按到「開始」"; return 1; }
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
adb shell input tap $(at $((view / 2 - 146)) 372); sleep 5
shot 9-continue
adb logcat -d -v time | grep -iE "godot|EGL|GLSurface" | tail -30
adb shell pidof $app
clean
}

# 用手勢導覽的手機，從螢幕左緣推圓盤會被系統當成返回；不可以因此暫停，從沒有操作鈕的地方滑才算
edges() {
adb shell cmd overlay enable-exclusive --category com.android.internal.systemui.navbar.gestural; sleep 5
home
adb shell input tap $(at 236 385); sleep 4
start_solo; sleep 12
for _ in 1 2 3; do adb shell input swipe 2 $((560 * tall / 720)) $(at 260 560) 250; sleep 1; done
sleep 1
shot 26-edge-stick
! log | grep BACK_TAKEN || { echo "從邊緣推圓盤被當成返回"; return 1; }
for _ in 1 2 3; do adb shell input swipe 2 $((300 * tall / 720)) $(at 260 300) 250; sleep 1; done
sleep 1
shot 27-edge-back
log | grep -E "BACK_|CANCELED" || true
log | grep -q BACK_TAKEN || { echo "從沒有操作鈕的地方滑也被擋掉"; return 1; }
clean
}

# 打到一半切出去，手機在背景把遊戲收掉；再打開要接著打
killed() {
launch
sleep 15
adb shell input tap $(at 236 385); sleep 4
start_solo; sleep 30
adb shell input keyevent HOME
wait_for " KEPT " 20
sleep 3
# 系統收掉程式不是馬上的，模擬器慢的時候切到桌面也還沒算進背景，多叫幾次
for _ in $(seq 10); do adb shell am kill $app; sleep 1; adb shell pidof $app > /dev/null || break; done
! adb shell pidof $app || { echo "遊戲沒有被收掉"; return 1; }
adb shell am start -n $app/com.godot.game.GodotAppLauncher
wait_for PICKED_UP 60
sleep 2
shot 28-picked-up
# 接著打下去就不再留著，不然後面每次打開都會回到這一局
adb shell input keyevent BACK; sleep 2
shot 29-playing-on
! adb shell ls /data/data/$app/files | grep interrupted || { echo "接著打之後紀錄還在"; return 1; }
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

# 好友頁約好時間後，「記到行事曆」要打開系統的行事曆，標題與時間都填好
planned() {
launch "--,--online=http://10.0.2.2:7350,--name=Phone"
for _ in $(seq 10); do sleep 3; adb shell input tap $(at $((view / 2 + 167)) 480); done
adb shell input tap $(at $((view / 2)) 633); sleep 6
adb shell input tap $(at $((view / 2 + 125)) 622); sleep 5
hour=$(($(adb shell date +%s | tr -d '\r') / 3600 + 2)) # 第二顆是兩小時後的整點
adb shell input tap $(at $((view / 2 - 88)) 352); sleep 8
shot 16-planned
adb shell input tap $(at $((view / 2 + 125)) 622); sleep 5
adb shell input tap $(at $((view / 2 - 157)) 546); sleep 12
shot 17-calendar
adb shell dumpsys activity activities | grep -A12 -iE "ResumedActivity|INSERT" | tee calendar.log
# 安卓 16 的 Google 日曆收到後會換成自己的 EVENT_INSERT
grep -qE "act=[a-zA-Z._]*INSERT .*com.android.calendar/events" calendar.log || { echo "沒有打開行事曆"; log | tail -40; return 1; }
# 日曆沒登入 Google 就停在介紹頁，改看系統從遊戲收到的標題與時間（毫秒）
log | grep CALENDAR
log | grep -q "CALENDAR 奪運：約好上線 $((hour * 3600000)) $((hour * 3600000 + 1800000))" || { echo "行事曆的標題或時間不對，應該是 $((hour * 3600000))"; return 1; }
adb shell input keyevent BACK; sleep 3
adb shell pidof $app
clean
}

# 在別的程式複製朋友的邀請，再打開遊戲，主頁就有「加入房號」；按了要換到那台伺服器並進房
invited() {
# 遊戲還開著的話，分享清單會橫著蓋在上面，要捲動才看得到
adb shell input keyevent HOME; sleep 3
adb shell "am start -W -a android.intent.action.SEND -t text/plain --es android.intent.extra.TEXT '來玩奪運！複製這一行再打開遊戲，按「加入」就能進來：AB3D@http://10.0.2.2:7350'"
sleep 5
# 模擬器附的 Drive 可以把收到的文字放進剪貼簿
# 安卓 16 的清單只露出前幾項，下面的要往上捲才點得到
for _ in 1 2 3; do
  adb shell input swipe 540 1900 540 700 400; sleep 3
  tap_text "copy to clipboard" || continue
  sleep 3
  adb shell uiautomator dump /sdcard/ui.xml > /dev/null
  ! adb shell cat /sdcard/ui.xml | grep -qi 'text="just once"[^>]*enabled="true"' || break
done
tap_text "just once" || { shot failed-copy; return 1; }
sleep 4
shot 20-copied
home 8
shot 20-invited
adb shell input tap $(at 236 314); sleep 20
shot 21-joined
adb shell cat /data/data/$app/files/settings.cfg | grep 'room="AB3D"' || { echo "沒有去朋友的房間"; log | tail -40; return 1; }
clean
}

# 在瀏覽器點朋友的連結：遊戲沒開時會打開，開著時切過來，主頁都有「加好友」或「加入房號」
linked() {
adb shell am force-stop $app
adb logcat -c
adb shell cmd package query-activities --brief -a android.intent.action.VIEW -c android.intent.category.BROWSABLE -d luckfall://join/AB3D | grep $app || { echo "系統不知道連結要交給遊戲"; return 1; }
# 安卓 7 在遊戲已經開著時不會回報，-W 會一直等
follow() { adb shell am start $([ "$sdk" -lt 29 ] || echo -W) -a android.intent.action.VIEW -c android.intent.category.BROWSABLE -d "luckfall://$1%40http%3A%2F%2F10.0.2.2%3A7350"; }
follow friend/H9RDCE; sleep 25
shot 22-link-friend
adb shell input keyevent HOME; sleep 3
pid=$(adb shell pidof $app)
follow join/CD4E; sleep 8
shot 23-link-again
[ "$(adb shell pidof $app)" = "$pid" ] || { echo "點連結讓遊戲重開了"; return 1; }
adb shell input tap $(at 236 314); sleep 20
shot 24-link-joined
adb shell cat /data/data/$app/files/settings.cfg | grep 'room="CD4E"' || { echo "沒有去連結的房間"; log | tail -40; return 1; }
# 處理過的連結回到主頁就不該再提
adb shell input keyevent BACK; sleep 8
shot 25-link-done
# 安卓 16 按一次返回會通知兩次，不可以連退兩頁而離開遊戲
[ "$(adb shell pidof $app)" = "$pid" ] || { echo "按一次返回就離開了遊戲"; return 1; }
clean
}

# 結算存成圖片，再按一次把圖片與動圖傳給朋友
picture() {
# 有人一次炸到兩個人才有動圖；這時是廟埕四人局，約一半的種子沒有。這個種子有一次炸到三人，改了職業、電腦或廟埕的地形後可能要換一個
launch "--,--demo,--seed=309,--speed=20,--match-seconds=60"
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

# 從遊戲裡更新到新版：第一次系統會先問要不要允許，允許後再按一次才安裝
update() {
folder=$(mktemp -d)
version=$(aapt_version "$newer")
cp "$newer" "$folder/new.apk"
printf '{"version":"%s","protocol":0,"files":{"android":{"name":"new.apk","size":%s,"sha256":"%s"}}}' "$version" "$(stat -c %s "$newer")" "$(sha256sum "$newer" | cut -c1-64)" > "$folder/update.json"
python3 -m http.server 8800 --directory "$folder" > /dev/null 2>&1 & web=$!
trap "kill $web" EXIT
data=/data/data/$app/files
before=$(adb shell md5sum $data/settings.cfg)
launch "--,--update-from=http://10.0.2.2:8800"
sleep 25
shot 16-newer
adb shell input tap $(at 236 314); sleep 30
shot 17-ask
adb shell dumpsys activity activities | grep -i "ResumedActivity" | tee update.log
grep -qi "packageinstaller" update.log || { echo "沒有打開安裝畫面"; log | tail -40; return 1; }
adb shell input keyevent BACK; sleep 3
clean
adb shell appops set $app REQUEST_INSTALL_PACKAGES allow
launch "--,--update-from=http://10.0.2.2:8800"
sleep 25
adb shell input tap $(at 236 314); sleep 20
shot 18-install
tap_text "update|install"
for _ in $(seq 60); do sleep 2; ! adb shell dumpsys package $app | grep -q "versionName=$version" || break; done
adb shell dumpsys package $app | grep versionName | tee update.log
grep -q "versionName=$version" update.log || { shot failed-update; return 1; }
test "$(adb shell md5sum $data/settings.cfg)" = "$before" || { echo "更新後設定不見了"; return 1; }
adb shell ls $data | grep -q update.apk
# 「安裝完成」的視窗蓋著時遊戲會停住，先關掉
sleep 5
adb shell input keyevent BACK; sleep 2
launch "--,--update-from=http://10.0.2.2:8800"
for _ in $(seq 30); do sleep 2; adb shell ls $data | grep -q update.apk || break; done
shot 19-updated
! adb shell ls $data | grep update.apk || { echo "安裝檔沒有刪掉"; log | tail -40; return 1; }
clean
}
aapt_version() { "$(ls -d "$ANDROID_HOME"/build-tools/* | tail -1)/aapt2" dump badging "$1" | sed -n "s/.*versionName='\([^']*\)'.*/\1/p"; }
# 按下系統畫面上寫著這些字的按鈕
tap_text() {
  adb shell uiautomator dump /sdcard/ui.xml > /dev/null
  adb shell cat /sdcard/ui.xml > ui.xml
  read -r x y < <(python3 - "$1" ui.xml <<'PY'
import re, sys
for text, *box in re.findall(r'text="([^"]*)"[^>]*bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', open(sys.argv[2], encoding="utf-8").read()):
    if re.fullmatch(sys.argv[1], text, re.I):
        a, b, c, d = map(int, box)
        print((a + c) // 2, (b + d) // 2)
        break
PY
) || { echo "畫面上沒有「$1」"; cat ui.xml; return 1; }
  adb shell input tap "$x" "$y"
}

# 移除後重裝，系統的備份要把設定與成績放回來。用安卓內建的測試用備份，不必登入 Google
backup() {
data=/data/data/$app/files
# 被強制停止過、還沒再打開的程式，系統不會替它備份
launch
sleep 15
adb shell input keyevent HOME; sleep 3
adb shell du -sh $data
before=$(adb shell "cd $data && md5sum *.cfg")
echo "$before" | grep settings.cfg
adb shell bmgr enable true
adb shell bmgr transport com.android.localtransport/.LocalTransport
adb shell settings put secure backup_local_transport_parameters is_encrypted=true
adb shell bmgr backupnow $app | tee backup.log
grep -q "Package $app with result: Success" backup.log
adb uninstall $app
adb install "$apk"
after=$(adb shell "cd $data && md5sum *.cfg")
test "$after" = "$before" || { echo "重裝後的資料不同"; echo "$after"; return 1; }
launch "--,--demo,--seed=5,--speed=20,--quit-on-finish"
wait_for MATCH_FINISHED 180
clean
}

part "用手指操作" fingers
[ "$sdk" -lt 29 ] || { part "從螢幕邊緣推圓盤" edges; adb shell cmd overlay enable-exclusive --category com.android.internal.systemui.navbar.threebutton; }
part "被手機收掉後接著打" killed
part "結算圖片存起來並分享" picture
part "自動打完一場" demo
[ "$sdk" -lt 30 ] || part "移除重裝後找回資料" backup
part "和電腦上的伺服器連線打一場" online
# 後端要先用 docker compose 開好，沒有就略過
# 後端真的在跑才測要登入的幾項；只有 .env 在（以前跑過 setup.sh）不算
[ ! -e backend/.env ] || ! curl -sf -o /dev/null http://127.0.0.1:7350/healthcheck || { part "登入後端配對打一場" matched; part "把好友代碼傳給朋友" share; [ "$sdk" -lt 34 ] || part "約好的時間記到行事曆" planned; [ "$sdk" -lt 34 ] || part "複製邀請後打開遊戲" invited; part "點連結打開遊戲" linked; }
[ -z "$newer" ] || part "在遊戲裡更新到新版" update
exit $bad
