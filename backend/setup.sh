#!/bin/sh
# 產生 backend/.env，每個密鑰都是隨機值。已存在就不覆寫。
#   ./setup.sh                    只在本機使用
#   ./setup.sh play.example.com   公開架設，網域要先指到這台主機
set -eu
cd "$(dirname "$0")"
domain=${1:-}
if [ -e .env ]; then
  # 有指定網域卻沿用舊檔，會讓人以為已經公開
  [ -z "$domain" ] || { echo ".env 已存在，沒有修改。要改成公開架設，請照 docs/07_backend.md 編輯 .env" >&2; exit 1; }
  echo ".env 已存在，沿用"; exit 0
fi
case $domain in *[!0-9A-Za-z.-]*) echo "網域格式不對：$domain" >&2; exit 1;; esac
version=$(sed -n 's#^config/version="\(.*\)"#\1#p' ../project.godot 2>/dev/null || true)
umask 077
key() { od -An -N24 -tx1 /dev/urandom | tr -d ' \n'; }
{
  echo "# 要拉取哪一版的映像，和發給玩家的遊戲版本相同"
  echo "LUCKFALL_VERSION=${version:-local}"
  echo "# 玩家連到遊戲伺服器用的位址；給區網或外網的人玩時改成他們連得到的位址"
  echo "GAME_HOST=${domain:-127.0.0.1}"
  echo "GAME_PORT=7777"
  echo "# Nakama 與遊戲伺服器的監聽位址；0.0.0.0 表示開放其他電腦連線"
  if [ -n "$domain" ]; then echo "BIND_ADDRESS=0.0.0.0"; else echo "BIND_ADDRESS=127.0.0.1"; fi
  echo "# Nakama 前面有幾層反向代理。沒有代理時必須是 0，否則玩家可以偽造來源位址躲過限流"
  if [ -n "$domain" ]; then
    echo "PROXY_COUNT=1"
    echo "# 公開架設：由 https 服務對外，Nakama 本身只留在本機"
    echo "API_BIND=127.0.0.1"
    echo "DOMAIN=$domain"
    echo "COMPOSE_PROFILES=public"
  else
    echo "PROXY_COUNT=0"
  fi
  echo "# 玩家在伺服器清單看到的名字（12 字內）與公告（40 字內），可以留空；改完執行 docker compose up -d"
  echo "SERVER_NAME="
  echo "SERVER_NOTICE="
  echo "# 填 Discord 頻道的 Webhook 網址，有人開始配對或開放路人加入房間時會到那裡說一聲；留空就不通知。網址不要給別人"
  echo "DISCORD_WEBHOOK="
  echo "# 內建在客戶端的公開識別，不是密鑰"
  echo "NAKAMA_SERVER_KEY=luckfall"
  for name in POSTGRES_PASSWORD NAKAMA_SESSION_KEY NAKAMA_REFRESH_KEY NAKAMA_CONSOLE_PASSWORD NAKAMA_CONSOLE_KEY NAKAMA_HTTP_KEY TICKET_SECRET; do
    echo "$name=$(key)"
  done
} > .env
echo "已產生 $(pwd)/.env"
