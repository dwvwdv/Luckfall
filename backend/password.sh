#!/bin/sh
# 朋友忘記密碼時幫他換一組新的：./password.sh 信箱。先確認來問的人真的是本人。
set -eu
cd "$(dirname "$0")"
[ $# = 1 ] || { echo "用法：./password.sh 信箱"; exit 1; }
# 不用容易看錯的 0、1、l、o
new=$(LC_ALL=C tr -dc 'a-km-np-z2-9' < /dev/urandom | head -c 12)
# 密碼從標準輸入送進去，別的程序看不到
name=$({ printf "\\\\set new '%s'\n" "$new"; cat <<'SQL'
SET client_min_messages = warning;
CREATE EXTENSION IF NOT EXISTS pgcrypto;
UPDATE users SET password = convert_to(crypt(:'new', gen_salt('bf', 10)), 'UTF8'), update_time = now()
WHERE email = lower(:'email') AND password IS NOT NULL
RETURNING coalesce(nullif(display_name, ''), '無名氏');
SQL
} | docker compose exec -T postgres psql -U nakama -d nakama -qAt -v ON_ERROR_STOP=1 -v "email=$1")
[ -n "$name" ] || { echo "找不到用這個信箱的帳號"; exit 1; }
echo "$name 的新密碼：$new"
echo "請他在遊戲的「線上配對 → 帳號」用信箱和這組密碼登入，再到同一頁改成自己的密碼。"
