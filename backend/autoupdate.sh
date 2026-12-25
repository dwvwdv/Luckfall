#!/bin/sh
# 自動換到 GitHub Releases 的最新穩定版。預設沒有啟用。
#   ./autoupdate.sh on       啟用：每小時檢查一次，寫進目前使用者的 crontab
#   ./autoupdate.sh on 5     啟用：每天 5 點檢查一次（這台主機的時間）
#   ./autoupdate.sh off      停用
#   ./autoupdate.sh          現在就檢查一次
# 每一版只會自動換一次；換好後又用 update.sh 退回舊版的話，要等再下一版才會自動換。
set -eu
cd "$(dirname "$0")"
MANIFEST=https://github.com/dwvwdv/Luckfall/releases/latest/download/update.json

schedule() {
  command -v crontab > /dev/null || { echo "這台主機沒有 crontab，先安裝 cron" >&2; exit 1; }
  # 只動帶有這個記號的那一行，其他排程原樣留著
  mark="# luckfall-autoupdate"
  rest=$(crontab -l 2> /dev/null | grep -vF "$mark" || true)
  { [ -z "$rest" ] || printf '%s\n' "$rest"; [ -z "$1" ] || printf '%s cd "%s" && ./autoupdate.sh >> autoupdate.log 2>&1 %s\n' "$1" "$(pwd)" "$mark"; } | crontab -
}

check() {
  # 上一次可能還在等對局打完
  exec 9> .autoupdate.lock
  flock -n 9 || { echo "上一次的更新還在進行"; exit 0; }
  [ -e .env ] || { echo "沒有 .env，先執行 ./setup.sh" >&2; exit 1; }
  latest=$(curl -fsSL --max-time 30 "$MANIFEST" | sed -n 's/^{"version":"\([0-9][0-9.]*\)".*/\1/p')
  [ -n "$latest" ] || { echo "$(date '+%F %T') 讀不到最新版本，下次再試" >&2; exit 1; }
  old=$(sed -n 's/^LUCKFALL_VERSION=//p' .env | tail -1)
  case $old in ""|*[!0-9.]*) echo "目前的版本是「$old」，不是正式版，不自動更新" >&2; exit 1;; esac
  tried=$(cat .autoupdate 2> /dev/null || true)
  if [ "$old" = "$latest" ]; then echo "$latest" > .autoupdate; echo "已經是最新的 $latest"; return; fi
  [ "$(printf '%s\n%s\n' "$old" "$latest" | sort -V | tail -1)" = "$latest" ] || { echo "目前的 $old 比 Releases 的 $latest 新"; return; }
  [ "$tried" != "$latest" ] || { echo "$latest 已經換過一次，現在是 $old，不再自動更換"; return; }

  echo "$(date '+%F %T') $old 換成 $latest"
  # compose.yaml 等檔案也要是那一版的。自己改過檔案而合併不了時停在這裡，伺服器不受影響
  git fetch -q origin "refs/tags/v$latest"
  git merge -q --ff-only FETCH_HEAD || { echo "程式碼有自己的修改，沒辦法自動換到 $latest，請手動處理" >&2; exit 1; }
  ./update.sh "$latest" || failed=yes
  # 拉不到映像時 .env 沒有變，下次再試；已經換過去的就不再重來
  if grep -qx "LUCKFALL_VERSION=$latest" .env; then echo "$latest" > .autoupdate; fi
  [ -z "${failed:-}" ] || { echo "$(date '+%F %T') 換到 $latest 時有問題，要退回請執行 ./update.sh $old" >&2; exit 1; }
}

# 更新時這個檔案自己也可能被換掉，整段讀完才執行
main() {
  case ${1:-} in
    on)
      hour=${2:-}
      case $hour in
        "") schedule "17 * * * *"; echo "已啟用，每小時檢查一次";;
        [0-9]|1[0-9]|2[0-3]) schedule "17 $hour * * *"; echo "已啟用，每天 $hour 點 17 分檢查一次。這台主機現在是 $(date '+%H:%M %Z')";;
        *) echo "時間要是 0 到 23：$hour" >&2; exit 1;;
      esac
      echo "紀錄在 $(pwd)/autoupdate.log，停用請執行 ./autoupdate.sh off";;
    off) schedule ""; echo "已停用";;
    "") check;;
    *) sed -n '2,7s/^# //p' "$0"; exit 1;;
  esac
}
main "$@"; exit
