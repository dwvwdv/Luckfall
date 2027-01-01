#!/bin/sh
# 檢查架好的後端能不能讓玩家連進來，不會印出密鑰。有問題時結束代碼為 1。
set -u
cd "$(dirname "$0")"
bad=0
ok() { echo "✓ $1"; }
no() { echo "✗ $1"; bad=1; }
env() { sed -n "s/^$1=//p" .env | tail -1; }

[ -e .env ] || { no "沒有 .env，先執行 ./setup.sh"; exit 1; }
version=$(env LUCKFALL_VERSION) domain=$(env DOMAIN) host=$(env GAME_HOST) port=$(env GAME_PORT) bind=$(env BIND_ADDRESS)
echo "版本 $version，遊戲位址 $host:${port:-7777}"
# 玩家的遊戲會等伺服器換版才更新，所以舊版不算問題，只提醒；連不到 GitHub 時不說
latest=$(curl -fsSL -m 10 https://github.com/dwvwdv/Luckfall/releases/latest/download/update.json 2>/dev/null | sed -n 's/^{"version":"\([0-9][0-9.]*\)".*/\1/p')
case $version in ""|*[!0-9.]*) latest=;; esac
if [ -n "$latest" ] && [ "$latest" != "$version" ] && [ "$(printf '%s\n%s\n' "$version" "$latest" | sort -V | tail -1)" = "$latest" ]; then
  echo "- 有新版 $latest，方便時執行 git pull 再 ./update.sh"
fi

running=$(docker compose ps --status running --services) || { no "docker compose 無法執行"; exit 1; }
for s in $(docker compose config --services); do
  echo "$running" | grep -qx "$s" && ok "$s 執行中" || no "$s 沒有執行，看 docker compose logs --tail 50 $s"
done

case "$(docker compose logs game 2>/dev/null | grep -o '已向後端登記\|無法向後端登記' | tail -1)" in
  已*) ok "遊戲伺服器已登記";;
  無*) no "遊戲伺服器連不上後端，看 docker compose logs --tail 50 game";;
  *) no "遊戲伺服器還沒登記，剛啟動的話等幾秒再試";;
esac

case "$host" in
  127.*|localhost|"") [ "$bind" = 0.0.0.0 ] && [ "$domain" != localhost ] && no "GAME_HOST 是本機位址，別人連不到，改成主機的 IP 或網域" || ok "只給本機使用";;
  *) [ "$bind" = 0.0.0.0 ] && ok "UDP ${port:-7777} 對外監聽" || no "BIND_ADDRESS 不是 0.0.0.0，別人連不到";;
esac

if [ -n "$domain" ]; then url=https://$domain; else url=http://127.0.0.1:7350; fi
head=$(curl -sS -m 10 -D - -o /dev/null "$url/healthcheck" 2>&1)
if echo "$head" | grep -q '^HTTP/[0-9.]* 200'; then ok "$url 正常"; else
  no "$url 連不上：$(echo "$head" | head -1)"
  # 前面還有別的網站伺服器或 Tunnel 時，說得出是哪一段不通
  local=$(env HTTP_BIND)
  if [ -n "$local" ] && curl -fsS -m 10 -o /dev/null "http://$local/healthcheck" 2>/dev/null; then echo "  本機的 http://$local 正常，要檢查的是把網域轉送過來的設定"; fi
fi
if [ "$host" = "$domain" ] && echo "$head" | grep -qi '^server: cloudflare'; then
  no "網域開了 Cloudflare 代理，遊戲的 UDP 過不去，改成「僅 DNS」"
fi

# 讀 Webhook 的資料不會在頻道發言。網址等同密鑰，從標準輸入給 curl，才不會出現在程式清單
hook=$(env DISCORD_WEBHOOK | tr -d '\r' | sed "s/^['\"]//; s/['\"]\$//")
if [ -n "$hook" ]; then
  case $hook in
    # 頻道或邀請的網址也會回 200，但發不出通知
    https://discord.com/api/webhooks/*/*|https://*.discord.com/api/webhooks/*/*|https://discordapp.com/api/webhooks/*/*)
      case $(printf 'url = "%s"\n' "$hook" | curl -s -m 10 -o /dev/null -w '%{http_code}' -K - 2>/dev/null) in
        200) ok "Discord 通知的網址有效";;
        401|403|404) no "Discord 不認得 DISCORD_WEBHOOK，到頻道的「整合 → Webhook」重新複製網址";;
        # 連不上多半是一時的網路問題，不能讓換版因此算失敗
        000) echo "- 現在連不上 Discord，通知可能會晚一點才恢復";;
        *) echo "- Discord 暫時沒有正常回應，通知可能會晚一點才恢復";;
      esac;;
    *) no "DISCORD_WEBHOOK 不是 Webhook 的網址，到頻道的「整合 → Webhook」複製「Webhook 網址」";;
  esac
fi
# 執行中的容器還拿著舊設定時，改了 .env 也不會生效；拿掉網址也一樣。用內建的比較，網址才不會出現在程式清單
if echo "$running" | grep -qx nakama && [ "$(docker compose exec -T nakama printenv DISCORD_WEBHOOK 2>/dev/null | tr -d '\r')" != "$hook" ]; then
  no "DISCORD_WEBHOOK 改過但還沒套用，執行 docker compose up -d"
fi

# 備份服務每天做一次；看檔案時間就好，不必讀內容
if [ -n "$(find backups -name 'luckfall-*.dump' -mmin -2880 2>/dev/null)" ]; then ok "兩天內有備份"
elif [ -n "$(find backups -name 'luckfall-*.dump' 2>/dev/null)" ]; then no "超過兩天沒有備份，看 docker compose logs --tail 50 backup"
else echo "- 還沒有備份，剛架好的話等幾分鐘；一直沒有就看 docker compose logs --tail 50 backup"; fi

free=$(df -Pm . | awk 'NR==2 { print $4 }')
if [ "${free:-0}" -ge 1024 ]; then ok "硬碟還有 $((free / 1024)) GB"; else no "硬碟只剩 ${free:-0} MB，滿了會存不了戰績。用 docker system df 看是什麼占了空間"; fi

# 進房要先通過加密連線與票證，有開過房就代表真的有人連得進來
if docker compose logs game 2>/dev/null | grep -q '開房（共'; then ok "有玩家連進過遊戲伺服器，UDP ${port:-7777} 是通的"
else echo "- 這次啟動後還沒有玩家進過房。玩家看到「連不上 …（UDP …）」的話，到防火牆與雲端主機的安全群組開放 UDP ${port:-7777}"; fi
exit $bad
