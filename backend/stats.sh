#!/bin/sh
# 看有多少人在玩：現在的房間、帳號數，以及最近七天每天的對局。只讀不改，也不列出玩家名字。
set -eu
cd "$(dirname "$0")"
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
