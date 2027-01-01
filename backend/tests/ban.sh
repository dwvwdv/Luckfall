#!/bin/bash
# 停用後登不進來，恢復後可以
set -eu
cd "$(dirname "$0")/.."
key=$(sed -n 's/^NAKAMA_SERVER_KEY=//p' .env | tail -1); u=http://127.0.0.1:7350/v2
id=$(cat /proc/sys/kernel/random/uuid); name="搗${id:0:6}"
login() { curl -s -w '%{http_code}' -u "$key:" "$u/account/authenticate/device?create=true" -d "{\"id\":\"$id\"}"; }
token=$(login | sed 's/.*"token":"\([^"]*\)".*/\1/')
me() { curl -s -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $token" "$u/rpc/profile?unwrap" -d '{}'; }
curl -sf -H "Authorization: Bearer $token" "$u/rpc/rename?unwrap" -d "{\"name\":\"$name\"}" > /dev/null
# 開過好友頁才會有 6 碼的代碼，沒開過的是長代號，兩種都要能停用
find() { ./ban.sh find "$name" | tail -1 | sed 's/.*　\([0-9A-Za-z]*\)　.*/\1/'; }
long=$(find); [ ${#long} -gt 6 ]
./ban.sh "$long" > /dev/null; login | grep -q '403$'; ./ban.sh off "$long" > /dev/null
token=$(login | sed 's/.*"token":"\([^"]*\)".*/\1/')
curl -sf -H "Authorization: Bearer $token" "$u/rpc/friends?unwrap" -d '{}' > /dev/null
code=$(find); [ ${#code} = 6 ]
[ "$(me)" = 200 ]
# 後端以秒計，同一秒內才登入的不會被登出
sleep 1.1
./ban.sh "$code" | grep -q "$name（已停用）"
[ "$(me)" = 401 ]
login | grep -q '403$'
./ban.sh list | grep -q "$code"
./ban.sh off "${code,,}" | grep -qx ".*$name"
login | grep -q '200$'
# set -e 不看 ! 開頭的指令，要自己判斷
if ./ban.sh find "nobody' OR true --"; then exit 1; fi
if ./ban.sh 222222; then exit 1; fi
if ./ban.sh 'A","x'; then exit 1; fi
if ./ban.sh "$(printf 'ABCDEFG\nx"')"; then exit 1; fi
echo 通過
