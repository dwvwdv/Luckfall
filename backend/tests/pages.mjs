// 把線上的每一頁都填滿再打開一次，字或按鈕超出畫面就失敗：node tests/pages.mjs（讀 ../.env）。
// 需要 godot 在 PATH、專案已建置並匯入，而且 nakama 已啟動。每次都用新帳號，不影響既有資料。
import { spawn } from "node:child_process";
import { connect, createServer } from "node:net";
import { randomUUID } from "node:crypto";
import { mkdirSync, mkdtempSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

const read = path => readFileSync(new URL(path, import.meta.url), "utf8");
const env = Object.fromEntries(read("../.env").split("\n").filter(l => l && !l.startsWith("#")).map(l => [l.slice(0, l.indexOf("=")), l.slice(l.indexOf("=") + 1)]));
const base = "http://127.0.0.1:7350";
const version = Number(read("../../shared/Net/Wire.cs").match(/byte Version = (\d+)/)[1]);
const maps = read("../../shared/Map/Maps.cs").match(/List<ArenaMap> All = \[(.*?)\]/)[1].split(",").length;

async function post(path, body, headers = {}) {
  const r = await fetch(base + path, { method: "POST", headers, body: JSON.stringify(body) });
  if (!r.ok) throw Object.assign(new Error(`${path.split("?")[0]} ${r.status} ${await r.text()}`), { status: r.status });
  return r.json();
}
const server = (id, body) => post(`/v2/rpc/${id}?unwrap&http_key=${env.NAKAMA_HTTP_KEY}`, body);

async function login(name) {
  const device = randomUUID(), basic = { Authorization: "Basic " + Buffer.from(env.NAKAMA_SERVER_KEY + ":").toString("base64") };
  const enter = () => post("/v2/account/authenticate/device?create=true", { id: device }, basic);
  // 每個位址每分鐘只能登入 60 次，剛跑完別的檢查時要等到下一分鐘
  const { token } = await enter().catch(async e => {
    if (e.status !== 429) throw e;
    await new Promise(r => setTimeout(r, 61000 - Date.now() % 60000));
    return enter();
  });
  const user = { device, id: JSON.parse(Buffer.from(token.split(".")[1], "base64url")).uid, name };
  user.rpc = (id, payload = {}) => post(`/v2/rpc/${id}?unwrap`, payload, { Authorization: `Bearer ${token}` });
  await user.rpc("rename", { name });
  return user;
}

// 名字都用最寬的八個字
const me = await login("我的名字有八個字"), crowd = [];
for (let i = 0; i < 24; i++) crowd.push(await login("龍鳳龜麟福祿壽" + "一二三四五六七八九十甲乙丙丁戊己庚辛壬癸子丑寅卯"[i]));

const player = (u, rank, turn, extra) => ({ userId: u.id, name: u.name, profession: (turn + rank) % 8, luck: 900 - rank, rank, hits: 88, taken: 88, left: false, ...extra });
const rounds = 60, second = rounds - 20;
for (let i = 0; i < rounds; i++) {
  // 前二十名都贏兩次以上，自己只贏一次，排行榜才會多出「你是第幾名」；每種場地都打過
  const rivals = Array.from({ length: 7 }, (_, k) => crowd[(i + k * 3) % crowd.length]), mine = i === 0 ? 1 : 8;
  const seats = rivals.map((u, k) => player(u, mine === 1 ? k + 2 : k + 1, i));
  // 戰績第一頁的最後一列起是四場分隊局，不列入的原因也寫滿；第二頁都是自己中途離開。
  // 時間只記到秒，隔開才確定哪些在第二頁
  if (i === second) await new Promise(r => setTimeout(r, 1100));
  const odd = i <= rounds - 10 && i > rounds - 14, team = p => odd ? { ...p, team: p.rank % 4 < 2 ? 1 : 2 } : p;
  await server("report_match", { matchId: randomUUID(), map: i % maps, seconds: 300, casual: odd, why: odd ? ["分隊", "福袋滿天", "自己畫的場地", "改過時間", "對手都離開了"] : [],
    players: [...seats, player(me, mine, i, { left: i >= second && i < rounds - 10 })].sort((a, b) => a.rank - b.rank).map(team) });
}

// 好友名單的每一種狀態都要有；其他人是最近同場過的
// 名單最後一位是 away，分隊局裡也有他，比戰績的頁面才會多一行
const [waiting, inviter, away, planner, playing, asking, asked] = crowd;
const code = (await me.rpc("friends")).code;
for (const f of [waiting, inviter, away, planner, playing, asking]) {
  await f.rpc("friend_add", { code });
  if (f !== asking) await me.rpc("friend_accept", { id: f.id });
}
await me.rpc("friend_add", { id: asked.id });
await away.rpc("friends", { solo: { trail: 9, titles: 28, feats: 38 } });
const hour = 3600, soon = (Math.floor(Date.now() / 1000 / hour) + 30) * hour;
await planner.rpc("plan", { time: soon });
await me.rpc("plan", { time: soon + hour });
// 多一台裝置，帳號頁才有「登出其他裝置」
await crowd.at(-1).rpc("device_login", { code: (await me.rpc("device_code")).code, device: randomUUID() });

// 假的遊戲伺服器要一直報到，房間與好友的狀態才留得住
const fake = randomUUID();
const beat = (maxRooms = 50) => server("server_heartbeat", { id: fake, host: "game.test", port: 7999, rooms: 0, maxRooms, cert: "CERT", version,
  players: crowd.map((u, i) => ({ id: u.id, room: `ROOM${i}`, open: true, ...(u === waiting || i % 2 ? { waiting: true } : { ends: Math.floor(Date.now() / 1000) + 300 }) })).filter(p => ![planner.id, away.id].includes(p.id)) });
await beat();
await inviter.rpc("friend_invite", { id: me.id, room: "ROOM88" });
const beating = setInterval(() => beat().catch(e => console.log(e.message)), 5000);

// 遊戲走這條慢 0.7 秒的路，等回覆的樣子每一頁都會量到
const slow = createServer(game => {
  const nakama = connect(7350, "127.0.0.1");
  game.on("data", d => setTimeout(() => nakama.writable && nakama.write(d), 700)).on("close", () => nakama.destroy()).on("error", () => nakama.destroy());
  nakama.on("data", d => game.write(d)).on("close", () => game.destroy()).on("error", () => game.destroy());
}).listen(0, "127.0.0.1");
await new Promise(ready => slow.once("listening", ready));

const walk = kind => new Promise(done => {
  const home = mkdtempSync(join(tmpdir(), "pages")), data = join(home, "godot/app_userdata/奪運 Luckfall");
  mkdirSync(data, { recursive: true });
  writeFileSync(join(data, "account.cfg"), `[backend]\n\nurl="http://127.0.0.1:${slow.address().port}"\ndevice="${me.device}"\n`);
  const args = ["--headless", "--path", fileURLToPath(new URL("../..", import.meta.url)), "-s", "tests/menus.gd", "--", "--pages=online", ...kind];
  const run = spawn("godot", args, { env: { ...process.env, XDG_DATA_HOME: home }, timeout: 240000 });
  let log = "";
  for (const out of [run.stdout, run.stderr]) out.on("data", d => { log += d; process.stdout.write(d); });
  run.on("close", () => done(log.includes("MENUS_OK") && !/Exception|SCRIPT ERROR/.test(log)));
});
let good = true;
for (const kind of [[], ["--handheld"]]) good = await walk(kind) && good;

clearInterval(beating);
slow.close();
await beat(0);
process.exitCode = good ? 0 : 1;
