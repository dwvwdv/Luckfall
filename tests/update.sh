#!/bin/bash
# 用匯出的遊戲實際更新一次。
#   tests/update.sh 舊版資料夾 放著 update.json 與安裝檔的資料夾
# 會直接更改舊版資料夾，所以要給一份複本。
set -eu
game=$1 feed=$2
exe=Luckfall.x86_64; [ -e "$game/$exe" ] || exe=Luckfall.exe
python=$(command -v python3 || command -v python)
"$python" -m http.server 8199 --bind 127.0.0.1 --directory "$feed" > web.log 2>&1 & web=$!
trap 'kill $web 2> /dev/null || true' EXIT
sleep 2
hash() { sha256sum "$game/$exe" | cut -c1-64; }
update() { timeout 120 "$game/$exe" --headless -- --update-from=http://127.0.0.1:8199 --quit-on-finish >> update.log 2>&1 || true; }
# 更新程式在遊戲結束後才做完，做完會清掉 .update
settled() { for _ in $(seq 90); do [ -e "$game/.update" ] || return 0; sleep 1; done; echo "暫存資料夾一直沒有清掉"; ls -A "$game/.update"; cat update.log; return 1; }
# 請它結束，十秒還在就強制結束；直接 wait 的話，它不理會時整個測試會停在這裡
stop() {
	kill "$1" 2> /dev/null || true
	for _ in $(seq 20); do kill -0 "$1" 2> /dev/null || return 0; sleep .5; done
	echo "十秒沒有結束，強制關閉"
	# Windows 的程式要用它自己的編號才關得掉
	[ -e "/proc/$1/winpid" ] && taskkill //F //T //PID "$(cat "/proc/$1/winpid")" || kill -9 "$1" || true
}
old=$(hash)
echo mine > "$game/server.cfg"

echo "同一個資料夾還有另一個遊戲開著"
"$game/$exe" --headless -- --server --port=7899 > other.log 2>&1 & other=$!
sleep 4
update
# 可能換成功，也可能因為檔案被占用而還原；無論如何都要能玩
sleep 25
stop $other
echo "結果：$([ "$(hash)" = "$old" ] && echo 還原成舊版 || echo 換成新版)"
timeout 120 "$game/$exe" --headless -- --demo --seed=5 --speed=200 --quit-on-finish > demo.log 2>&1
grep -q MATCH_FINISHED demo.log

echo "正常更新"
update
settled
cat update.log
[ "$(hash)" != "$old" ] || { echo "沒有換成新版"; exit 1; }
[ "$(cat "$game/server.cfg")" = mine ]
# 新版查一次，要認得自己已經是最新
timeout 60 "$game/$exe" --headless -- --update-from=http://127.0.0.1:8199 --quit-on-finish
timeout 120 "$game/$exe" --headless -- --demo --seed=5 --speed=200 --quit-on-finish | grep MATCH_FINISHED
