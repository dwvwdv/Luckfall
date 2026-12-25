#!/bin/bash
# 綁信箱後換密碼：舊的不能用、新的可以
set -eu
cd "$(dirname "$0")/.."
key=$(sed -n 's/^NAKAMA_SERVER_KEY=//p' .env | tail -1); u=http://127.0.0.1:7350/v2/account
id=$(cat /proc/sys/kernel/random/uuid); mail="A.$id@example.com"
token=$(curl -sf -u "$key:" "$u/authenticate/device?create=true" -d "{\"id\":\"$id\"}" | sed 's/.*"token":"\([^"]*\)".*/\1/')
curl -sf -H "Authorization: Bearer $token" "$u/link/email" -d "{\"email\":\"$mail\",\"password\":\"old-password\"}" > /dev/null
login() { curl -s -o /dev/null -w '%{http_code}' -u "$key:" "$u/authenticate/email?create=false" -d "{\"email\":\"$mail\",\"password\":\"$1\"}"; }
[ "$(login old-password)" = 200 ]
out=$(./password.sh "$mail"); echo "$out" | sed 's/：.*/：…/'
[ "$(login old-password)" = 401 ]
[ "$(login "$(echo "$out" | sed -n '1s/.*：//p')")" = 200 ]
! ./password.sh "nobody' OR true --@example.com"
echo 通過
