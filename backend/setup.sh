#!/bin/sh
# 產生 backend/.env，每個密鑰都是隨機值。已存在就不覆寫。
#   ./setup.sh                    只在本機使用
#   ./setup.sh play.example.com   公開架設，網域要先指到這台主機
#   ./setup.sh play.example.com --behind 203.0.113.5
#                                 主機上已經有別的網站或用 Cloudflare Tunnel：由它轉送到本機的 8080，後面填主機的 IP
#   ./setup.sh 203.0.113.5        沒有網域，用主機的 IP；登入資料沒有加密，只適合短期測試
set -eu
cd "$(dirname "$0")"
host=${1:-}
if [ -e .env ]; then
  # 有指定網域卻沿用舊檔，會讓人以為已經公開
  [ -z "$host" ] || { echo ".env 已存在，沒有修改。要改成公開架設，請照 docs/07_backend.md 編輯 .env" >&2; exit 1; }
  echo ".env 已存在，沿用"; exit 0
fi
game=$host
case ${2:-} in
  "") ;;
  --behind) game=${3:-}; [ -n "$game" ] || { echo "--behind 後面要填主機的 IP，遊戲的 UDP 直接連到那裡" >&2; exit 1; };;
  *) echo "看不懂 $2，用法寫在 setup.sh 開頭" >&2; exit 1;;
esac
case $host$game in *[!0-9A-Za-z.-]*) echo "只填網域或 IP，不要有 http:// 或斜線：$host $game" >&2; exit 1;; esac
# IP 申請不到 HTTPS 憑證，所以不啟動 https 服務，由 Nakama 直接對外
case $host in *[!0-9.]*) domain=$host;; *) domain=;; esac
[ -z "${2:-}" ] || [ -n "$domain" ] || { echo "--behind 前面要填網域：$host" >&2; exit 1; }
version=$(sed -n 's#^config/version="\(.*\)"#\1#p' ../project.godot 2>/dev/null || true)
umask 077
key() { od -An -N24 -tx1 /dev/urandom | tr -d ' \n'; }
{
  echo "# 要拉取哪一版的映像，和發給玩家的遊戲版本相同"
  echo "LUCKFALL_VERSION=${version:-local}"
  echo "# 玩家連到遊戲伺服器用的位址；給區網或外網的人玩時改成他們連得到的位址"
  echo "GAME_HOST=${game:-127.0.0.1}"
  echo "GAME_PORT=7777"
  echo "# Nakama 與遊戲伺服器的監聽位址；0.0.0.0 表示開放其他電腦連線"
  if [ -n "$host" ]; then echo "BIND_ADDRESS=0.0.0.0"; else echo "BIND_ADDRESS=127.0.0.1"; fi
  echo "# Nakama 前面有幾層反向代理。沒有代理時必須是 0，否則玩家可以偽造來源位址躲過限流"
  if [ -n "$domain" ]; then
    if [ -n "${2:-}" ]; then echo "PROXY_COUNT=2"; else echo "PROXY_COUNT=1"; fi
    echo "# 公開架設：由 https 服務對外，Nakama 本身只留在本機"
    echo "API_BIND=127.0.0.1"
    echo "DOMAIN=$domain"
    echo "COMPOSE_PROFILES=public"
    if [ -n "${2:-}" ]; then
      echo "# 憑證由前面的網站伺服器或 Tunnel 負責，它要轉送到這個位址。8080 被占用就換一個埠"
      echo "HTTP_BIND=127.0.0.1:8080"
      echo "HTTPS_BIND=127.0.0.1:"
      echo "SITE_ADDRESS=http://:80"
    fi
  else
    echo "PROXY_COUNT=0"
  fi
  echo "# 玩家在伺服器清單看到的名字（12 字內）與公告（40 字內），可以留空；改完執行 docker compose up -d"
  echo "SERVER_NAME="
  echo "SERVER_NOTICE="
  echo "# 填 Discord 頻道的 Webhook 網址，有人開始配對、約好幾點會來、開放路人加入房間，或每週換週公布上週前三名時會到那裡說一聲；留空就不通知。網址不要給別人"
  echo "DISCORD_WEBHOOK="
  echo "# 內建在客戶端的公開識別，不是密鑰"
  echo "NAKAMA_SERVER_KEY=luckfall"
  for name in POSTGRES_PASSWORD NAKAMA_SESSION_KEY NAKAMA_REFRESH_KEY NAKAMA_CONSOLE_PASSWORD NAKAMA_CONSOLE_KEY NAKAMA_HTTP_KEY TICKET_SECRET; do
    echo "$name=$(key)"
  done
} > .env
echo "已產生 $(pwd)/.env"
[ -n "$host" ] || exit 0
if [ -n "${2:-}" ]; then ports="UDP 7777" url=$domain; elif [ -n "$domain" ]; then ports="TCP 80、TCP 443、UDP 7777" url=$domain; else ports="TCP 7350、UDP 7777" url=http://$host:7350; fi
echo "接下來："
echo "  1. 防火牆與雲端主機的安全群組開放 $ports"
echo "  2. docker compose pull && docker compose up -d --no-build"
if [ -n "${2:-}" ]; then echo "  3. 讓原本的網站伺服器或 Tunnel 把 https://$domain 轉送到 http://127.0.0.1:8080，再執行 ./check.sh"; else echo "  3. ./check.sh"; fi
echo "  4. 在遊戲的「線上配對」頁把伺服器換成 $url"
[ -z "$domain" ] || echo "  5. 把 https://$domain 傳給朋友，打開就有下載連結與連線步驟"
