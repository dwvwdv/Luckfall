#!/bin/sh
# 用真正的遊戲走完一輪：兩個客戶端登入、配對、進同一間房、打完，後端收到結果。
# 需要 godot 在 PATH、專案已建置並匯入，而且後端的 nakama 已啟動、7777 沒被占用。
# 設定 NAKAMA_URL 可以讓客戶端改走 HTTPS 入口。
set -eu
cd "$(dirname "$0")/../.."
. backend/.env
out=$(mktemp -d)
LUCKFALL_BACKEND_URL=http://127.0.0.1:7350 LUCKFALL_HTTP_KEY=$NAKAMA_HTTP_KEY LUCKFALL_TICKET_SECRET=$TICKET_SECRET \
  timeout 90 godot --headless --path . -- --server --port="$GAME_PORT" --match-seconds=10 --quit-on-finish > "$out/server.log" 2>&1 &
sleep 3
for i in 1 2; do
  timeout 90 godot --headless --max-fps 60 --path . -- --online="${NAKAMA_URL:-http://127.0.0.1:7350}" --name="測試$i" --demo --ready-at=2 --quit-on-finish > "$out/client$i.log" 2>&1 &
done
wait
cat "$out"/*.log
grep -q "開局：2 名玩家" "$out/server.log"
test "$(grep -l MATCH_FINISHED "$out"/client*.log | wc -l)" = 2
# 對局結束、客戶端離開後，晚到的封包會讓伺服器那端的加密交握失敗並印一行 ERROR；連得上、打得完已由上面確認，這一行不算
if grep -E "ERROR|Exception|沒有送達" "$out"/*.log | grep -v "server.log:ERROR: TLS handshake error"; then exit 1; fi
docker compose -f backend/compose.yaml logs nakama | grep "2 名玩家，列入戰績" | tail -1 | grep -q .
echo "配對到結算全程正常"
