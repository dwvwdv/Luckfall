#!/bin/sh
# 停用搗亂的帳號：
#   ./ban.sh find 名字   用名字找好友代碼
#   ./ban.sh 代碼        停用，立刻登出
#   ./ban.sh off 代碼    恢復
#   ./ban.sh list        目前停用的帳號
set -eu
cd "$(dirname "$0")"
usage() { sed -n '3,6s/^#   //p' ban.sh; exit 1; }
# $1 是條件，$2 是要找的字；名字從變數帶進去，不會被當成 SQL
show() {
  { cat <<'SQL'; printf "WHERE u.id <> '00000000-0000-0000-0000-000000000000' AND %s ORDER BY 1 DESC LIMIT 20;\n" "$1"; } |
SET timezone = 'Asia/Taipei';
SELECT to_char(coalesce(to_timestamp((s.value->>'time')::bigint), u.update_time), 'YYYY-MM-DD HH24:MI') || '　' || to_char(u.create_time, 'YYYY-MM-DD') || '　' || u.username || '　' ||
  coalesce(nullif(u.display_name, ''), '無名氏') || CASE WHEN u.disable_time > 'epoch' THEN '（已停用）' ELSE '' END
FROM users u LEFT JOIN storage s ON s.collection = 'seen' AND s.user_id = u.id
SQL
    docker compose exec -T postgres psql -U nakama -d nakama -qAt -v ON_ERROR_STOP=1 -v "q=$2"
}
table() {
  rows=$(show "$1" "$2")
  [ -n "$rows" ] || { echo "$3"; exit "$4"; }
  echo "最近上線　　　　　建立　　　　代碼　　名字"
  echo "$rows"
}
off=false
case "${1-}" in
  find) [ $# = 2 ] && [ -n "$2" ] || usage; table "position(lower(:'q') IN lower(u.display_name)) > 0" "$2" "沒有名字裡有「$2」的帳號" 1; exit ;;
  list) [ $# = 1 ] || usage; table "u.disable_time > 'epoch'" "" "沒有停用的帳號" 0; exit ;;
  off) [ $# = 2 ] || usage; off=true; shift ;;
  *) [ $# = 1 ] || usage ;;
esac
code=$1
# 好友代碼不分大小寫；沒開過好友頁的帳號還是後端給的長代號，大小寫不同就是不同的帳號
[ ${#code} != 6 ] || code=$(printf %s "$code" | tr a-z A-Z)
# 確保下面的 JSON 不會壞掉
# grep 一行一行看，夾了換行的會混過去；整段不能有換行
case $code in *"
"*) code=;; esac
printf %s "$code" | grep -Eqx '[0-9A-Za-z]{6,20}' || { echo "代碼是英文與數字，不知道的話先用 ./ban.sh find 名字"; exit 1; }
api=$(docker compose port nakama 7350)
# 密鑰從標準輸入給 curl，別的程序看不到
status=$(printf 'url = "http://%s/v2/rpc/ban?unwrap&http_key=%s"\n' "$api" "$(sed -n 's/^NAKAMA_HTTP_KEY=//p' .env | tail -1)" |
  curl -sS -m 10 -o /dev/null -w '%{http_code}' -K - -d "{\"code\":\"$code\",\"off\":$off}")
case "$status" in
  200) table "u.username = :'q'" "$code" "" 0 ;;
  404) echo "沒有代碼是 $code 的帳號，或後端還是舊版（先執行 ./update.sh）"; exit 1 ;;
  *) echo "後端沒有接受（$status），請執行 ./check.sh 看看"; exit 1 ;;
esac
