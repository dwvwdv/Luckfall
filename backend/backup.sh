#!/bin/sh
# 備份服務：每天備份一次到 /backups，保留最近 14 份。
#   docker compose exec backup sh /backup.sh now              立刻備份
#   docker compose exec backup sh /backup.sh before           換版前的備份，另外只留最近 3 份，不佔每天那 14 份
#   docker compose exec backup sh /backup.sh restore 檔名     還原（先停掉 nakama 與 game）
set -eu
umask 077
export PGHOST=postgres PGUSER=nakama PGDATABASE=nakama
keep=14 kept_before=3

# $1 是檔名裡的種類：每天與手動的沒有，換版前的是 before-
backup() {
  name="luckfall-${1:-}$(date -u +%Y%m%d-%H%M%S).dump"
  # 寫完才改名，中途失敗不會留下看似完整的檔案。每天的備份和手動的可能剛好同一秒，暫存檔不能共用
  part="/backups/$name.$$.part"
  if pg_dump -Fc -f "$part" && pg_restore -l "$part" > /dev/null; then
    mv "$part" "/backups/$name"
    echo "已備份 $name"
  else
    rm -f "$part"
    echo "備份失敗" >&2
    return 1
  fi
}

# 只留最近幾份。換版前的另外算：自動更新一天可能換好幾次，混在一起會把每天的備份擠掉
rotate() {
  ls -1 /backups/luckfall-*.dump | grep -v '/luckfall-before-' | sort -r | tail -n +$((keep + 1)) | while read -r old; do rm -- "$old"; done
  ls -1 /backups/luckfall-before-*.dump 2> /dev/null | sort -r | tail -n +$((kept_before + 1)) | while read -r old; do rm -- "$old"; done
}

case ${1:-loop} in
  now) backup && rotate ;;
  before) backup before- && rotate ;;
  restore)
    file="/backups/$(basename "${2:?要指定備份檔名}")"
    [ -f "$file" ] || { echo "找不到 $file" >&2; exit 1; }
    if [ "$(psql -Atc "select count(*) from pg_stat_activity where datname = 'nakama' and pid <> pg_backend_pid() and backend_type = 'client backend'")" != 0 ]; then
      echo "還有程式連著資料庫，請先執行 docker compose stop nakama game" >&2; exit 1
    fi
    # 先留一份現況，還原錯檔案時才救得回來。這時不刪舊的，否則要還原最舊那份時會先把它刪掉
    backup
    # 整個還原是一個交易，失敗就維持原狀
    pg_restore --clean --if-exists --single-transaction --exit-on-error -d nakama "$file"
    echo "已還原 $(basename "$file")" ;;
  loop)
    # 依最新一份的時間判斷，服務反覆重啟時才不會把舊備份擠掉
    while :; do
      [ -n "$(find /backups -name 'luckfall-*.dump' -mmin -1430)" ] || { backup && rotate; } || true
      sleep 300
    done ;;
  *) echo "用法：backup.sh [now | before | restore 檔名]" >&2; exit 1 ;;
esac
