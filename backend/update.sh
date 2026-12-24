#!/bin/sh
# 換成目前程式碼的版本，帳號與戰績都會保留。先執行 git pull。
#   ./update.sh          換成 project.godot 寫的版本
#   ./update.sh 1.0.4    指定版本
set -eu
cd "$(dirname "$0")"
[ -e .env ] || { echo "沒有 .env，先執行 ./setup.sh" >&2; exit 1; }
new=${1:-$(sed -n 's#^config/version="\(.*\)"#\1#p' ../project.godot)}
case $new in ""|*[!0-9A-Za-z._-]*) echo "版本格式不對：$new" >&2; exit 1;; esac
old=$(sed -n 's/^LUCKFALL_VERSION=//p' .env | tail -1)
echo "${old:-沒有寫版本} 換成 $new"

# 先拉完再改 .env，拉不到時原本的版本不受影響
LUCKFALL_VERSION=$new docker compose pull || { echo "拉不到 $new 的映像，沒有做任何更改" >&2; exit 1; }
umask 077
{ grep -v '^LUCKFALL_VERSION=' .env || true; echo "LUCKFALL_VERSION=$new"; } > .env.new
mv .env.new .env

echo "正在換版。還有對局在打的話會等它打完，最多 10 分鐘"
docker compose up -d --no-build --wait
# 遊戲伺服器啟動後要幾秒才會登記
sleep 5
./check.sh
