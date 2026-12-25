#!/bin/sh
# 密鑰由環境變數提供，寫進容器內的設定檔，常駐程序的參數裡看不到。
set -eu
# 名字和公告可以有引號與反斜線，放進 YAML 的雙引號字串前要跳脫
quote() { printf %s "$1" | tr -d '\n\r' | sed 's/[\\"]/\\&/g'; }
umask 077
cat > /tmp/config.yml <<YAML
name: luckfall
logger: { level: INFO, stdout: true }
database: { address: ["nakama:${POSTGRES_PASSWORD}@postgres:5432/nakama"] }
socket: { server_key: "${NAKAMA_SERVER_KEY}", proxy_count: ${PROXY_COUNT:-0} }
session:
  encryption_key: "${NAKAMA_SESSION_KEY}"
  refresh_encryption_key: "${NAKAMA_REFRESH_KEY}"
  token_expiry_sec: 3600
  refresh_token_expiry_sec: 2592000
console:
  username: admin
  password: "${NAKAMA_CONSOLE_PASSWORD}"
  signing_key: "${NAKAMA_CONSOLE_KEY}"
matchmaker: { max_tickets: 1, interval_sec: 5, max_intervals: 3 }
runtime:
  http_key: "${NAKAMA_HTTP_KEY}"
  js_entrypoint: main.js
  env: ["TICKET_SECRET=${TICKET_SECRET}", "SERVER_NAME=$(quote "${SERVER_NAME:-}")", "SERVER_NOTICE=$(quote "${SERVER_NOTICE:-}")", "DISCORD_WEBHOOK=$(quote "${DISCORD_WEBHOOK:-}")", "DOMAIN=$(quote "${DOMAIN:-}")"]
YAML
/nakama/nakama migrate up --database.address "nakama:${POSTGRES_PASSWORD}@postgres:5432/nakama"
exec /nakama/nakama --config /tmp/config.yml
