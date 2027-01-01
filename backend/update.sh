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
echo "正在換版。還有對局在打的話會等它打完，最多 10 分鐘"
# 先關遊戲伺服器：up 會先關後端再等對局打完，那段時間誰都登入不了，打完的成績也送不出去。
# 在備份前關，等待時打完的對局成績也會在備份裡；中途按 Ctrl-C 就把它開回來，版本照舊
trap 'echo "沒有換版，遊戲伺服器開回原本的版本" >&2; docker compose start game; exit 130' INT TERM
docker compose stop game
# 新版萬一弄壞資料，還有換版前這一刻的備份可以還原
if docker compose ps --status running --services | grep -qx backup; then
  docker compose exec -T backup sh /backup.sh before || { echo "備份失敗，沒有換版。看上面的原因，常見的是硬碟滿了" >&2; docker compose start game; exit 1; }
else echo "備份服務沒有在執行，這次換版前沒有備份"; fi
trap - INT TERM
umask 077
{ grep -v '^LUCKFALL_VERSION=' .env || true; echo "LUCKFALL_VERSION=$new"; } > .env.new
mv .env.new .env
# 新版多出來、可以不填的設定，補上空白的一行才找得到
optional() {
  grep -q "^$1=" .env && return
  printf '# %s\n%s=\n' "$2" "$1" >> .env
  echo "$1 是新的設定，要用的話到 .env 填：$2"
}
optional SERVER_NAME "玩家在伺服器清單看到的名字，12 字內"
optional SERVER_NOTICE "給玩家看的公告，40 字內"
optional DISCORD_WEBHOOK "Discord 頻道的 Webhook 網址，有人開始配對、約好幾點會來、開放路人加入房間，或每週換週公布上週前三名時會到那裡說一聲"

docker compose up -d --no-build --wait || { echo "$new 沒有正常啟動，遊戲伺服器可能還停著。退回原本的版本：./update.sh ${old:-（原本的版本）}" >&2; exit 1; }
# 這兩個服務直接用這個資料夾裡的檔案。映像與設定都沒變時 up 不會重開，容器裡還是 git pull 之前的內容
for s in https backup; do
  if docker compose ps --status running --services | grep -qx "$s"; then docker compose restart "$s"; fi
done
# 遊戲伺服器啟動後要幾秒才會登記
sleep 5
./check.sh
# 每一版的映像都留著會慢慢占滿硬碟。留這一版與上一版，要退回更舊的會再拉一次；還有容器在用的刪不掉。
# 確定新版沒問題才清，檢查沒過時上一版還在，退回去不必重拉。版本裡的點要當成點比對；自己建的 local 不動
if [ "$old" != "$new" ]; then
  case $old in ""|*[!0-9A-Za-z._-]*) old=$new;; esac
  keep="$(printf '%s' "$old" | sed 's/\./\\./g')|$(printf '%s' "$new" | sed 's/\./\\./g')"
  docker image ls --format '{{.Repository}}:{{.Tag}}' | grep -E '^ghcr\.io/dwvwdv/luckfall-(nakama|game):[0-9A-Za-z._-]+$' | grep -vE ":(${keep}|local)\$" |
    while read -r image; do docker image rm "$image" > /dev/null 2>&1 && echo "清掉舊版 $image" || true; done
fi
