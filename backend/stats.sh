#!/bin/sh
# 看有多少人在玩：現在的房間、帳號數，以及最近七天每天的對局。只讀不改，也不列出玩家名字。
#   ./stats.sh           有多少人在玩
#   ./stats.sh balance   真人用各職業、在各場地打得如何，調平衡時參考
set -eu
cd "$(dirname "$0")"
case ${1:-} in
  "") ;;
  balance)
    # 名字照程式碼的順序，新增職業與場地時不必改這裡
    jobs=$(sed -n 's/^        new("\([^"]*\)", .*/\1/p' ../shared/Sim/Professions.cs)
    maps=$(awk -F'"' '/static readonly ArenaMap [A-Za-z]+ = /{ split($1, w, " "); name[w[5]] = $2 }
      /List<ArenaMap> All = /{ gsub(/.*\[|\].*| /, ""); n = split($0, all, ","); for (i = 1; i <= n; i++) print name[all[i]] }' ../shared/Map/Maps.cs)
    docker compose exec -T postgres psql -U nakama -d nakama -qAt -v ON_ERROR_STOP=1 -v jobs="$jobs" -v maps="$maps" <<'SQL'
CREATE TEMP VIEW played AS SELECT (m.value->>'map')::int AS map, (p->>'profession')::int AS job, (p->>'rank')::int AS rank, jsonb_array_length(m.value->'players') AS size,
  (p->>'hits')::int AS hits, (p->>'taken')::int AS taken, m.key, (m.value->>'seconds')::numeric / 60 AS minutes
FROM storage m, jsonb_array_elements(m.value->'players') p
WHERE m.collection = 'matches' AND p->>'userId' IS NOT NULL AND NOT coalesce((p->>'left')::boolean, false) AND NOT coalesce((p->>'idle')::boolean, false) AND jsonb_array_length(m.value->'players') > 1 AND (m.value->>'seconds')::int > 0;
SELECT format('真人打完的共 %s 人次。勝過對手是名次在後面的人占多少，各職業差不多強時都接近，不到 100 人次的先別當真', count(*)) FROM played;
\echo
\echo 職業　　　人次　奪運　勝過對手　每分鐘炸中　每分鐘被炸
SELECT rpad(coalesce((string_to_array(:'jobs', E'\n'))[job + 1], '？'), 5, '　') || lpad(count(*)::text, 4) || '　' || lpad(count(*) FILTER (WHERE rank = 1)::text, 4) || '　' ||
  lpad(round(100.0 * sum(size - rank) / sum(size - 1))::text, 7) || '%　' || lpad(round(sum(hits) / sum(minutes), 2)::text, 10) || '　' || lpad(round(sum(taken) / sum(minutes), 2)::text, 10)
FROM played GROUP BY job ORDER BY sum(size - rank)::numeric / sum(size - 1) DESC;
\echo
\echo 場地　　　對局　每人每分鐘炸中
SELECT rpad(CASE WHEN map = 255 THEN '自訂' ELSE coalesce((string_to_array(:'maps', E'\n'))[map + 1], '？') END, 5, '　') || lpad(count(DISTINCT key)::text, 4) || '　' || lpad(round(sum(hits) / sum(minutes), 2)::text, 14)
FROM played GROUP BY map ORDER BY count(DISTINCT key) DESC, map;
SQL
    exit ;;
  *) echo "用法：./stats.sh [balance]" >&2; exit 1 ;;
esac
docker compose exec -T postgres psql -U nakama -d nakama -qAt -v ON_ERROR_STOP=1 -v system=00000000-0000-0000-0000-000000000000 <<'SQL'
SET timezone = 'Asia/Taipei';
SELECT format('現在　　　%s 台遊戲伺服器，開了 %s 間房（上限 %s 間）', count(*), coalesce(sum((value->>'rooms')::int), 0), coalesce(sum((value->>'maxRooms')::int), 0))
FROM storage WHERE collection = 'servers' AND (value->>'time')::bigint > extract(epoch FROM now()) - 40;
SELECT format('帳號　　　%s 個，其中 %s 個綁了信箱', count(*), count(email)) FROM users WHERE id <> :'system';
SELECT format('最近七天　%s 人上線過，%s 個新帳號', (SELECT count(*) FROM storage WHERE collection = 'seen' AND (value->>'time')::bigint > extract(epoch FROM now()) - 604800),
  (SELECT count(*) FROM users WHERE id <> :'system' AND create_time > now() - interval '7 days'));
\echo
\echo 日期　　對局　真人　列入戰績
SELECT to_char(day, 'MM/DD') || '　' || lpad(count(DISTINCT m.key)::text, 4) || '　' || lpad(count(DISTINCT p->>'userId')::text, 4) || '　' || lpad((count(DISTINCT m.key) FILTER (WHERE (m.value->>'ranked')::boolean))::text, 4)
FROM generate_series(current_date - 6, current_date, interval '1 day') day
LEFT JOIN storage m ON m.collection = 'matches' AND to_timestamp((m.value->>'time')::bigint)::date = day::date
LEFT JOIN LATERAL jsonb_array_elements(m.value->'players') p ON true
GROUP BY day ORDER BY day;
SQL
