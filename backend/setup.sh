#!/bin/sh
# 產生 backend/.env，每個密鑰都是隨機值。已存在就不覆寫。
set -eu
cd "$(dirname "$0")"
[ ! -e .env ] || { echo ".env 已存在，沿用"; exit 0; }
umask 077
key() { od -An -N24 -tx1 /dev/urandom | tr -d ' \n'; }
{
  echo "# 玩家連到遊戲伺服器用的位址；給區網或外網的人玩時改成他們連得到的位址"
  echo "GAME_HOST=127.0.0.1"
  echo "GAME_PORT=7777"
  echo "# Nakama 與遊戲伺服器的監聽位址；0.0.0.0 表示開放其他電腦連線"
  echo "BIND_ADDRESS=127.0.0.1"
  echo "# Nakama 前面有幾層反向代理。沒有代理時必須是 0，否則玩家可以偽造來源位址躲過限流"
  echo "PROXY_COUNT=0"
  echo "# 內建在客戶端的公開識別，不是密鑰"
  echo "NAKAMA_SERVER_KEY=luckfall"
  for name in POSTGRES_PASSWORD NAKAMA_SESSION_KEY NAKAMA_REFRESH_KEY NAKAMA_CONSOLE_PASSWORD NAKAMA_CONSOLE_KEY NAKAMA_HTTP_KEY TICKET_SECRET; do
    echo "$name=$(key)"
  done
} > .env
echo "已產生 $(pwd)/.env"
