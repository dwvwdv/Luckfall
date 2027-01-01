// 對執行中的後端做端到端檢查：node tests/smoke.mjs（需要 Node 22，會讀 ../.env）。
// 測 HTTPS 入口時設定 NAKAMA_URL=https://網域，內部呼叫仍走 7350。
// 每次都用新帳號，不影響既有資料。
import { test, before, after } from "node:test";
import assert from "node:assert/strict";
import { createHmac, randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";

const env = Object.fromEntries(readFileSync(new URL("../.env", import.meta.url), "utf8")
  .split("\n").filter(l => l && !l.startsWith("#")).map(l => [l.slice(0, l.indexOf("=")), l.slice(l.indexOf("=") + 1)]));
const base = process.env.NAKAMA_URL ?? "http://127.0.0.1:7350";
// 遊戲伺服器走內部入口；測 HTTPS 入口時兩者不同
const internal = process.env.NAKAMA_INTERNAL_URL ?? "http://127.0.0.1:7350";

async function post(path, body, headers = {}, to = base) {
  const r = await fetch(to + path, { method: "POST", headers: { "Content-Type": "application/json", ...headers }, body: JSON.stringify(body) });
  const text = await r.text();
  return { status: r.status, body: text ? JSON.parse(text) : null };
}

const serverOnly = ["report_match", "server_heartbeat", "ban"];

async function login(name) {
  const basic = { Authorization: "Basic " + Buffer.from(env.NAKAMA_SERVER_KEY + ":").toString("base64") };
  const device = () => post("/v2/account/authenticate/device?create=true", { id: randomUUID() }, basic);
  let { status, body } = await device();
  if (status === 429) {
    // 每個位址每分鐘只能登入 60 次，連續跑兩輪就會碰到，等到下一分鐘
    await new Promise(r => setTimeout(r, 61000 - Date.now() % 60000));
    // 假的遊戲伺服器沒有持續報到，等這麼久已經算離線
    await beat();
    ({ status, body } = await device());
  }
  assert.equal(status, 200);
  const user = { token: body.token, id: JSON.parse(Buffer.from(body.token.split(".")[1], "base64url")).uid };
  user.rpc = async (id, payload = {}) => {
    const r = await post(`/v2/rpc/${id}?unwrap`, payload, { Authorization: `Bearer ${user.token}` }, serverOnly.includes(id) ? internal : base);
    return { status: r.status, body: r.body };
  };
  if (name) assert.equal((await user.rpc("rename", { name })).status, 200);
  return user;
}

const report = (body, key = env.NAKAMA_HTTP_KEY) => post(`/v2/rpc/report_match?unwrap&http_key=${key}`, body, {}, internal);

const player = (userId, rank, luck, extra = {}) => ({ userId, name: "測", profession: 0, luck, rank, hits: 1, taken: 1, left: false, ...extra });
const match = (...players) => ({ matchId: randomUUID(), map: 1, seconds: 300, players });

function openTicket(ticket) {
  const parts = ticket.split(".");
  assert.equal(parts.length, 6);
  const expected = createHmac("sha256", env.TICKET_SECRET).update(parts.slice(0, 5).join(".")).digest("base64url");
  assert.equal(parts[5], expected, "簽章要能用共用密鑰驗證");
  return { user: parts[0], expires: Number(parts[1]), room: parts[2], name: Buffer.from(parts[3], "base64url").toString("utf8") };
}

// 假的遊戲伺服器，讓交接有對象；跑完就下線
const beat = (extra = {}, key = env.NAKAMA_HTTP_KEY) => post(`/v2/rpc/server_heartbeat?unwrap&http_key=${key}`, { id: fake, host: "game.test", port: 7999, rooms: 0, maxRooms: 5, cert: "CERT", ...extra }, {}, internal);
const fake = randomUUID();
before(async () => assert.equal((await beat()).status, 200));
after(() => beat({ maxRooms: 0 }));

test("遊戲伺服器登記後才分配，下線與格式不合的不會", async () => {
  const u = await login("甲");
  assert.equal((await u.rpc("server_heartbeat", {})).status, 403);
  assert.equal((await beat({}, "wrong")).status, 401);
  for (const bad of [{ host: "a b" }, { port: 0 }, { id: "x" }, { cert: "x".repeat(5000) }, { maxRooms: -1 }, { players: [{ id: "x", room: "" }] }, { players: [null] }, { players: "x" }]) assert.equal((await beat(bad)).status, 400);
  const other = randomUUID();
  await beat({ id: other, port: 7998 });
  const where = async room => (await u.rpc("play", { room })).body.port;
  const ports = await Promise.all(Array.from({ length: 24 }, (_, i) => where(`R${i}`)));
  assert.ok(new Set(ports).size > 1, "不同房號會分散到各台");
  assert.deepEqual(await Promise.all(Array.from({ length: 24 }, (_, i) => where(`R${i}`))), ports, "同房號永遠同一台");
  await beat({ id: other, maxRooms: 0 });
  assert.ok(!(await Promise.all(Array.from({ length: 24 }, (_, i) => where(`R${i}`)))).includes(7998));
});

test("遊戲伺服器當掉重開後，不會再分配到舊憑證", async () => {
  const u = await login("甲"), old = randomUUID(), fresh = randomUUID();
  await beat({ id: old, port: 7997, cert: "OLD" });
  await beat({ id: fresh, port: 7997, cert: "NEW" });
  const certs = await Promise.all(Array.from({ length: 24 }, async (_, i) => (await u.rpc("play", { room: `R${i}` })).body.cert));
  await beat({ id: fresh, maxRooms: 0 });
  assert.ok(certs.includes("NEW") && !certs.includes("OLD"), certs.join());
});

test("改名會清理內容，資料可讀回", async () => {
  const u = await login();
  assert.equal((await u.rpc("profile")).body.name, "");
  assert.equal((await u.rpc("rename", { name: "  阿\u0007福\u202e一二三四五六七八 " })).body.name, "阿福一二三四五六");
  assert.equal((await u.rpc("rename", { name: "😀".repeat(9) })).body.name, "😀".repeat(8));
  // 遊戲端 AbuseTests 有同樣的例子：看不見的字、占三格的破折號、分行字元
  assert.equal((await u.rpc("rename", { name: "\u3164\u2800\uffa0" })).body.name, "無名氏");
  assert.equal((await u.rpc("rename", { name: "小\u2028\u2e3b明\u{e0041}" })).body.name, "小明");
  assert.equal((await u.rpc("rename", { name: 5 })).body.name, "無名氏");
  const p = (await u.rpc("profile")).body;
  assert.deepEqual([p.name, p.stats, p.history], ["無名氏", { matches: 0, wins: 0, bestLuck: 0 }, []]);
});

test("快速開始給公開房的票證", async () => {
  const u = await login("小滿");
  const h = (await u.rpc("play")).body;
  assert.equal(h.room, "");
  assert.ok(h.host && h.port > 0 && h.cert, "要有位址與憑證");
  const t = openTicket(h.ticket);
  assert.deepEqual([t.user, t.room, t.name], [u.id.replaceAll("-", ""), "", "小滿"]);
  assert.equal(openTicket((await u.rpc("play", { room: " 福.ab-1234567" })).body.ticket).room, "福AB123");
  assert.ok(Math.abs(t.expires - Date.now() / 1000 - 90) < 10);
});

const search = (u, extra = {}) => new Promise((resolve, reject) => {
  const ws = new WebSocket(`${base.replace("http", "ws")}/ws?lang=en&status=true&token=${u.token}`);
  ws.onerror = () => reject(new Error("連不上即時服務"));
  // 客戶端亂填條件也不影響結果
  ws.onopen = () => ws.send(JSON.stringify({ cid: "1", matchmaker_add: { min_count: 5, max_count: 5, query: "+properties.x:nope", ...extra } }));
  ws.onmessage = e => {
    const m = JSON.parse(e.data);
    const n = m.notifications?.notifications.find(x => x.code === 100 || x.code === 101);
    if (m.error) reject(new Error(m.error.message));
    if (n) { ws.close(); resolve({ code: n.code, content: JSON.parse(n.content) }); }
  };
});

test("配對成功的人拿到同一個房號與各自的票證", { timeout: 60000 }, async () => {
  const users = await Promise.all(["甲", "乙", "丙"].map(login));
  const found = (await Promise.all(users.map(u => search(u)))).map(n => n.content);
  assert.match(found[0].room, /^[0-9A-F]{6}$/);
  assert.equal(new Set(found.map(f => f.room)).size, 1);
  found.forEach((f, i) => assert.deepEqual([openTicket(f.ticket).user, openTicket(f.ticket).room], [users[i].id.replaceAll("-", ""), "~" + f.room]));
});

test("同一個帳號在兩台裝置上配對，不會配到自己", { timeout: 60000 }, async () => {
  const [me, other] = await Promise.all(["我", "別人"].map(login));
  let found = 0;
  const mine = [search(me), search(me)].map(p => p.then(n => { found++; return n; }));
  // 每 5 秒湊一次，最多等 3 次就會用現有的人開局
  await new Promise(r => setTimeout(r, 20000));
  // 假的遊戲伺服器沒有持續報到，等久了會算離線
  await beat();
  assert.equal(found, 0);
  const n = await search(other);
  // 通知會送到同一個帳號的每一台
  assert.equal((await Promise.race(mine)).content.room, n.content.room);
  await beat();
});

test("只分配到同版本的伺服器，不同版本的人不會配在一起", { timeout: 60000 }, async () => {
  const other = randomUUID();
  assert.equal((await beat({ id: other, port: 7996, version: 0 })).status, 400);
  await beat({ id: other, port: 7996, version: 250 });
  const users = await Promise.all(["甲", "乙", "丙", "丁"].map(login));
  const [u] = users;
  for (const room of ["", "A", "B", "C", "D"]) assert.equal((await u.rpc("play", { room, version: 250 })).body.port, 7996);
  assert.equal((await u.rpc("play", { version: 251 })).status, 501);
  assert.deepEqual([(await u.rpc("profile", { version: 250 })).body.outdated, (await u.rpc("profile", { version: 251 })).body.outdated, (await u.rpc("profile")).body.outdated], [false, true, false]);
  assert.equal((await u.rpc("profile", { version: 251 })).body.serverVersion, 250);
  const seen = await Promise.all(users.map((x, i) => search(x, { string_properties: { version: i < 2 ? "250" : "251" } })));
  await beat({ id: other, port: 7996, maxRooms: 0 });
  assert.deepEqual([seen[0].content.port, seen[0].content.room], [7996, seen[1].content.room]);
  assert.deepEqual(seen.slice(2).map(n => n.code), [101, 101], "沒有同版本的伺服器");
});

test("對局結果寫入戰績、歷史與排行榜，重送不會重複計算", async () => {
  const [a, b, c] = await Promise.all(["甲", "乙", "丙"].map(login));
  const m = match(player(a.id, 1, 900000), player(null, 2, 500), player(b.id, 3, 300), player(c.id, 1, 950000, { left: true }));
  assert.deepEqual((await report(m)).body, { duplicate: false, ranked: true });
  assert.deepEqual((await report(m)).body, { duplicate: true, ranked: true });
  const [pa, pb, pc] = await Promise.all([a, b, c].map(async u => (await u.rpc("profile")).body));
  assert.deepEqual(pa.stats, { matches: 1, wins: 1, bestLuck: 900000 });
  assert.deepEqual(pb.stats, { matches: 1, wins: 0, bestLuck: 300 });
  assert.deepEqual(pc.stats, { matches: 1, wins: 0, bestLuck: 0 }, "中途離開不算贏");
  assert.equal(pa.history.length, 1);
  assert.deepEqual([pa.history[0].rank, pa.history[0].players, pa.history[0].ranked], [1, 4, true]);
  const board = (await a.rpc("leaderboard", { board: "best_luck" })).body;
  assert.deepEqual([board.own.name, board.own.score, board.own.me], ["甲", 900000, true]);
  assert.ok(board.records.length >= 1);
  // 同分同名次，下一個不同分的人跳過並列的人數；自己排在榜外也一樣
  board.records.forEach((r, i) => assert.equal(r.rank, board.records.findIndex(o => o.score === r.score) + 1, `第 ${i + 1} 列`));
  assert.equal(board.own.rank, board.records.find(r => r.score === 900000).rank);
  assert.equal((await a.rpc("leaderboard", { board: "wins" })).body.own.score, 1);
  assert.equal((await a.rpc("leaderboard", { board: "week_wins" })).body.own.score, 1);
  assert.equal((await a.rpc("leaderboard", { board: "week_wins", friends: true })).body.last, null, "這週才開始打，上週沒有人奪運");
  assert.equal((await a.rpc("leaderboard", { board: "wins" })).body.last, null);
  assert.equal((await b.rpc("leaderboard", { board: "wins" })).body.own, null);
});

test("看得到自己打過的那一場所有人的結果，別人的場次看不到", async () => {
  const [a, b, c] = await Promise.all(["甲", "乙", "丙"].map(login));
  const m = match(player(b.id, 2, 3, { name: "乙", left: true }), player(null, 3, 1, { name: "電腦" }), player(a.id, 1, 9, { name: "甲", hits: 4, taken: 2 }));
  await report(m);
  const see = async u => await u.rpc("match_detail", { matchId: m.matchId });
  const { players } = (await see(a)).body;
  assert.deepEqual(players[0], { name: "甲", profession: 0, luck: 9, rank: 1, hits: 4, taken: 2, bot: false, mate: false, left: false, idle: false, me: true, team: 0 });
  assert.deepEqual(players.map(p => [p.name, p.bot, p.left, p.me]), [["甲", false, false, true], ["乙", false, true, false], ["電腦", true, false, false]]);
  assert.equal((await see(c)).status, 404);
  for (const matchId of [undefined, 5, "x", randomUUID()]) assert.equal((await a.rpc("match_detail", { matchId })).status, 404);
  assert.deepEqual((await a.rpc("map_stats")).body.maps, [{ map: m.map, matches: 1, wins: 1, beaten: 2, rivals: 2 }]);
  assert.deepEqual((await b.rpc("map_stats")).body.maps, [{ map: m.map, matches: 1, wins: 0, beaten: 0, rivals: 0 }], "中途離開的那一局只算場數");
  assert.deepEqual((await c.rpc("map_stats")).body.maps, [], "沒打過");
  assert.deepEqual((await a.rpc("history", { skip: 0 })).body, { matches: (await a.rpc("profile")).body.history, more: false });
  assert.deepEqual((await a.rpc("history", { skip: 1 })).body, { matches: [], more: false });
  assert.deepEqual((await c.rpc("history", { skip: 0 })).body.matches, []);
  for (const skip of [undefined, -1, 1.5, "1"]) assert.equal((await a.rpc("history", { skip })).status, 400);
  // 更早的翻得到，已經不在最近 20 場裡的也看得到詳情
  for (let i = 0; i < 21; i++) await report(match(player(a.id, 1, 5), player(null, 2, 3, { name: "電腦" })));
  assert.ok(!(await a.rpc("profile")).body.history.some(h => h.matchId === m.matchId));
  const pages = await Promise.all([0, 10, 20].map(async skip => (await a.rpc("history", { skip })).body));
  assert.deepEqual(pages.map(p => [p.matches.length, p.more]), [[10, true], [10, true], [2, false]]);
  assert.equal(new Set(pages.flatMap(p => p.matches.map(h => h.matchId))).size, 22);
  assert.equal((await see(a)).status, 200);
  await b.rpc("delete_account");
  assert.deepEqual((await see(a)).body.players.map(p => [p.name, p.bot]), [["甲", false], ["", false], ["電腦", true]], "刪除帳號的人不會變成電腦");
});

test("只有一名真人的對局留在歷史，不進戰績", async () => {
  const u = await login("獨");
  assert.deepEqual((await report(match(player(u.id, 1, 700), player(null, 2, 5)))).body, { duplicate: false, ranked: false });
  const p = (await u.rpc("profile")).body;
  assert.deepEqual([p.stats.matches, p.history.length, p.history[0].ranked], [0, 1, false]);
});

test("房主改過時間的對局只留在歷史", async () => {
  const [a, b] = await Promise.all(["甲", "乙"].map(login));
  const odd = { ...match(player(a.id, 1, 5, { team: 1 }), player(b.id, 2, 1, { team: 2 })), casual: true, why: ["分隊", 5, "改過時間"] };
  assert.equal((await report(odd)).body.ranked, false);
  const seen = (await a.rpc("match_detail", { matchId: odd.matchId })).body;
  assert.deepEqual([seen.why, seen.players.map(p => p.team)], [["分隊", "改過時間"], [1, 2]], "說得出為什麼不列入");
  const p = (await a.rpc("profile")).body;
  assert.deepEqual([p.stats.matches, p.history.length], [0, 1]);
});

test("場地統計遇到並列時，只算名次在自己後面的人", async () => {
  const [a, b] = await Promise.all(["甲", "乙"].map(login));
  const m = match(player(a.id, 1, 5), player(b.id, 1, 5), player(null, 3, 1, { name: "電腦" }));
  assert.equal((await report(m)).body.ranked, true);
  assert.deepEqual((await a.rpc("map_stats")).body.maps, [{ map: m.map, matches: 1, wins: 1, beaten: 1, rivals: 2 }]);
});

test("掛機的帳號不算真人，不能拿來刷戰績", async () => {
  const [a, b, c] = await Promise.all(["甲", "掛", "丙"].map(login));
  assert.equal((await report(match(player(a.id, 1, 5), player(b.id, 2, 1, { idle: true })))).body.ranked, false);
  assert.equal((await a.rpc("profile")).body.stats.wins, 0);
  // 三人場中有兩名真人操作因此列入戰績，但掛機者由電腦代打拿第一與高氣運，只加場數、不算奪運與最高氣運
  const m = match(player(b.id, 1, 910000, { idle: true }), player(a.id, 2, 5), player(c.id, 3, 1));
  assert.equal((await report(m)).body.ranked, true);
  const pb = (await b.rpc("profile")).body;
  assert.deepEqual(pb.stats, { matches: 1, wins: 0, bestLuck: 0 });
  assert.deepEqual(pb.jobs, [{ profession: 0, matches: 1, wins: 0 }]);
  assert.equal((await b.rpc("leaderboard", { board: "week_wins" })).body.own, null);
  // 那一局是電腦替他贏過兩個人，場地統計只記場數
  assert.deepEqual((await b.rpc("map_stats")).body.maps, [{ map: m.map, matches: 1, wins: 0, beaten: 0, rivals: 0 }]);
  assert.deepEqual((await b.rpc("match_detail", { matchId: m.matchId })).body.players.map(p => p.idle), [true, false, false], "戰績頁說得出為什麼不算");
});

test("同一台電腦的 2P 不寫成電腦，也不算第二名真人；帶他的人刪帳號時名字一起抹掉", async () => {
  const [a, b] = await Promise.all(["甲", "乙"].map(login));
  const mate = with_ => player(null, 2, 3, { name: "甲2", with: with_ });
  assert.equal((await report(match(player(a.id, 1, 5), mate(a.id)))).body.ranked, false);
  const m = match(player(a.id, 1, 5, { name: "甲" }), mate(a.id), player(b.id, 3, 2, { name: "乙" }), player(null, 4, 1, { name: "電腦", with: "亂寫" }));
  assert.equal((await report(m)).body.ranked, true);
  const see = async () => (await b.rpc("match_detail", { matchId: m.matchId })).body.players.map(p => [p.name, p.bot, p.mate]);
  assert.deepEqual(await see(), [["甲", false, false], ["甲2", false, true], ["乙", false, false], ["電腦", true, false]]);
  await a.rpc("delete_account");
  assert.deepEqual(await see(), [["", false, false], ["", false, false], ["乙", false, false], ["電腦", true, false]]);
});

test("各職業分開計算場數與奪運，不列入戰績的不算", async () => {
  const [a, b] = await Promise.all(["甲", "乙"].map(login));
  assert.deepEqual((await a.rpc("profile")).body.jobs, []);
  for (const [profession, rank, casual] of [[2, 1], [2, 2], [0, 1], [3, 1, true]])
    await report({ ...match(player(a.id, rank, 5, { profession }), player(b.id, 3 - rank, 1, { profession: 1 })), casual });
  assert.deepEqual((await a.rpc("profile")).body.jobs, [{ profession: 0, matches: 1, wins: 1 }, { profession: 2, matches: 2, wins: 1 }]);
  assert.deepEqual((await b.rpc("profile")).body.jobs, [{ profession: 1, matches: 3, wins: 1 }]);
  assert.equal((await a.rpc("leaderboard", { board: "wins", friends: true })).body.own.profession, 2, "排行榜畫出最常打的職業");
});

test("同一人的多場結果同時送達也不會漏算", async () => {
  const [a, b] = await Promise.all(["甲", "乙"].map(login));
  const results = await Promise.all([1, 2, 3].map(i => report(match(player(a.id, 1, i * 100), player(b.id, 2, 1)))));
  assert.deepEqual(results.map(r => r.status), [200, 200, 200]);
  const p = (await a.rpc("profile")).body;
  assert.deepEqual([p.stats, p.history.length], [{ matches: 3, wins: 3, bestLuck: 300 }, 3]);
  assert.equal((await a.rpc("leaderboard", { board: "week_wins" })).body.own.score, 3);
});

test("對局中刪除的帳號不會擋住其他人的結果", async () => {
  const [a, b] = await Promise.all(["甲", "乙"].map(login));
  assert.equal((await report(match(player(a.id, 1, 5), player(randomUUID(), 2, 1), player(b.id, 3, 1)))).status, 200);
  assert.equal((await a.rpc("profile")).body.stats.wins, 1);
});

test("刪除帳號會清掉個人資料，別人的紀錄不受影響", async () => {
  const [a, b] = await Promise.all(["刪", "留"].map(login));
  const m = match(player(a.id, 1, 990000), player(b.id, 2, 7));
  assert.equal((await report(m)).status, 200);
  const native = await fetch(base + "/v2/account", { method: "DELETE", headers: { Authorization: `Bearer ${a.token}` } });
  assert.equal(native.status, 403, "只能走會清紀錄的入口");
  assert.equal((await a.rpc("delete_account")).status, 200);
  assert.notEqual((await a.rpc("profile")).status, 200);
  assert.notEqual((await a.rpc("play")).status, 200, "舊的登入不能再拿票證");
  const board = (await b.rpc("leaderboard", { board: "best_luck" })).body;
  assert.ok(!board.records.some(r => r.score === 990000));
  const p = (await b.rpc("profile")).body;
  assert.deepEqual([p.stats.matches, p.history.length], [1, 1]);
  assert.deepEqual((await report(m)).body.duplicate, true, "對局紀錄還在，重送不會重算");
  assert.equal((await b.rpc("profile")).body.stats.matches, 1);
});

test("用代碼加好友、看得到在哪裡、只能邀請好友進房", async () => {
  const [a, b, c] = await Promise.all(["甲", "乙", "丙"].map(login));
  const list = async u => (await u.rpc("friends")).body;
  const code = (await list(b)).code;
  assert.match(code, /^[2-9A-HJ-NP-Z]{6}$/);
  assert.equal((await list(b)).code, code, "代碼不會變");
  for (const [bad, status] of [["ZZZZZZZ", 404], ["", 404], [5, 404], [(await list(a)).code, 400]]) assert.equal((await a.rpc("friend_add", { code: bad })).status, status);

  assert.deepEqual((await a.rpc("friend_add", { code: ` ${code.toLowerCase()} ` })).body, { name: "乙", state: "asked" });
  assert.equal((await a.rpc("friend_add", { code })).status, 200, "重複送出不會壞");
  assert.deepEqual((await list(a)).friends, [{ id: b.id, name: "乙", state: "asked", place: "", room: "", open: false, seen: 0, reply: "", waiting: false, left: 0, plan: 0 }], "對方答應前看不到狀態");
  assert.deepEqual((await list(b)).friends, [{ id: a.id, name: "甲", state: "asking", place: "", room: "", open: false, seen: 0, reply: "", waiting: false, left: 0, plan: 0 }]);
  assert.equal((await a.rpc("friend_invite", { id: b.id, room: "R1" })).status, 403);

  assert.equal((await a.rpc("friend_accept", { id: b.id })).status, 404, "不能替對方答應");
  assert.equal((await b.rpc("friend_accept", { id: a.id })).status, 200);
  assert.deepEqual((await list(a)).friends, [{ id: b.id, name: "乙", state: "friend", place: "menu", room: "", open: false, seen: 0, reply: "", waiting: false, left: 0, plan: 0 }]);
  assert.equal((await a.rpc("friend_invite", { id: b.id, room: " r-1 " })).status, 200);
  assert.equal((await a.rpc("friend_invite", { id: b.id, room: "" })).status, 400);
  assert.equal((await a.rpc("friend_invite", { id: c.id, room: "R1" })).status, 403);
  await a.rpc("play", { room: "R1" });
  assert.deepEqual((await list(b)).friends, [{ id: a.id, name: "甲", state: "friend", place: "game", room: "R1", open: false, seen: 0, reply: "", waiting: false, left: 0, plan: 0 }]);
  assert.equal((await b.rpc("play", { from: a.id })).body.room, "R1");
  assert.equal((await b.rpc("play", { from: a.id })).status, 404, "邀請只能用一次");
  // 已經在房裡的人邀請時指定哪一台，不受房號分配影響
  const other = randomUUID();
  await beat({ id: other, port: 7998 });
  for (const port of [7998, 7999]) {
    assert.equal((await a.rpc("friend_invite", { id: b.id, room: "R1", host: "game.test", port })).status, 200);
    assert.equal((await b.rpc("play", { from: a.id })).body.port, port);
  }
  // 約時間：只有好友看得到，過了半小時或取消就不顯示
  const now = Math.floor(Date.now() / 1000), plans = async () => [(await list(a)).plan, (await list(b)).friends[0].plan];
  for (const time of [now + 3600, now - 1000]) {
    assert.equal((await a.rpc("plan", { time })).status, 200);
    assert.deepEqual(await plans(), [time, time]);
  }
  const later = now + 3 * 86400, alone = await login("丙");
  assert.equal((await a.rpc("plan", { time: later })).status, 200);
  assert.equal((await b.rpc("plan", { time: later })).status, 200);
  assert.deepEqual([(await list(b)).plan, (await list(b)).friends[0].plan], [later, later], "約同一個時間");
  assert.equal((await b.rpc("plan", { time: 0 })).status, 200);
  assert.equal((await alone.rpc("plan", { time: later })).status, 200, "沒有好友也能約");
  for (const time of [now - 3600, now + 8 * 86400, 1.5, "1", null]) assert.equal((await a.rpc("plan", { time })).status, 400, String(time));
  assert.equal((await a.rpc("plan", { time: 0 })).status, 200);
  assert.deepEqual(await plans(), [0, 0]);
  // 對方略過時邀請的人看得到，但邀請還在，改變主意可以加入
  const reply = async () => (await list(a)).friends[0].reply;
  assert.equal(await reply(), "");
  await a.rpc("friend_invite", { id: b.id, room: "R8" });
  assert.equal(await reply(), "waiting");
  assert.equal((await b.rpc("friend_skip", { id: a.id })).status, 200);
  assert.equal(await reply(), "skipped");
  assert.equal((await a.rpc("friend_invite", { id: b.id, room: "R8" })).status, 409, "不能一直重複邀請");
  assert.equal((await b.rpc("play", { from: a.id })).body.room, "R8");
  assert.equal(await reply(), "");
  assert.equal((await b.rpc("friend_skip", { id: c.id })).status, 200, "沒有邀請也不會壞");
  await a.rpc("play", { room: "R1" });
  await beat({ id: other, maxRooms: 0 });
  assert.equal((await a.rpc("friend_invite", { id: b.id, room: "R1", host: "evil.test", port: 1 })).status, 503);
  await a.rpc("friends", { inRoom: true });
  assert.equal((await list(b)).friends[0].place, "game");
  await report(match(player(c.id, 1, 5), player(b.id, 2, 3), player(a.id, 3, 3)));
  const board = (await b.rpc("leaderboard", { board: "best_luck", friends: true })).body;
  assert.deepEqual(board.records.map(r => [r.rank, r.score]), [[1, 3], [1, 3]], "只有好友和自己，同分同名次");
  assert.deepEqual([board.own.name, board.records.filter(r => r.me).length], ["乙", 1]);
  assert.deepEqual((await b.rpc("leaderboard", { board: "wins", friends: true })).body, { records: [], own: null, last: null });
  // 遊戲伺服器說誰在房裡就算數，不必等客戶端自己講
  await a.rpc("friends");
  assert.equal((await list(b)).friends[0].place, "menu");
  const inside = async room => { await beat({ players: [{ id: a.id, room }] }); const f = (await list(b)).friends[0]; return [f.place, f.open]; };
  assert.deepEqual(await inside(""), ["game", false]);
  assert.equal((await b.rpc("play", { from: a.id })).status, 404, "滿了不能加入");
  assert.deepEqual(await inside("R7"), ["game", true]);
  assert.equal((await list(b)).friends[0].waiting, false);
  await beat({ players: [{ id: a.id, room: "R7", waiting: true }] });
  assert.equal((await list(b)).friends[0].waiting, true, "還在大廳等人");
  await beat({ players: [{ id: a.id, room: "", ends: Math.floor(Date.now() / 1000) + 100 }] });
  assert.ok(Math.abs((await list(b)).friends[0].left - 99) <= 2, "看得到還要打多久");
  await beat({ players: [{ id: a.id, room: "R7", waiting: true }] });
  assert.equal((await list(b)).friends[0].left, 0, "打完就不顯示");
  // 遊戲版本不同就進不去，不能把人帶到別台的同名房間
  await beat({ version: 248 });
  assert.deepEqual([(await b.rpc("friends", { version: 247 })).body.friends[0].open, (await b.rpc("friends", { version: 248 })).body.friends[0].open], [false, true]);
  assert.equal((await b.rpc("play", { from: a.id, version: 247 })).status, 501);
  await beat({ id: other, port: 7998, version: 247 });
  assert.equal((await b.rpc("play", { from: a.id, version: 247 })).status, 501, "朋友在另一個版本的伺服器");
  await beat({ id: other, maxRooms: 0 });
  await beat({ version: undefined });
  assert.equal((await b.rpc("play", { from: a.id })).body.room, "R7");
  assert.equal((await c.rpc("play", { from: a.id })).status, 404, "不是好友不能跟著進房");
  await a.rpc("friends");
  assert.equal((await b.rpc("play", { from: a.id })).status, 404, "回到選單就不能加入");

  const his = (await a.rpc("friend_profile", { id: b.id })).body;
  assert.deepEqual([his.stats.matches, his.jobs.length], [1, 1]);
  assert.deepEqual(his.recent.map(r => [r.map, r.mine, r.his, Math.abs(r.time - Date.now() / 1000) < 60]), [[1, 3, 2, true]]);
  assert.deepEqual(his.together, { matches: 1, allied: 0, won: 0 });
  // 不列入戰績的分隊局：同隊贏、人數不同時比平均而輸、不同隊、對方中途離開、平均 2.5 和遊戲一樣算 2 而平手
  for (const [ours, theirs, team, left] of [[[9, 1], 4, 1], [[9, 1], 6, 1], [[9, 1], 5, 2], [[9, 1], 5, 1, true], [[3, 2], 2, 1]])
    await report({ ...match(player(a.id, 1, ours[0], { team: 1 }), player(b.id, 3, ours[1], { team, left: !!left }), player(null, 2, theirs, { name: "電腦", team: 2 })), casual: true });
  assert.deepEqual((await a.rpc("friend_profile", { id: b.id })).body.together, { matches: 5, allied: 3, won: 1 });
  // 自己的隊伍與哪一隊贏，0 是平手；不是分隊的沒有這兩項
  const sides = matches => matches.map(h => [h.team, h.side]), mine = (await b.rpc("profile")).body.history;
  assert.deepEqual(sides(mine), [[1, 0], [1, 0], [2, 1], [1, 2], [1, 1], [undefined, undefined]]);
  const older = (await b.rpc("history", { skip: 0 })).body.matches;
  assert.deepEqual(sides(older).sort(), sides(mine).sort());
  // 中途離開的那一局由電腦代打，名次不算奪運；兩條路都要標出來
  assert.deepEqual([mine[1].carried, mine.filter(h => h.carried).length, older.filter(h => h.carried).length], [true, 1, 1]);
  assert.equal((await a.rpc("match_detail", { matchId: his.recent[0].matchId })).body.players.length, his.recent[0].players, "同場的那一局點得開");
  assert.equal((await a.rpc("friend_profile", { id: c.id })).status, 403, "不是好友看不到");
  // 單機的成績由玩家自己送來，只有好友看得到；格式不對的不收，也不影響名單
  const solo = async () => (await a.rpc("friend_profile", { id: b.id })).body.solo;
  assert.equal(await solo(), null);
  for (const [sent, kept] of [[{ trail: 9, titles: 12, feats: 30, extra: "x" }, 9], [{ trail: -1, titles: 1, feats: 1 }, 9], ["x", 9], [undefined, 9], [{ trail: 8, titles: 12, feats: 30 }, 8]]) {
    assert.equal((await b.rpc("friends", { solo: sent })).status, 200);
    assert.deepEqual(await solo(), { trail: kept, titles: 12, feats: 30 });
  }
  // 翻太快只少了同場紀錄，戰績照樣看得到；最多 70 次，跨過整分鐘也一定有一段超過 30
  let rushed;
  for (let i = 0; i < 70 && !(rushed && rushed.recent === undefined); i++) rushed = (await a.rpc("friend_profile", { id: b.id })).body;
  assert.deepEqual([rushed.recent, rushed.together, rushed.stats.matches, rushed.solo.trail], [undefined, undefined, 1, 8], "翻太快還看得到戰績");
  assert.equal((await b.rpc("friend_remove", { id: a.id })).status, 200);
  assert.deepEqual([(await list(a)).friends, (await list(b)).friends], [[], []]);
  const auth = { Authorization: `Bearer ${a.token}` };
  assert.equal((await post(`/v2/friend?ids=${b.id}`, {}, auth)).status, 403);
  assert.equal((await fetch(`${base}/v2/user?ids=${b.id}`, { headers: auth })).status, 403);
});

test("開放路人加入的房間列得出來，沒開放的不會說出去", async () => {
  const [a, b, c] = await Promise.all(["甲", "乙", "丙"].map(n => login(n)));
  const list = async (version) => (await c.rpc("friends", version ? { version } : {})).body.open.filter(r => r.server === fake);
  const join = room => c.rpc("play", { room, server: fake });
  await beat({ players: [{ id: a.id, room: "SHUT", waiting: true }] });
  assert.deepEqual(await list(), []);
  assert.equal((await join("SHUT")).status, 404);
  await beat({ players: [{ id: a.id, room: "GAME", open: true, ends: Math.floor(Date.now() / 1000) + 100 }, { id: b.id, room: "WAIT", waiting: true, open: true }, { id: c.id, room: "WAIT", waiting: true, open: true }] });
  const rooms = await list();
  assert.deepEqual(rooms.map(r => [r.room, r.name, r.players, r.waiting]), [["WAIT", "乙", 2, true], ["GAME", "甲", 1, false]], "還在等人的在前面");
  assert.ok(Math.abs(rooms[1].left - 99) <= 2);
  assert.deepEqual([(await join("WAIT")).body.room, (await join("WAIT")).body.port], ["WAIT", 7999]);
  assert.equal((await c.rpc("play", { room: "WAIT", server: randomUUID() })).status, 404);
  // 清單只列五間；按下加入時剛好被擠到後面的那間照樣進得去
  // 不另外登入：同一個位址每分鐘能登入的次數有限，多登入幾個會讓後面的測試登不進去
  const crowd = [1, 2, 3, 4, 5].map(() => randomUUID());
  await beat({ players: [{ id: a.id, room: "LAST", open: true, ends: Math.floor(Date.now() / 1000) + 100 }, ...crowd.map((id, i) => ({ id, room: `W${i}`, waiting: true, open: true }))] });
  assert.deepEqual([(await list()).length, (await list()).some(r => r.room === "LAST")], [5, false]);
  assert.equal((await join("LAST")).body.room, "LAST", "沒列出來但還開放的房間");
  await beat({ version: 248, players: [{ id: b.id, room: "WAIT", waiting: true, open: true }] });
  assert.deepEqual([(await list(247)).length, (await list(248)).length], [0, 1], "版本不同的不列");
  await beat({ version: undefined });
  assert.deepEqual(await list(), []);
});

test("離線的好友看得到上次上線的時間", async () => {
  const [a, b] = await Promise.all(["甲", "乙"].map(login));
  const seen = async u => { const f = (await u.rpc("friends")).body.friends[0]; return [f.state, f.place, f.seen]; };
  const before = Math.floor(Date.now() / 1000) - 5;
  await b.rpc("friend_add", { code: (await a.rpc("friends")).body.code });
  await new Promise(r => setTimeout(r, 21000));
  assert.deepEqual(await seen(b), ["asked", "", 0], "還不是好友看不到");
  assert.equal((await a.rpc("friend_accept", { id: b.id })).status, 200);
  const [, place, time] = await seen(b);
  assert.equal(place, "offline");
  assert.ok(time >= before && time <= Date.now() / 1000 - 15, `${time}`);
  const direct = await fetch(`${base}/v2/storage/seen/${a.id}`, { headers: { Authorization: `Bearer ${b.token}` } });
  assert.ok(!(await direct.text()).includes("time"), "不能繞過好友名單直接讀");
});

test("可以直接加最近同場過的人，沒同場過的不行", async () => {
  const [a, b, c, d] = await Promise.all(["甲", "乙", "丙", "丁"].map(login));
  const recent = async u => (await u.rpc("recent_players")).body.players;
  assert.deepEqual(await recent(a), []);
  assert.equal((await a.rpc("friend_add", { id: b.id })).status, 404, "還沒同場過");
  await report(match(player(a.id, 1, 5), player(null, 2, 3), player(b.id, 3, 1)));
  await report(match(player(c.id, 1, 5), player(a.id, 2, 3), player(b.id, 3, 1)));
  const last = (await a.rpc("profile")).body.history[0].matchId;
  assert.equal((await a.rpc("recent_players", { matchId: last })).body.players.length, 2);
  assert.deepEqual((await a.rpc("recent_players", { matchId: randomUUID() })).body.players, [], "只看指定的那一場");
  const seen = await recent(a);
  assert.deepEqual(seen.map(p => p.name).sort(), ["丙", "乙"].sort(), "不含自己與電腦，也不重複");
  assert.deepEqual(Object.keys(seen[0]).sort(), ["id", "name"]);
  for (const id of [d.id, a.id, "x", 5, null]) assert.equal((await a.rpc("friend_add", { id })).status, 404);
  assert.deepEqual((await a.rpc("friend_add", { id: b.id })).body, { name: "乙", state: "asked" });
  assert.equal((await b.rpc("friends")).body.friends[0].state, "asking", "還是要對方答應");
  await c.rpc("delete_account");
  assert.deepEqual((await recent(a)).map(p => p.id), [b.id]);
  for (let i = 0; i < 10; i++) await report(match(player(a.id, 1, 5)));
  assert.deepEqual(await recent(a), [], "只看最近十場");
});

test("拒絕過的人暫時不能再送好友申請，自己反悔可以加回來", async () => {
  const [a, b] = await Promise.all(["甲", "乙"].map(login));
  const code = async u => (await u.rpc("friends")).body.code;
  const [ca, cb] = [await code(a), await code(b)];
  assert.equal((await a.rpc("friend_add", { code: cb })).status, 200);
  assert.equal((await a.rpc("friend_remove", { id: b.id })).status, 200, "收回自己的申請不算拒絕");
  assert.equal((await a.rpc("friend_add", { code: cb })).status, 200);
  assert.equal((await b.rpc("friend_remove", { id: a.id })).status, 200);
  assert.equal((await a.rpc("friend_add", { code: cb })).status, 403);
  assert.deepEqual((await b.rpc("friends")).body.friends, []);
  assert.equal((await b.rpc("friend_add", { code: ca })).status, 200);
  assert.equal((await a.rpc("friend_add", { code: cb })).body.state, "friend", "對方反過來邀請就能答應");
  assert.equal((await a.rpc("friends")).body.friends[0].state, "friend");
  await b.rpc("friend_remove", { id: a.id });
  assert.equal((await a.rpc("friend_add", { code: cb })).status, 200, "移除好友不算拒絕申請");
});

test("和好友的同場紀錄只算列入戰績、雙方都打完的對局", async () => {
  const [a, b, c] = await Promise.all(["甲", "乙", "丙"].map(login));
  const records = async u => (await u.rpc("friend_records")).body.records;
  const play = (ra, rb, more = {}, extraB = {}, extraA = {}) => report({ ...match(player(a.id, ra, 5, extraA), player(b.id, rb, 4, extraB), player(c.id, 3, 1)), ...more });
  for (const r of [await play(1, 2), await play(2, 1), await play(1, 2), await play(1, 2, { casual: true }), await play(1, 2, {}, { left: true }), await play(1, 2, {}, { idle: true }), await play(1, 2, {}, {}, { idle: true })]) assert.equal(r.status, 200);
  assert.deepEqual(await records(a), [], "還不是好友");
  await a.rpc("friend_add", { code: (await b.rpc("friends")).body.code });
  assert.deepEqual(await records(a), [], "對方還沒答應");
  await b.rpc("friend_accept", { id: a.id });
  assert.deepEqual(await records(a), [{ id: b.id, matches: 3, ahead: 2, played: 4 }]);
  assert.deepEqual(await records(b), [{ id: a.id, matches: 3, ahead: 1, played: 4 }]);
});

test("今日場地只和好友比，留最高的，換一天或換設定就重新算", async () => {
  const [a, b, c] = await Promise.all(["甲", "乙", "丙"].map(login));
  const day = (shift = 0) => new Date(Date.now() + shift * 86400000).toISOString().slice(0, 10).replaceAll("-", "");
  const daily = (u, luck, extra = {}) => u.rpc("daily", { day: day(), key: "ab12_300_1", luck, ...extra });
  const scores = async (...x) => (await daily(...x)).body.scores;
  await a.rpc("friend_add", { code: (await b.rpc("friends")).body.code });
  assert.deepEqual(await scores(b, 0), [], "還沒打不算");
  await daily(c, 99);
  await daily(b, 40);
  assert.deepEqual(await scores(a, 30), [{ name: "甲", luck: 30, me: true }], "對方還沒答應就看不到");
  await b.rpc("friend_accept", { id: a.id });
  assert.deepEqual(await scores(a, 20), [{ name: "乙", luck: 40, me: false }, { name: "甲", luck: 30, me: true }], "較低的不會蓋掉");
  assert.deepEqual(await scores(a, 0, { key: "ab12_180_1" }), [], "不同設定分開");
  assert.deepEqual(await scores(a, 40), [{ name: "甲", luck: 40, me: true }, { name: "乙", luck: 40, me: false }]);
  for (const bad of [{ day: day(3) }, { day: "今天" }, { key: "a b" }, { key: "" }, { luck: -1 }, { luck: 1.5 }, { luck: 10000 }, { luck: "9" }]) assert.equal((await daily(a, 1, bad)).status, 400, JSON.stringify(bad));
  assert.equal((await a.rpc("profile")).body.stats.matches, 0, "不進戰績");
});

test("各裝置的成績分開存，互相看得到，別人看不到", async () => {
  const [a, b] = await Promise.all(["甲", "乙"].map(login));
  const [pc, phone] = [randomUUID(), randomUUID()];
  const progress = (u, device, values) => u.rpc("progress", { device, values });
  const others = async (...x) => (await progress(...x)).body.others;
  assert.deepEqual(await others(a, pc, { "career/total/wins": 3, "titles/earned/福大命大": 1 }), {});
  assert.deepEqual(await others(a, phone, { "career/total/wins": 1 }), { [pc]: { "career/total/wins": 3, "titles/earned/福大命大": 1 } });
  assert.deepEqual(await others(a, pc, { "career/total/wins": 4 }), { [phone]: { "career/total/wins": 1 } });
  assert.deepEqual(await others(a, randomUUID(), {}), { [pc]: { "career/total/wins": 4 }, [phone]: { "career/total/wins": 1 } }, "新裝置還沒有成績，只讀不存");
  assert.deepEqual(await others(b, pc, { "career/total/wins": 9 }), {});
  for (const bad of [[pc, null], [pc, []], [pc, { a: -1 }], [pc, { a: 1.5 }], [pc, { a: "1" }], [pc, { ["長".repeat(61)]: 1 }], ["pc", {}], [pc, Object.fromEntries([...Array(601).keys()].map(i => [i, 1]))]]) assert.equal((await progress(b, ...bad)).status, 400, JSON.stringify(bad).slice(0, 60));
  assert.equal((await a.rpc("profile")).body.stats.matches, 0, "不進戰績");
});

test("自己畫的場地每台裝置各存一份，別台拿得到", async () => {
  const [a, b] = await Promise.all(["甲", "乙"].map(login));
  const [pc, phone] = [randomUUID(), randomUUID()];
  const arenas = (u, device, codes) => u.rpc("arenas", { device, codes });
  const others = async (...x) => (await arenas(...x)).body.others;
  assert.deepEqual(await others(a, pc, ["LF1-aa", "LF1-b_-"]), []);
  assert.deepEqual(await others(a, phone, ["LF1-aa", "LF1-cc"]), ["LF1-b_-"], "已經有的不再列");
  assert.deepEqual(await others(a, pc, []), ["LF1-aa", "LF1-cc"], "刪光了也看得到別台的");
  assert.deepEqual(await others(a, phone, ["LF1-cc"]), [], "別台刪掉的就沒有了");
  assert.deepEqual(await others(b, pc, []), [], "別人看不到");
  for (const bad of [[pc, null], ["pc", []], [pc, ["aa"]], [pc, [1]], [pc, ["LF1-a b"]], [pc, ["LF1-" + "a".repeat(4093)]], [pc, Array(7).fill("LF1-a")]]) assert.equal((await arenas(b, ...bad)).status, 400, JSON.stringify(bad).slice(0, 60));
});

test("用代碼在另一台裝置登入同一個帳號，代碼只能用一次", async () => {
  const [pc, phone, other] = await Promise.all(["電腦", "手機", "別人"].map(login));
  const before = (await pc.rpc("profile")).body;
  assert.equal(before.devices, 1);
  const { code: old } = (await pc.rpc("device_code")).body, { code } = (await pc.rpc("device_code")).body, device = randomUUID();
  assert.match(code, /^[2-9A-HJ-NP-Z]{8}$/);
  assert.equal((await phone.rpc("device_login", { code: old, device })).status, 404, "再要一組後舊的失效");
  assert.equal((await pc.rpc("device_login", { code, device })).status, 404, "自己的代碼");
  assert.equal((await phone.rpc("device_login", { code, device: "x" })).status, 400);
  assert.equal((await phone.rpc("device_login", { code: `${code.slice(0, 4)} ${code.slice(4).toLowerCase()}`, device })).status, 200, "空格與小寫也收");
  assert.equal((await other.rpc("device_login", { code, device: randomUUID() })).status, 404, "用過了");
  const basic = { Authorization: "Basic " + Buffer.from(env.NAKAMA_SERVER_KEY + ":").toString("base64") };
  const again = await post("/v2/account/authenticate/device?create=false", { id: device }, basic);
  assert.equal(JSON.parse(Buffer.from(again.body.token.split(".")[1], "base64url")).uid, pc.id);
  assert.equal((await pc.rpc("profile")).body.devices, 2);
  assert.equal((await phone.rpc("profile")).status, 200, "手機原本的帳號不動");
  // 登出其他裝置：留下的要是自己的裝置，之後另一台的憑證與裝置編號都不能再用
  assert.equal((await pc.rpc("device_logout", { device: "x" })).status, 400);
  const stranger = await pc.rpc("device_logout", { device: randomUUID() });
  assert.equal(stranger.status, 400);
  assert.match(JSON.stringify(stranger.body), /已經不在這個帳號上/, "不在帳號上的裝置要說清楚，不是格式不對");
  const pending = (await pc.rpc("device_code")).body.code;
  // Nakama 登出以秒計，同一秒內發出的憑證不會失效
  await new Promise(done => setTimeout(done, 1100));
  assert.equal((await pc.rpc("device_logout", { device })).status, 200);
  assert.equal((await pc.rpc("profile")).status, 401, "已經發出的憑證失效");
  assert.equal((await other.rpc("device_login", { code: pending, device: randomUUID() })).status, 404, "還沒用的代碼作廢");
  const kept = await post("/v2/account/authenticate/device?create=false", { id: device }, basic);
  assert.equal(JSON.parse(Buffer.from(kept.body.token.split(".")[1], "base64url")).uid, pc.id);
  pc.token = kept.body.token;
  assert.equal((await pc.rpc("profile")).body.devices, 1, "其他裝置都解除了");
});

test("猜登入代碼有次數上限", async () => {
  const u = await login("猜");
  let last = 0;
  for (let i = 0; i < 11; i++) last = (await u.rpc("device_login", { code: "ABCD2345", device: randomUUID() })).status;
  assert.equal(last, 429);
});

test("伺服器名稱與公告照 .env，太長會截斷", async () => {
  const cut = (text, max) => [...(text || "").trim()].slice(0, max).join("").trim();
  assert.deepEqual((await (await login("甲")).rpc("profile")).body.server, { name: cut(env.SERVER_NAME, 12), notice: cut(env.SERVER_NOTICE, 40), page: !!env.DOMAIN, discord: !!env.DISCORD_WEBHOOK });
});

test("看得到有幾人正在找對手", async () => {
  const [a, b] = await Promise.all(["甲", "乙"].map(login));
  const looking = async (u, searching, version = 201) => (await u.rpc("friends", { searching, version })).body.searching;
  assert.deepEqual([await looking(a, true), await looking(b, false), await looking(b, false, 202), await looking(a, true)], [0, 1, 0, 0], "看得到同版本有人在找，不含自己");
  assert.deepEqual([await looking(a, false), await looking(b, false)], [0, 0], "取消就不算");
});

test("沒有遊戲主機或房間開滿時，玩家看得出來", async () => {
  const u = await login(), rooms = async () => (await u.rpc("friends")).body.rooms;
  assert.equal(await rooms(), "");
  await beat({ rooms: 5 });
  assert.equal(await rooms(), "full");
  await beat({ maxRooms: 0 });
  assert.equal(await rooms(), "none");
  await beat();
  assert.equal(await rooms(), "");
});

test("線上人數含選單與對局中的人，同一人只算一次", async () => {
  const online = async u => (await u.rpc("friends")).body.online, others = async u => (await u.rpc("profile")).body.others;
  // 前面的測試記下的人過了 20 到 40 秒會陸續逾時，總數隨時可能少一個，
  // 剛好碰上就換兩個新帳號整段重來；真的算錯的話每次都會錯
  for (let tries = 1; ; tries++) {
    try {
      const [a, b] = await Promise.all(["甲", "乙"].map(login));
      const before = await online(a);
      assert.ok(before >= 1);
      assert.equal(await others(a), before - 1);
      assert.equal(await others(b), before, "只看人數不會被算成在線上");
      assert.equal(await others(b), before);
      assert.equal(await online(a), before, "自己重讀不會變多");
      assert.equal(await online(b), before + 1);
      await beat({ players: [{ id: b.id, room: "" }, { id: randomUUID(), room: "" }] });
      assert.equal(await online(a), before + 2);
      return;
    } catch (e) {
      if (tries === 3) throw e;
    }
  }
});

test("沒填房號就去有真人在打的那台伺服器，也看得到有幾個人", async () => {
  const u = await login("甲"), ids = [randomUUID(), randomUUID()];
  const playing = async version => (await u.rpc("friends", { version })).body.playing;
  assert.equal((await beat({ id: ids[0], port: 7995, version: 249, open: 9 })).status, 400);
  await beat({ id: ids[0], port: 7995, version: 249 });
  assert.equal(await playing(249), 0);
  await beat({ id: ids[0], port: 7995, version: 249, open: 1 });
  await beat({ id: ids[1], port: 7994, version: 249, rooms: 5, open: 3 });
  assert.deepEqual([await playing(249), await playing(248)], [3, 0]);
  assert.equal((await u.rpc("play", { version: 249 })).body.port, 7994, "開滿房間也能接手電腦");
  for (const id of ids) await beat({ id, maxRooms: 0 });
});

test("玩家不能偽造結果，也碰不到關閉的入口", async () => {
  const u = await login("壞");
  const auth = { Authorization: `Bearer ${u.token}` };
  assert.equal((await u.rpc("report_match", match(player(u.id, 1, 999999)))).status, 403);
  assert.equal((await report(match(player(u.id, 1, 1)), "wrong")).status, 401);
  assert.equal((await post("/v2/rpc/report_match?unwrap", match(player(u.id, 1, 1)), {}, internal)).status, 401);
  const put = async (path, body) => (await fetch(base + path, { method: "PUT", headers: { ...auth, "Content-Type": "application/json" }, body: JSON.stringify(body) })).status;
  assert.equal(await put("/v2/storage", { objects: [{ collection: "player", key: "stats", value: "{\"wins\":99}" }] }), 403);
  assert.equal(await put("/v2/account", { display_name: "很長很長很長很長的名字" }), 403);
  const basic = { Authorization: "Basic " + Buffer.from(env.NAKAMA_SERVER_KEY + ":").toString("base64") };
  assert.equal((await post("/v2/account/authenticate/google?create=true", { token: "x" }, basic)).status, 403);
  assert.notEqual((await post("/v2/leaderboard/wins", { score: "99" }, auth)).status, 200);
  assert.deepEqual((await u.rpc("profile")).body.stats, { matches: 0, wins: 0, bestLuck: 0 });
});

test("同一個信箱連續猜密碼會被擋下", async () => {
  const basic = { Authorization: "Basic " + Buffer.from(env.NAKAMA_SERVER_KEY + ":").toString("base64") };
  const email = `${randomUUID()}@example.com`, statuses = [];
  for (let i = 0; i < 12; i++) statuses.push((await post("/v2/account/authenticate/email?create=false", { email: i % 2 ? email : email.toUpperCase(), password: `password${i}` }, basic)).status);
  assert.equal(statuses[0], 404);
  assert.equal(statuses.at(-1), 429, statuses.join());
});

test("HTTPS 入口不轉送遊戲伺服器專用的呼叫，偽造來源位址也躲不過限流", { skip: base === internal }, async () => {
  for (const path of ["/v2/rpc/report_match", "/v2/rpc/REPORT_MATCH", "/v2/rpc/server%5Fheartbeat", "/v2/rpc/ban", "//v2/rpc/report_match"])
    assert.equal((await fetch(`${base}${path}?http_key=${env.NAKAMA_HTTP_KEY}`, { method: "POST", body: "{}" })).status, 404, path);
  const basic = { Authorization: "Basic " + Buffer.from(env.NAKAMA_SERVER_KEY + ":").toString("base64") };
  const statuses = [];
  for (let i = 0; i < 25; i++) statuses.push((await post("/v2/account/authenticate/email?create=false", { email: `${randomUUID()}@example.com`, password: "password" }, { ...basic, "X-Forwarded-For": `203.0.113.${i}` })).status);
  assert.equal(statuses.at(-1), 429, statuses.join());
});

test("停用的帳號從排行榜消失，恢復後名次也回來", async () => {
  const a = await login("甲"), b = await login("乙");
  const { code } = (await b.rpc("friends")).body;
  // 看好友排行榜，才不會被之前測試留下的高分擠掉
  await a.rpc("friend_add", { code });
  await b.rpc("friend_accept", { id: a.id });
  const ban = async off => assert.equal((await post(`/v2/rpc/ban?unwrap&http_key=${env.NAKAMA_HTTP_KEY}`, { code, off }, {}, internal)).status, 200);
  const play = () => report(match(player(b.id, 1, 90), player(a.id, 2, 10), player(null, 3, 5), player(null, 4, 1)));
  const shown = async () => (await a.rpc("leaderboard", { board: "best_luck", friends: true })).body.records.some(r => r.name === "乙");
  assert.equal((await b.rpc("ban", { code })).status, 403);
  assert.equal((await play()).body.ranked, true);
  assert.equal(await shown(), true);
  const banned = async () => (await beat({ players: [{ id: a.id, room: "" }, { id: b.id, room: "" }] })).body.banned;
  assert.deepEqual(await banned(), []);
  await ban(false);
  assert.deepEqual(await banned(), [b.id], "遊戲伺服器才知道要請誰離開");
  assert.equal(await shown(), false);
  // 停用時還在打的那一局照樣收下，但不會讓他回到榜上
  assert.equal((await play()).body.ranked, true);
  assert.equal(await shown(), false);
  await ban(true);
  assert.deepEqual(await banned(), []);
  assert.equal(await shown(), true);
});

test("格式不合的結果一律拒絕", async () => {
  const id = randomUUID();
  const bad = [
    {}, { ...match(player(null, 1, 1)), matchId: "x" }, match(), match(player("nope", 1, 1)),
    match(player(id, 1, 1), player(id, 2, 1)), match(player(null, 9, 1)), match(player(null, 1, -1)), match(player(null, 1, 1.5)),
    match(...Array.from({ length: 9 }, () => player(null, 1, 1))), match(null),
  ];
  for (const b of bad) assert.equal((await report(b)).status, 400, JSON.stringify(b));
});
