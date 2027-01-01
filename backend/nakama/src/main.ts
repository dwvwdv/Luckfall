/// <reference types="nakama-runtime" />

// 奪運後端：帳號、玩家資料、配對交接、對局結果、排行榜。
// 對局本身在 Godot 伺服器模擬（設計基準 12、15 節），這裡只管對局前後的事。
//
// Nakama 的 JS 執行環境有兩個限制：註冊用的函式必須是頂層具名函式、名稱必須是字串常數；
// 全域變數不會在各個 VM 之間共享，所以狀態一律放資料庫。

const SYSTEM_USER = "00000000-0000-0000-0000-000000000000";
const NOTIFY_MATCHED = 100;
const NOTIFY_NO_SERVER = 101;
/** 遊戲伺服器每 15 秒回報一次，漏掉兩次以上就當作離線。 */
const SERVER_TIMEOUT = 40;
const MAX_PLAYERS = 8;
const MAX_NAME = 8;
const MAX_ROOM = 6;
const DEFAULT_NAME = "無名氏";
/** 伺服器名稱與公告各是一行，超過就截斷。 */
const MAX_SERVER_NAME = 12;
const MAX_NOTICE = 40;
const HISTORY_KEEP = 20;
/** 往前翻時一頁幾場，和客戶端戰績頁的列數相同。 */
const HISTORY_PAGE = 10;
const VERSUS_KEEP = 5;
/** 最近幾場同場過的人可以直接加好友。 */
const RECENT_MATCHES = 10;
const BOARD_SIZE = 20;
/** 今日場地：單局氣運的合理上限，以及每人一天最多記幾種設定。 */
const DAILY_MAX = 9999, DAILY_KEYS = 40;
/** 至少這麼多名有帳號、而且沒有掛機的玩家才列入戰績與排行榜，避免獨自打電腦或掛著第二個帳號刷分。 */
const RANKED_MIN = 2;
/** 換裝置登入的代碼。 */
const LOGIN_CODE_LENGTH = 8, LOGIN_CODE_SECONDS = 300;
/** 一台裝置的成績最多幾項，以及一個帳號最多記幾台裝置。 */
const PROGRESS_VALUES = 600, PROGRESS_DEVICES = 10;
/** 一台裝置最多存幾張自己畫的場地，以及場地代碼的樣子；內容由遊戲讀的時候檢查。 */
const ARENAS = 6, ARENA_CODE = /^LF1-[\w-]{1,4092}$/;
/** 票證只用來進場，之後靠遊戲伺服器的重連憑證。 */
const TICKET_SECONDS = 90;

const MAX_FRIENDS = 50;
/** 被拒絕的好友申請，隔這麼久才能再送一次。 */
const REFUSED_SECONDS = 7 * 86400;
/** 好友代碼就是 Nakama 的 username；去掉 0、1、I、O 免得唸錯。 */
const CODE_LETTERS = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
const CODE = /^[2-9A-HJ-NP-Z]{6}$/;
/** 選單每 5 秒讀一次好友名單，這麼久沒讀就當作離線。 */
const PRESENCE_SECONDS = 20;
/** 進房後由遊戲伺服器的登記續期，離開房間或閃退後這麼久就不再是對局中。 */
const PLAYING_SECONDS = 40;
/** 開放的房間最多列幾間，畫面一頁剛好放得下。 */
const OPEN_ROOMS = 5;
/** 上次上線的時間最多這麼久寫一次資料庫；只用來顯示幾分鐘前、幾天前。 */
const SEEN_SECONDS = 300;
/** 約好的時間最遠可以是多久以後，以及過了多久就不再顯示。 */
const PLAN_AHEAD = 7 * 86400, PLAN_LATE = 1800;
/** 約在這麼多秒以後才到 Discord 說一聲。 */
const PLAN_CALL = 600;
const INVITE_SECONDS = 180;
/** Discord 通知最多多久一次。 */
const CALL_SECONDS = 600;

/** 每週一 00:00（台灣時間）換週，也就是 UTC 週日 16:00；兩個常數要一致。 */
const WEEK_RESET = "0 16 * * 0";
const WEEK_ORIGIN = 3 * 86400 + 16 * 3600;

/** 某個職業列入戰績的場數與奪運次數。 */
interface JobStats { matches: number; wins: number }
/** weekWins 只在 week 是本週時有效；jobs 以職業編號為鍵。早期的資料沒有這三欄。 */
interface Stats { matches: number; wins: number; bestLuck: number; week?: number; weekWins?: number; jobs?: { [profession: string]: JobStats } }
/** 分隊局才有 team 與 side：自己在哪一隊、哪一隊贏（0 是平手）。中途離開或掛機、由電腦代打的才有 carried，那一局的名次不算奪運。 */
interface HistoryEntry { matchId: string; time: number; map: number; rank: number; players: number; luck: number; profession: number; ranked: boolean; team?: number; side?: number; carried?: boolean }
interface GameServer { id: string; host: string; port: number; rooms: number; maxRooms: number; cert: string; version: number; open: number; time: number }
interface Handoff { host: string; port: number; room: string; ticket: string; cert: string }
interface ReportedPlayer { userId: string | null; name: string; profession: number; luck: number; rank: number; hits: number; taken: number; left: boolean; idle: boolean; team: number; with?: string }
/** state：friend 互為好友、asked 我送出的、asking 對方送來的。room 是對方邀請我去的房號，open 表示對方的房間還有空位、可以直接加入。 */
interface FriendRow { id: string; name: string; state: string; place: string; room: string; open: boolean; seen: number; reply: string; waiting: boolean; left: number; plan: number }
/** 房裡發出的邀請會記下是哪一台，因為配對的房間不是用房號決定在哪台。 */
/** skipped：對方按了「略過」，讓邀請的人知道不用等。 */
interface Invite { room: string; server: string; skipped?: boolean; waiting?: boolean }
/** 房主開放路人加入、現在還進得去的房間；name 是裡面的其中一人，waiting 是還在大廳等人，left 是這一局還剩幾秒。 */
interface OpenRoom { server: string; room: string; name: string; players: number; waiting: boolean; left: number }
/** 不列入戰績的原因最多幾項、每項幾個字，由遊戲伺服器寫好。 */
const MAX_WHY = 6, MAX_WHY_TEXT = 12;
interface Report { matchId: string; map: number; seconds: number; casual: boolean; why: string[]; players: ReportedPlayer[]; series: Series | null }
/** 剛分出總冠軍的系列賽，累計氣運高的在前。 */
interface Series { games: number; standings: { name: string; score: number }[] }

function InitModule(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, initializer: nkruntime.Initializer) {
  if (!ctx.env["TICKET_SECRET"] || ctx.env["TICKET_SECRET"].length < 32) throw new Error("TICKET_SECRET 至少要 32 個字元");

  // 勝場只增不減，用 BEST 才不會被同時回報的較舊數字蓋掉
  nk.leaderboardCreate("wins", true, nkruntime.SortOrder.DESCENDING, nkruntime.Operator.BEST, null, null, true);
  nk.leaderboardCreate("best_luck", true, nkruntime.SortOrder.DESCENDING, nkruntime.Operator.BEST, null, null, true);

  nk.leaderboardCreate("week_wins", true, nkruntime.SortOrder.DESCENDING, nkruntime.Operator.BEST, WEEK_RESET, null, true);

  initializer.registerRpc("profile", rpcProfile);
  initializer.registerRpc("match_detail", rpcMatchDetail);
  initializer.registerRpc("history", rpcHistory);
  initializer.registerRpc("map_stats", rpcMapStats);
  initializer.registerRpc("rename", rpcRename);
  initializer.registerRpc("change_password", rpcChangePassword);
  initializer.registerRpc("delete_account", rpcDeleteAccount);
  initializer.registerRpc("device_code", rpcDeviceCode);
  initializer.registerRpc("device_login", rpcDeviceLogin);
  initializer.registerRpc("device_logout", rpcDeviceLogout);
  initializer.registerRpc("play", rpcPlay);
  initializer.registerRpc("leaderboard", rpcLeaderboard);
  initializer.registerRpc("friends", rpcFriends);
  initializer.registerRpc("recent_players", rpcRecentPlayers);
  initializer.registerRpc("friend_records", rpcFriendRecords);
  initializer.registerRpc("daily", rpcDaily);
  initializer.registerRpc("progress", rpcProgress);
  initializer.registerRpc("arenas", rpcArenas);
  initializer.registerRpc("friend_add", rpcFriendAdd);
  initializer.registerRpc("friend_accept", rpcFriendAccept);
  initializer.registerRpc("friend_remove", rpcFriendRemove);
  initializer.registerRpc("friend_invite", rpcFriendInvite);
  initializer.registerRpc("friend_profile", rpcFriendProfile);
  initializer.registerRpc("friend_skip", rpcFriendSkip);
  initializer.registerRpc("plan", rpcPlan);
  initializer.registerRpc("report_match", rpcReportMatch);
  initializer.registerRpc("server_heartbeat", rpcServerHeartbeat);
  initializer.registerRpc("ban", rpcBan);

  initializer.registerMatchmakerMatched(onMatched);
  initializer.registerLeaderboardReset(announceWeek);
  initializer.registerRtBefore("MatchmakerAdd", beforeMatchmakerAdd);
  initializer.registerRtAfter("MatchmakerAdd", afterMatchmakerAdd);
  initializer.registerBeforeAuthenticateDevice(beforeDeviceLogin);
  initializer.registerBeforeAuthenticateEmail(beforeEmailLogin);

  // 用不到的入口全部關掉：客戶端不能直接寫資料、改名、刪帳號與好友都要經過上面的 RPC、
  // 只用裝置與信箱登入、不提供聊天與轉送對局。
  initializer.registerBeforeWriteStorageObjects(rejectRequest);
  initializer.registerBeforeUpdateAccount(rejectRequest);
  initializer.registerBeforeDeleteAccount(rejectRequest);
  initializer.registerBeforeAuthenticateCustom(rejectRequest);
  initializer.registerBeforeAuthenticateApple(rejectRequest);
  initializer.registerBeforeAuthenticateFacebook(rejectRequest);
  initializer.registerBeforeAuthenticateFacebookInstantGame(rejectRequest);
  initializer.registerBeforeAuthenticateGameCenter(rejectRequest);
  initializer.registerBeforeAuthenticateGoogle(rejectRequest);
  initializer.registerBeforeAuthenticateSteam(rejectRequest);
  initializer.registerBeforeAddFriends(rejectRequest);
  initializer.registerBeforeDeleteFriends(rejectRequest);
  initializer.registerBeforeBlockFriends(rejectRequest);
  initializer.registerBeforeListFriendsOfFriends(rejectRequest);
  initializer.registerBeforeGetUsers(rejectRequest);
  initializer.registerRtBefore("ChannelJoin", rejectRealtime);
  initializer.registerRtBefore("MatchCreate", rejectRealtime);
  initializer.registerRtBefore("MatchJoin", rejectRealtime);
  initializer.registerRtBefore("PartyCreate", rejectRealtime);
  initializer.registerRtBefore("PartyJoin", rejectRealtime);

  logger.info("奪運後端已載入");
}

function rejectRequest(): void {
  throw fail(nkruntime.Codes.PERMISSION_DENIED, "不開放");
}

function rejectRealtime(): void {
  throw fail(nkruntime.Codes.PERMISSION_DENIED, "不開放");
}

function fail(code: nkruntime.Codes, message: string): nkruntime.Error {
  return { code: code, message: message };
}

function requireUser(ctx: nkruntime.Context): string {
  if (!ctx.userId) throw fail(nkruntime.Codes.UNAUTHENTICATED, "需要登入");
  return ctx.userId;
}

function parse(payload: string): any {
  let value: any = null;
  try { value = JSON.parse(payload || "{}"); } catch (e) { /* 下面一起回報 */ }
  if (value === null || typeof value !== "object" || Array.isArray(value)) throw fail(nkruntime.Codes.INVALID_ARGUMENT, "內容必須是 JSON 物件");
  return value;
}

/** 規則和遊戲端的 Wire.CleanName 一致：去掉控制與格式字元、看不見的字與特別寬的破折號，最多 8 個字。 */
function cleanName(raw: any): string { return cleanText(raw, MAX_NAME) || DEFAULT_NAME; }

function cleanText(raw: any, max: number): string {
  if (typeof raw !== "string") return "";
  const text = raw.replace(/[\u0000-\u001f\u007f-\u009f\u00ad\u0600-\u0605\u061c\u06dd\u070f\u115f\u1160\u180e\u200b-\u200f\u2028-\u202e\u2060-\u206f\u2800\u2e3a\u2e3b\u3164\ufeff\uffa0\ufff9-\ufffb]/g, "").trim();
  let result = "", count = 0;
  for (let i = 0; i < text.length && count < max; count++) {
    const code = text.charCodeAt(i);
    const next = text.charCodeAt(i + 1);
    // 看不見的標籤字元（U+E0000 起）；Nakama 的正規表示式認不得拆成兩半的字
    if (code === 0xdb40 && next >= 0xdc00 && next <= 0xdc7f) { i += 2; count--; continue; }
    if (code >= 0xd800 && code <= 0xdbff && next >= 0xdc00 && next <= 0xdfff) { result += text.substr(i, 2); i += 2; continue; }
    // 落單的代理字元無法編碼成 UTF-8
    if (code < 0xd800 || code > 0xdfff) result += text.charAt(i);
    i++;
  }
  return result.trim();
}

function cleanRoom(raw: any): string {
  return typeof raw === "string" ? raw.replace(/[^0-9A-Za-z\u4e00-\u9fff]/g, "").substr(0, MAX_ROOM).toUpperCase() : "";
}

// ---- 登入限流 ----

/** 固定時間窗計數，放在 Nakama 這個程序共用的快取裡；多個請求同時到時可能少算幾次，擋濫用足夠了。 */
function limit(nk: nkruntime.Nakama, what: string, max: number, seconds: number): void {
  if (over(nk, what, max, seconds)) throw fail(nkruntime.Codes.RESOURCE_EXHAUSTED, "嘗試太多次，請稍後再試");
}

/** 記一次，回傳這段時間內是不是已經超過。 */
function over(nk: nkruntime.Nakama, what: string, max: number, seconds: number): boolean {
  const key = "limit:" + what + ":" + Math.floor(Date.now() / 1000 / seconds);
  const count = nk.localcacheGet(key, 0) + 1;
  nk.localcachePut(key, count, seconds);
  return count > max;
}

function beforeDeviceLogin(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, data: nkruntime.AuthenticateDeviceRequest): nkruntime.AuthenticateDeviceRequest {
  limit(nk, "device:" + ctx.clientIp, 60, 60);
  // 好友代碼由後端發；自己挑的名字可以躲過停用工具，也可能和別人的代碼只差大小寫
  data.username = undefined;
  return data;
}

/** 位址和信箱各算一次：前者擋一個人試很多帳號，後者擋很多位址試同一個帳號。 */
function beforeEmailLogin(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, data: nkruntime.AuthenticateEmailRequest): nkruntime.AuthenticateEmailRequest {
  limit(nk, "ip:" + ctx.clientIp, 20, 60);
  const email = data.account && data.account.email;
  if (email) limit(nk, "email:" + nk.sha256Hash(email.toLowerCase()), 10, 600);
  data.username = undefined;
  return data;
}

// ---- 配對與交接 ----

/**
 * 給遊戲伺服器離線驗證的進場票證：`userId.到期秒數.房號.名字.亂數.簽章`。
 * 配對產生的房號前面加 ~，伺服器據此分辨陌生人的房間與朋友約好的房間。userId 去掉連字號，名字與簽章是 base64url；簽章為前五段的 HMAC-SHA256。
 */
function issueTicket(ctx: nkruntime.Context, nk: nkruntime.Nakama, userId: string, name: string, room: string, matched: boolean): string {
  const body = [
    userId.replace(/-/g, ""),
    Math.floor(Date.now() / 1000) + TICKET_SECONDS,
    (matched ? "~" : "") + room,
    nk.base64UrlEncode(name, false),
    nk.uuidv4().substr(0, 8),
  ].join(".");
  return body + "." + nk.base64UrlEncode(nk.hmacSha256Hash(body, ctx.env["TICKET_SECRET"]), false);
}

function handoff(ctx: nkruntime.Context, nk: nkruntime.Nakama, server: GameServer, userId: string, name: string, room: string, matched: boolean): Handoff {
  return { host: server.host, port: server.port, room: room, ticket: issueTicket(ctx, nk, userId, name, room, matched), cert: server.cert };
}

/** 還在回報的伺服器，依編號排序，讓所有請求看到相同的順序。 */
function liveServers(nk: nkruntime.Nakama): GameServer[] {
  const oldest = Math.floor(Date.now() / 1000) - SERVER_TIMEOUT;
  const objects = nk.storageList(SYSTEM_USER, "servers", 100).objects || [];
  return objects.map(function (o) { return o.value as GameServer; })
    .filter(function (s) { return s.time >= oldest; })
    .sort(function (a, b) { return a.id < b.id ? -1 : 1; });
}

/** 連線格式的版本，每次改版加一。沒帶版本的客戶端回傳 0，照舊放行，由遊戲伺服器判斷。 */
function clientVersion(raw: any): number { return isInt(raw, 1, 255) ? raw : 0; }

function sameVersion(servers: GameServer[], version: number): GameServer[] {
  return version === 0 ? servers : servers.filter(function (s) { return s.version === version; });
}

/** 那間房在一台開著、但版本和我不同的伺服器上。 */
function onOther(live: GameServer[], same: GameServer[], room: Invite): boolean {
  const there = function (s: GameServer) { return s.id === room.server; };
  return live.some(there) && !same.some(there);
}

/** 有伺服器開著，但沒有一台能和這個版本的遊戲連線。 */
function isOutdated(servers: GameServer[], version: number): boolean {
  return servers.length > 0 && sameVersion(servers, version).length === 0;
}

function hasRoom(s: GameServer): boolean { return s.rooms < s.maxRooms; }

/** 配對好的一組人：放到最空的伺服器。 */
function emptiestServer(servers: GameServer[]): GameServer | null {
  return servers.filter(hasRoom).sort(function (a, b) { return a.rooms / a.maxRooms - b.rooms / b.maxRooms; })[0] || null;
}

/** 公開房裡有真人、還能接手電腦的伺服器，人最多的優先。 */
function busiestServer(servers: GameServer[]): GameServer | null {
  return servers.filter(function (s) { return s.open > 0; }).sort(function (a, b) { return b.open - a.open; })[0] || null;
}

/**
 * 自己進場的人：同一個房號一定要到同一台，所以用房號決定；沒有房號就去有真人在打的那台，都沒有就集中到第一台有空房的，
 * 人才不會散在各台的公開房。伺服器數量變動的瞬間，同房號的人可能被分到不同台。
 */
function serverForRoom(nk: nkruntime.Nakama, servers: GameServer[], room: string): GameServer | null {
  if (room === "") return busiestServer(servers) || servers.filter(hasRoom)[0] || servers[0] || null;
  let best: GameServer | null = null, bestScore = "";
  servers.forEach(function (s) {
    const score = nk.sha256Hash(room + s.id);
    if (score > bestScore) { best = s; bestScore = score; }
  });
  return best;
}

/** 架站者用 ban.sh 停用或恢復帳號。直接改資料庫的話，已經登入的人還能再用一陣子。 */
function rpcBan(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  if (ctx.userId) throw fail(nkruntime.Codes.PERMISSION_DENIED, "只有架站者能停用帳號");
  const p = parse(payload);
  const target = typeof p.code === "string" && /^[0-9A-Za-z]{6,20}$/.test(p.code) ? nk.usersGetUsername([p.code])[0] : undefined;
  if (!target) throw fail(nkruntime.Codes.NOT_FOUND, "沒有這個好友代碼");
  if (p.off === true) {
    nk.usersUnbanId([target.userId]);
    nk.localcacheDelete("banned:" + target.userId);
    rankFromStats(nk, [target.userId]);
  } else {
    nk.usersBanId([target.userId]);
    // 還在房裡的話，遊戲伺服器下次登記時會請他離開
    nk.localcachePut("banned:" + target.userId, "1", 86400);
    ["wins", "week_wins", "best_luck"].forEach(function (board) { nk.leaderboardRecordDelete(board, target.userId); });
  }
  logger.info("帳號 %s 已%s", target.userId, p.off === true ? "恢復" : "停用");
  return "{}";
}

/** 遊戲伺服器以 http_key 登記自己；maxRooms 為 0 表示下線。 */
function rpcServerHeartbeat(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  if (ctx.userId) throw fail(nkruntime.Codes.PERMISSION_DENIED, "只有遊戲伺服器能登記");
  const s = parse(payload);
  if (typeof s.id !== "string" || !UUID.test(s.id) || typeof s.host !== "string" || !/^[0-9A-Za-z.:-]{1,253}$/.test(s.host) ||
      !isInt(s.port, 1, 65535) || !isInt(s.rooms, 0, 10000) || !isInt(s.maxRooms, 0, 10000) || typeof s.cert !== "string" || s.cert.length > 4096 || s.version !== undefined && !isInt(s.version, 1, 255) || s.open !== undefined && !isInt(s.open, 0, MAX_PLAYERS) ||
      !Array.isArray(s.players || []) || (s.players || []).length > 1000 || !(s.players || []).every(function (p: any) { return p && typeof p.id === "string" && UUID.test(p.id) && typeof p.room === "string" && (p.waiting === undefined || typeof p.waiting === "boolean") && (p.open === undefined || typeof p.open === "boolean") && (p.ends === undefined || isInt(p.ends, 0, 1e11)); }))
    throw fail(nkruntime.Codes.INVALID_ARGUMENT, "伺服器資料格式不合");
  countOnline(nk, (s.players || []).map(function (p: { id: string }) { return p.id; }), PLAYING_SECONDS);
  (s.players || []).forEach(function (p: { id: string; room: string; waiting?: boolean; ends?: number }) {
    setPlace(nk, p.id, "game");
    if (p.ends) nk.localcachePut("ends:" + p.id, String(p.ends), PLAYING_SECONDS); else nk.localcacheDelete("ends:" + p.id);
    const at: Invite = { room: cleanRoom(p.room), server: s.id, waiting: p.waiting === true };
    // 沒有空位時房號是空白
    if (at.room === "") nk.localcacheDelete("room:" + p.id); else nk.localcachePut("room:" + p.id, JSON.stringify(at), PLAYING_SECONDS);
  });
  const now = Math.floor(Date.now() / 1000);
  const key = { collection: "servers", key: s.id, userId: SYSTEM_USER };
  // 關門中的伺服器還有對局在打，停用的帳號照樣要請出去
  const banned = JSON.stringify({ banned: (s.players || []).map(function (p: { id: string }) { return p.id; }).filter(function (p: string) { return nk.localcacheGet("banned:" + p, "") !== ""; }) });
  if (s.maxRooms === 0) { nk.storageDelete([key]); nk.localcacheDelete("open:" + s.id); return banned; }
  announceRoom(ctx, logger, nk, s.players || []);
  keepOpenRooms(nk, s.id, s.players || []);
  const value: GameServer = { id: s.id, host: s.host, port: s.port, rooms: s.rooms, maxRooms: s.maxRooms, cert: s.cert, version: s.version || 0, open: s.open || 0, time: now };
  const isNew = nk.storageRead([key]).length === 0;
  nk.storageWrite([{ collection: key.collection, key: key.key, userId: key.userId, value: value, permissionRead: 0, permissionWrite: 0 }]);
  if (isNew) {
    logger.info("遊戲伺服器 %s:%d 上線", s.host, s.port);
    // 清掉沒有正常下線的舊資料。同一個位址只會有一台，當掉重開後還留著舊的，玩家會拿到舊憑證而連不上
    const dead = (nk.storageList(SYSTEM_USER, "servers", 100).objects || []).filter(function (o) {
      return o.value["time"] < now - 3600 || o.key !== s.id && o.value["host"] === s.host && o.value["port"] === s.port;
    });
    if (dead.length > 0) nk.storageDelete(dead.map(function (o) { return { collection: o.collection, key: o.key, userId: SYSTEM_USER }; }));
  }
  return banned;
}

/** 條件由伺服器決定，只採用客戶端的版本：不同版本的人不能同場。 */
function beforeMatchmakerAdd(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, envelope: nkruntime.EnvelopeMatchmakerAdd): nkruntime.EnvelopeMatchmakerAdd {
  const add: any = envelope.matchmakerAdd;
  add.minCount = 2;
  add.maxCount = MAX_PLAYERS;
  const version = "v" + clientVersion(Number((add.stringProperties || {}).version));
  // 同一個帳號在兩台裝置上配對時，不會配到自己
  const me = "u" + (ctx.userId || "").replace(/-/g, "");
  add.query = "+properties.version:" + version + " -properties.user:" + me;
  add.stringProperties = { version: version, user: me };
  add.numericProperties = {};
  delete add.countMultiple;
  return envelope;
}

/**
 * 到架伺服器的人指定的 Discord 頻道喊一聲。沒設定就什麼都不做。
 * 同一種通知十分鐘最多一次，送不出去也不影響遊戲。網址等同密鑰，紀錄裡不寫出來。
 * @param say 收到伺服器的名字，與把玩家取的名字變成純文字的方法，回傳要說的話；空字串就不說。
 * @param room 有房號時，最後的連結直接打開那間房的說明頁。
 */
function callOut(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, kind: string, say: (server: string, plain: (text: string) => string) => string, room?: string): void {
  const url = ctx.env["DISCORD_WEBHOOK"] || "";
  if (!/^https?:\/\//.test(url) || nk.localcacheGet("called:" + kind, "") !== "") return;
  // 名字是玩家取的，不讓它變成連結、格式或點名
  const plain = function (text: string): string { return text.replace(/[\\*_~`|<>@#\[\]()]/g, ""); };
  const server = plain(cleanText(ctx.env["SERVER_NAME"], MAX_SERVER_NAME));
  const words = say(server ? `「${server}」` : "《奪運》", plain);
  if (words === "") return;
  nk.localcachePut("called:" + kind, "1", CALL_SECONDS);
  // 首頁有下載連結；尖括號讓 Discord 不展開預覽
  const home = "https://" + ctx.env["DOMAIN"];
  const page = !ctx.env["DOMAIN"] ? "" : room ? `\n下載遊戲與複製房號：<${home}/#${encodeURIComponent(room)}>` : `\n還沒有遊戲就先到 <${home}>`;
  try {
    const answer = nk.httpRequest(url, "post", { "Content-Type": "application/json" }, JSON.stringify({ content: words + page, allowed_mentions: { parse: [] } }), 3000);
    if (answer.code >= 300) logger.warn("Discord 通知沒有送出，回應 %d，檢查 DISCORD_WEBHOOK", answer.code);
  } catch (e) { logger.warn("Discord 通知沒有送出，連不上"); }
}

/** 換週時說上週奪運最多的前三名；沒有人奪運就不說。 */
function announceWeek(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, board: nkruntime.Leaderboard, reset: number): void {
  if (board.id !== "week_wins") return;
  callOut(ctx, logger, nk, "week", function (server, plain) {
    // 同分的名次相同，和遊戲裡的上週排名一樣：第三名同分的都列出來，最多十個
    // 上週被停用的人不點名
    const all = withoutBanned(nk, nk.leaderboardRecordsList("week_wins", [], 10, undefined, reset).records || []);
    tieRanks(all);
    const top = all.filter(function (r) { return r.rank <= 3; });
    const names = displayNames(nk, top.map(function (r) { return r.ownerId; }));
    if (top.length === 0) return "";
    return `上週在${server}奪運最多的是 ` + top.map(function (r) { return `${plain(names[r.ownerId] || DEFAULT_NAME)} ${r.score} 次`; }).join("、") + "。新的一週從零開始，換你來奪運";
  });
}

/** 好友房打完系列賽時說誰是總冠軍，同分的都算；不寫房號。 */
function announceSeries(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, series: Series): void {
  callOut(ctx, logger, nk, "series", function (server, plain) {
    const best = series.standings[0].score;
    const line = function (p: { name: string; score: number }): string { return `${plain(p.name)} ${p.score}`; };
    const top = series.standings.filter(function (p) { return p.score === best; }), rest = series.standings.filter(function (p) { return p.score !== best; });
    return `${top.map(function (p) { return plain(p.name); }).join("、")} 在${server}拿下 ${series.games} 局系列賽的總冠軍，累計 ${best} 氣運${rest.length > 0 ? `。其他人：${rest.map(line).join("、")}` : ""}`;
  });
}

function afterMatchmakerAdd(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, output: nkruntime.Envelope | null, input: nkruntime.Envelope): void {
  const me = ctx.userId;
  if (!me) return;
  callOut(ctx, logger, nk, "search", function (server, plain) {
    const name = plain(displayNames(nk, [me])[me] || DEFAULT_NAME);
    const others = countOnline(nk, [me], PRESENCE_SECONDS) - 1;
    return `${name} 正在${server}找對手${others > 0 ? `，另外還有 ${others} 人在線上` : "，快來一起打"}`;
  });
}

/** 房主開放路人加入、還在大廳等人的房間。沒開放的房號不會說出去。 */
function announceRoom(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, players: { id: string; room: string; waiting?: boolean; open?: boolean }[]): void {
  const host = players.filter(function (p) { return p.open === true && p.waiting === true && cleanRoom(p.room) !== ""; })[0];
  if (!host) return;
  const room = cleanRoom(host.room);
  callOut(ctx, logger, nk, "room", function (server, plain) {
    const name = plain(displayNames(nk, [host.id])[host.id] || DEFAULT_NAME);
    const domain = ctx.env["DOMAIN"] || "";
    // 和客戶端「複製邀請」的格式相同，見 client/Backend/RoomInvite.cs
    return `${name} 在${server}開了房，誰都可以加入。把 \`${domain ? `${room}@${domain}` : room}\` 貼到「線上配對」的房號欄就能進房`;
  }, room);
}

function keepOpenRooms(nk: nkruntime.Nakama, server: string, players: { id: string; room: string; waiting?: boolean; open?: boolean; ends?: number }[]): void {
  const rooms: { [room: string]: { id: string; players: number; waiting: boolean; ends: number } } = {};
  players.forEach(function (p) {
    const room = cleanRoom(p.room);
    if (p.open !== true || room === "") return;
    if (rooms[room]) rooms[room].players++;
    else rooms[room] = { id: p.id, players: 1, waiting: p.waiting === true, ends: p.ends || 0 };
  });
  const codes = Object.keys(rooms);
  if (codes.length === 0) { nk.localcacheDelete("open:" + server); return; }
  // 還在等人的排前面
  codes.sort(function (a, b) { return Number(rooms[b].waiting) - Number(rooms[a].waiting) || rooms[b].players - rooms[a].players; });
  // 清單只列前幾間，但多記一些：從清單按加入的那一刻，那間房可能剛被擠到後面，還是要讓人進得去
  const kept = codes.slice(0, OPEN_ROOMS * 4), names = displayNames(nk, kept.map(function (c) { return rooms[c].id; }));
  nk.localcachePut("open:" + server, JSON.stringify(kept.map(function (c) {
    return { server: server, room: c, name: names[rooms[c].id] || DEFAULT_NAME, players: rooms[c].players, waiting: rooms[c].waiting, ends: rooms[c].ends };
  })), PLAYING_SECONDS);
}

/** 這些伺服器上開放的房間，還在等人的在前面。 */
function openRooms(nk: nkruntime.Nakama, servers: GameServer[], most: number = OPEN_ROOMS): OpenRoom[] {
  const now = Math.floor(Date.now() / 1000);
  let all: any[] = [];
  servers.forEach(function (s) { all = all.concat(JSON.parse(nk.localcacheGet("open:" + s.id, "[]"))); });
  all.sort(function (a, b) { return Number(b.waiting) - Number(a.waiting) || b.players - a.players; });
  return all.slice(0, most).map(function (r) {
    return { server: r.server, room: r.room, name: r.name, players: r.players, waiting: r.waiting, left: Math.max(0, r.ends - now) };
  });
}

/** 湊到人之後，每人各拿到同一個房號與自己的票證。 */
function onMatched(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, matches: nkruntime.MatchmakerResult[]): void {
  const version = Number(String(matches[0].properties["version"]).substr(1));
  const server = emptiestServer(sameVersion(liveServers(nk), version));
  if (server === null) {
    logger.error("配對成功但沒有可用的遊戲伺服器");
    nk.notificationsSend(matches.map(function (m) { return { code: NOTIFY_NO_SERVER, subject: "no_server", content: { ok: false }, persistent: false, userId: m.presence.userId }; }));
    return;
  }
  const room = nk.uuidv4().substr(0, 6).toUpperCase();
  const names = displayNames(nk, matches.map(function (m) { return m.presence.userId; }));
  nk.notificationsSend(matches.map(function (m) {
    const id = m.presence.userId;
    setPlace(nk, id, "game");
    othersSearching(nk, id, version, false);
    return { code: NOTIFY_MATCHED, subject: "matched", content: handoff(ctx, nk, server, id, names[id] || DEFAULT_NAME, room, true) as any, persistent: false, userId: id };
  }));
  logger.info("配對成功：%d 人，房號 %s", matches.length, room);
}

function displayNames(nk: nkruntime.Nakama, ids: string[]): { [id: string]: string } {
  const names: { [id: string]: string } = {};
  if (ids.length > 0) nk.usersGetId(ids).forEach(function (u) { names[u.userId] = u.displayName || DEFAULT_NAME; });
  return names;
}

/** 不等配對直接進場：沒有房號進公開房，有房號就和朋友同房，空位由電腦補上；server 是從開放的房間清單選的；from 是要去哪位好友那裡，先看他的邀請，再看他現在的房間。 */
function rpcPlay(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  const name = displayNames(nk, [id])[id];
  // 帳號刪除後，別台電腦上還沒過期的登入仍會進到這裡
  if (name === undefined) throw fail(nkruntime.Codes.NOT_FOUND, "帳號不存在");
  const p = parse(payload), version = clientVersion(p.version), live = liveServers(nk);
  if (isOutdated(live, version)) throw fail(nkruntime.Codes.UNIMPLEMENTED, "遊戲版本和伺服器不同");
  const servers = sameVersion(live, version);
  let room = cleanRoom(p.room), server: GameServer | null = null;
  if (typeof p.from === "string") {
    const invite = readInvite(nk, id, p.from) || (hasFriend(nk, id, p.from, 0) ? openRoom(nk, p.from) : null);
    if (invite === null) throw fail(nkruntime.Codes.NOT_FOUND, "邀請已經過期，也不在還有空位的房間");
    nk.localcacheDelete(inviteKey(id, p.from));
    room = invite.room;
    server = servers.filter(function (s) { return s.id === invite.server; })[0] || null;
    // 換到別台的同名房間只會自己一個人等；那台已經重開過才照房號找
    if (onOther(live, servers, invite)) throw fail(nkruntime.Codes.UNIMPLEMENTED, "朋友的遊戲版本和你不同");
  }
  if (typeof p.server === "string") {
    // 只認清單上的，不能拿來指定任意一台
    const open = openRooms(nk, servers, Infinity).filter(function (r) { return r.server === p.server && r.room === room; })[0];
    server = open ? servers.filter(function (s) { return s.id === open.server; })[0] : null;
    if (server === null) throw fail(nkruntime.Codes.NOT_FOUND, "這間房已經滿了，或不再開放");
  }
  server = server || serverForRoom(nk, servers, room);
  if (server === null) throw fail(nkruntime.Codes.UNAVAILABLE, "目前沒有可用的遊戲伺服器");
  setPlace(nk, id, "game");
  return JSON.stringify(handoff(ctx, nk, server, id, name, room, false));
}

// ---- 好友 ----
// 名單存在 Nakama 內建的好友功能；在哪裡與邀請只有短時間有用，放程序共用的快取，重啟就清空。

function setPlace(nk: nkruntime.Nakama, id: string, place: "menu" | "game"): void {
  nk.localcachePut("place:" + id, place, place === "game" ? PLAYING_SECONDS : PRESENCE_SECONDS);
}

/**
 * 把這些人記成在線上，回傳現在總共幾人。整份名單放在同一個快取項目，兩個請求剛好同時寫入時會漏記，
 * 但每個人幾秒後就會再記一次；只用來顯示，不需要精確。
 */
function countOnline(nk: nkruntime.Nakama, ids: string[], seconds: number): number {
  const now = Date.now(), until: { [id: string]: number } = JSON.parse(nk.localcacheGet("online", "{}"));
  Object.keys(until).forEach(function (id) { if (until[id] <= now) delete until[id]; });
  ids.forEach(function (id) { until[id] = now + seconds * 1000; });
  if (ids.length > 0) nk.localcachePut("online", JSON.stringify(until), PLAYING_SECONDS);
  return Object.keys(until).length;
}

/** 同版本裡除了自己有幾人正在找對手。searching 是自己現在是不是在找。 */
function othersSearching(nk: nkruntime.Nakama, id: string, version: number, searching: boolean): number {
  const key = "searching:" + version, now = Date.now(), until: { [id: string]: number } = JSON.parse(nk.localcacheGet(key, "{}"));
  Object.keys(until).forEach(function (other) { if (until[other] <= now) delete until[other]; });
  const known = until[id] !== undefined;
  delete until[id];
  const others = Object.keys(until).length;
  if (searching) until[id] = now + PRESENCE_SECONDS * 1000;
  if (searching || known) nk.localcachePut(key, JSON.stringify(until), PRESENCE_SECONDS);
  return others;
}

function inviteKey(to: string, from: string): string { return "invite:" + to + ":" + from; }

function readInvite(nk: nkruntime.Nakama, to: string, from: string): Invite | null {
  const saved = nk.localcacheGet(inviteKey(to, from), "");
  return saved === "" ? null : JSON.parse(saved);
}

/** 這個人現在的房間，還有空位才有。 */
function openRoom(nk: nkruntime.Nakama, id: string): Invite | null {
  const saved = nk.localcacheGet("room:" + id, "");
  return saved === "" || nk.localcacheGet("place:" + id, "") !== "game" ? null : JSON.parse(saved);
}

function friendsOf(nk: nkruntime.Nakama, id: string): nkruntime.Friend[] {
  return nk.friendsList(id, 1000).friends || [];
}

/** 用不會看錯的字母與數字組成，最多 6 位一組地取亂數。 */
function randomCode(nk: nkruntime.Nakama, length: number): string {
  let code = "";
  while (code.length < length) {
    // UUID 前 12 個十六進位數全是亂數，後面才有固定的版本欄位
    const hex = nk.uuidv4().replace(/-/g, "");
    for (let i = 0; i < 12 && code.length < length; i += 2) code += CODE_LETTERS.charAt(parseInt(hex.substr(i, 2), 16) % CODE_LETTERS.length);
  }
  return code;
}

/** 第一次用到好友功能時才發代碼。 */
function friendCode(nk: nkruntime.Nakama, id: string): string {
  const old = nk.accountGetId(id).user.username;
  if (CODE.test(old)) return old;
  for (let attempt = 0; ; attempt++) {
    const code = randomCode(nk, 6);
    try {
      nk.accountUpdateId(id, code);
      return code;
    } catch (e) {
      // 剛好和別人重複，換一個再試
      if (attempt >= 4) throw e;
    }
  }
}

/** 記下現在還在線上，離線後好友看得到是多久以前。 */
function markSeen(nk: nkruntime.Nakama, id: string): void {
  if (nk.localcacheGet("seen:" + id, "") !== "") return;
  nk.localcachePut("seen:" + id, "1", SEEN_SECONDS);
  nk.storageWrite([{ collection: "seen", key: "last", userId: id, value: { time: Math.floor(Date.now() / 1000) }, permissionRead: 0, permissionWrite: 0 }]);
}

/** 這些人上次上線的時間，沒有紀錄的不在裡面。 */
function lastSeen(nk: nkruntime.Nakama, ids: string[]): { [id: string]: number } {
  const seen: { [id: string]: number } = {};
  if (ids.length > 0) nk.storageRead(ids.map(function (i) { return { collection: "seen", key: "last", userId: i }; })).forEach(function (o) { seen[o.userId] = o.value["time"]; });
  return seen;
}

/** 這些人約好幾點會來，沒約或已經過了的不在裡面。 */
function readPlans(nk: nkruntime.Nakama, ids: string[], now: number): { [id: string]: number } {
  const plans: { [id: string]: number } = {};
  nk.storageRead(ids.map(function (i) { return { collection: "player", key: "plan", userId: i }; })).forEach(function (o) { if (o.value["time"] > now - PLAN_LATE) plans[o.userId] = o.value["time"]; });
  return plans;
}

/** 告訴好友我幾點會來；time 是 Unix 秒，0 表示不約了。 */
function rpcPlan(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), time = parse(payload).time, now = Math.floor(Date.now() / 1000);
  limit(nk, "plan:" + id, 20, 60);
  // 玩家的時鐘可能慢一點，剛過的時間也收
  if (time !== 0 && !isInt(time, now - PLAN_LATE, now + PLAN_AHEAD)) throw fail(nkruntime.Codes.INVALID_ARGUMENT, "時間不對");
  nk.storageWrite([{ collection: "player", key: "plan", userId: id, value: { time: time }, permissionRead: 0, permissionWrite: 0 }]);
  // 約得很近的話他馬上就在線上了，不必特地說
  if (time <= now + PLAN_CALL) return "{}";
  const friends = friendsOf(nk, id).filter(function (f) { return (f.state || 0) === 0 && f.user; }).map(function (f) { return f.user!.userId; }), plans = readPlans(nk, friends, now);
  const same = friends.filter(function (f) { return plans[f] === time; }).length;
  // 約同一個時間的人另外算次數，不然剛有人約過的十分鐘內就不會說
  callOut(ctx, logger, nk, same > 0 ? "join" : "plan", function (server, plain) {
    // Discord 會換成每個人自己的時區，並顯示還有多久
    if (same > 0) return `${plain(displayNames(nk, [id])[id] || DEFAULT_NAME)} 也會在 <t:${time}:${time > now + 43200 ? "f" : "t"}>（<t:${time}:R>）來${server}，已經有 ${same + 1} 人，有空的一起來打`;
    return `${plain(displayNames(nk, [id])[id] || DEFAULT_NAME)} <t:${time}:${time > now + 43200 ? "f" : "t"}>（<t:${time}:R>）會來${server}，有空的一起來打`;
  });
  return "{}";
}

/** 稱號、單機紀錄這類只存在玩家裝置上的成績。每台裝置各存一份、只改自己的，換裝置時由客戶端合起來；玩家自己說了算，不進戰績與排行榜。 */
function rpcProgress(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), p = parse(payload), values = p.values;
  limit(nk, "progress:" + id, 10, 60);
  const bad = fail(nkruntime.Codes.INVALID_ARGUMENT, "成績格式不合");
  if (typeof p.device !== "string" || !UUID.test(p.device) || values === null || typeof values !== "object" || Array.isArray(values)) throw bad;
  const names = Object.keys(values);
  if (names.length > PROGRESS_VALUES || names.some(function (n) { return n.length > 60 || !isInt(values[n], 0, 1e9); })) throw bad;
  const others: { [device: string]: any } = {};
  const kept = (nk.storageList(id, "progress", 100).objects || []).filter(function (o) { return o.key !== p.device; });
  kept.forEach(function (o) { others[o.key] = o.value; });
  // 裝置太多時不再收新的，還是看得到別台的
  if (names.length > 0 && kept.length < PROGRESS_DEVICES) nk.storageWrite([{ collection: "progress", key: p.device, userId: id, value: values, permissionRead: 0, permissionWrite: 0 }]);
  return JSON.stringify({ others: others });
}

/** 存下這台裝置自己畫的場地，回傳別台裝置的，不重複。每台各存一份，所以在一台刪掉不會動到另一台。 */
function rpcArenas(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), p = parse(payload), codes = p.codes;
  limit(nk, "arenas:" + id, 10, 60);
  if (typeof p.device !== "string" || !UUID.test(p.device) || !Array.isArray(codes) || codes.length > ARENAS || codes.some(function (c: any) { return typeof c !== "string" || !ARENA_CODE.test(c); }))
    throw fail(nkruntime.Codes.INVALID_ARGUMENT, "場地格式不合");
  const all = nk.storageList(id, "arenas", 100).objects || [], others: string[] = [];
  const kept = all.filter(function (o) { return o.key !== p.device; });
  kept.forEach(function (o) { (o.value.codes as string[]).forEach(function (c) { if (others.indexOf(c) < 0 && codes.indexOf(c) < 0) others.push(c); }); });
  if (codes.length === 0) { if (kept.length < all.length) nk.storageDelete([{ collection: "arenas", key: p.device, userId: id }]); }
  else if (kept.length < PROGRESS_DEVICES) nk.storageWrite([{ collection: "arenas", key: p.device, userId: id, value: { codes: codes }, permissionRead: 0, permissionWrite: 0 }]);
  return JSON.stringify({ others: others });
}

interface Solo { trail: number; titles: number; feats: number }

/** 單機的成績只給好友看：由玩家自己的電腦送來，無法查證，所以不進公開的排行榜與戰績。格式不對就當作沒送。 */
function keepSolo(nk: nkruntime.Nakama, id: string, solo: any): void {
  if (!solo || !isInt(solo.trail, 0, 1000) || !isInt(solo.titles, 0, 1000) || !isInt(solo.feats, 0, 1000)) return;
  const value: Solo = { trail: solo.trail, titles: solo.titles, feats: solo.feats }, text = JSON.stringify(value);
  // 每次回到主選單都會送，沒有變就不必寫
  if (nk.localcacheGet("solo:" + id, "") === text) return;
  nk.storageWrite([{ collection: "player", key: "solo", userId: id, permissionRead: 0, permissionWrite: 0, value: value }]);
  nk.localcachePut("solo:" + id, text, 3600);
}

/** 名單與我的代碼。客戶端定時呼叫，所以也順便表示我正在選單；已經在房裡的人會帶 inRoom。 */
function rpcFriends(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  const code = friendCode(nk, id);
  const p = parse(payload), live = liveServers(nk), servers = sameVersion(live, clientVersion(p.version)), busy = busiestServer(servers);
  setPlace(nk, id, p.inRoom === true ? "game" : "menu");
  keepSolo(nk, id, p.solo);
  const states: { [state: number]: string } = { 0: "friend", 1: "asked", 2: "asking" };
  const rows: FriendRow[] = [], now = Math.floor(Date.now() / 1000);
  friendsOf(nk, id).forEach(function (f) {
    const state = states[f.state || 0], user = f.user;
    if (!state || !user) return;
    const mutual = state === "friend", invite = mutual ? readInvite(nk, id, user.userId) : null, found = mutual ? openRoom(nk, user.userId) : null, at = found && !onOther(live, servers, found) ? found : null, mine = mutual ? readInvite(nk, user.userId, id) : null;
    rows.push({
      id: user.userId, name: user.displayName || DEFAULT_NAME, state: state,
      place: mutual ? nk.localcacheGet("place:" + user.userId, "offline") : "",
      room: invite ? invite.room : "",
      open: at !== null, waiting: at !== null && at.waiting === true, seen: 0,
      reply: mine === null ? "" : mine.skipped ? "skipped" : "waiting",
      left: mutual ? Math.max(0, Number(nk.localcacheGet("ends:" + user.userId, "0")) - now) : 0, plan: 0,
    });
  });
  markSeen(nk, id);
  const seen = lastSeen(nk, rows.filter(function (r) { return r.place === "offline"; }).map(function (r) { return r.id; }));
  const plans = readPlans(nk, rows.filter(function (r) { return r.state === "friend"; }).map(function (r) { return r.id; }).concat(id), now);
  rows.forEach(function (r) { r.seen = seen[r.id] || 0; r.plan = plans[r.id] || 0; });
  return JSON.stringify({ code: code, friends: rows, plan: plans[id] || 0, online: countOnline(nk, [id], PRESENCE_SECONDS), playing: busy ? busy.open : 0,
    rooms: live.length === 0 ? "none" : servers.length > 0 && !servers.some(hasRoom) ? "full" : "",
    searching: othersSearching(nk, id, clientVersion(p.version), p.searching === true), open: openRooms(nk, servers) });
}

/** 最近幾場同場的真人，新的在前，不含自己與已經刪除的帳號。指定 only 就只看那一場。 */
function recentPlayers(nk: nkruntime.Nakama, id: string, only?: string): { id: string; name: string }[] {
  const order = readPlayers(nk, [id])[id].history.slice(0, RECENT_MATCHES).map(function (h) { return h.matchId; }).filter(function (m) { return !only || m === only; });
  if (order.length === 0) return [];
  const matches: { [matchId: string]: ReportedPlayer[] } = {};
  nk.storageRead(order.map(function (m) { return { collection: "matches", key: m, userId: SYSTEM_USER }; })).forEach(function (o) { matches[o.key] = o.value["players"]; });
  const ids: string[] = [];
  order.forEach(function (m) {
    (matches[m] || []).forEach(function (p) { if (p.userId !== null && p.userId !== id && ids.indexOf(p.userId) < 0) ids.push(p.userId); });
  });
  const names = displayNames(nk, ids);
  return ids.filter(function (i) { return names[i] !== undefined; }).map(function (i) { return { id: i, name: names[i] }; });
}

function rpcRecentPlayers(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  return JSON.stringify({ players: recentPlayers(nk, requireUser(ctx), parse(payload).matchId) });
}

/** 兩個人都自己打完，沒有中途離開或掛機。 */
/** 我（m）自己打完、沒有掛機。 */
const PLAYED_ALONE = `NOT coalesce((m->>'left')::boolean, false) AND NOT coalesce((m->>'idle')::boolean, false)`;

const PLAYED = `NOT coalesce((m->>'left')::boolean, false) AND NOT coalesce((f->>'left')::boolean, false)
       AND NOT coalesce((m->>'idle')::boolean, false) AND NOT coalesce((f->>'idle')::boolean, false)`;

/** 我（m）和名單上的人（f）同場的對局。只算列入戰績、雙方都打完且未掛機的。 */
const TOGETHER = `FROM storage s, jsonb_array_elements(s.value->'players') m, jsonb_array_elements(s.value->'players') f
     WHERE s.collection = 'matches' AND s.value @> jsonb_build_object('ranked', true, 'players', jsonb_build_array(jsonb_build_object('userId', $1::text)))
       AND m->>'userId' = $1 AND f->>'userId' IN (SELECT jsonb_array_elements_text($2::jsonb))
       AND ${PLAYED}`;

/** 和每位好友同場的場數、我名次在前的場數，與連同不列入戰績的一共打過幾局。 */
function rpcFriendRecords(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  // 要掃過所有對局，只在打開好友頁時讀一次
  limit(nk, "records:" + id, 20, 60);
  const ids = friendsOf(nk, id).filter(function (f) { return (f.state || 0) === 0 && f.user; }).map(function (f) { return f.user!.userId; });
  if (ids.length === 0) return JSON.stringify({ records: [] });
  const rows = nk.sqlQuery(
    `SELECT f->>'userId' AS id, count(*) AS played, count(*) FILTER (WHERE (s.value->>'ranked')::boolean) AS matches,
       count(*) FILTER (WHERE (s.value->>'ranked')::boolean AND (m->>'rank')::int < (f->>'rank')::int) AS ahead
     FROM storage s, jsonb_array_elements(s.value->'players') m, jsonb_array_elements(s.value->'players') f
     WHERE s.collection = 'matches' AND s.value @> jsonb_build_object('players', jsonb_build_array(jsonb_build_object('userId', $1::text)))
       AND m->>'userId' = $1 AND f->>'userId' IN (SELECT jsonb_array_elements_text($2::jsonb)) AND ${PLAYED} GROUP BY 1`, [id, JSON.stringify(ids)]);
  return JSON.stringify({ records: rows.map(function (r) { return { id: r.id, matches: Number(r.matches), ahead: Number(r.ahead), played: Number(r.played) }; }) });
}

interface Daily { day: string; best: { [key: string]: number } }

/**
 * 今日場地的成績，只和好友比。單機的結果由玩家自己的電腦送來，無法查證，所以不進公開的排行榜與戰績。
 * key 由遊戲決定，含場地、時間與電腦強弱；設定不同或版本不同排出別張場地時不會混在一起。每人只留最近一天。
 */
function rpcDaily(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  limit(nk, "daily:" + id, 60, 60);
  const p = parse(payload), day = p.day, key = p.key, luck = p.luck;
  if (typeof day !== "string" || !/^\d{8}$/.test(day) || typeof key !== "string" || !/^\w{1,40}$/.test(key)) throw fail(nkruntime.Codes.INVALID_ARGUMENT, "日期或場地格式不對");
  if (typeof luck !== "number" || Math.floor(luck) !== luck || luck < 0 || luck > DAILY_MAX) throw fail(nkruntime.Codes.INVALID_ARGUMENT, "氣運不合理");
  // 玩家的時區可能比這裡早或晚一天，差更多就是時鐘不對
  const time = Date.UTC(Number(day.slice(0, 4)), Number(day.slice(4, 6)) - 1, Number(day.slice(6)));
  if (Math.abs(time + 43200000 - Date.now()) > 36 * 3600000) throw fail(nkruntime.Codes.INVALID_ARGUMENT, "日期不對");

  const ids = friendsOf(nk, id).filter(function (f) { return (f.state || 0) === 0 && f.user; }).map(function (f) { return f.user!.userId; }).concat(id);
  const best: { [id: string]: number } = {};
  let mine: Daily = { day: day, best: {} };
  nk.storageRead(ids.map(function (i) { return { collection: "player", key: "daily", userId: i }; })).forEach(function (o) {
    const saved = o.value as Daily;
    if (saved.day !== day) return;
    if (o.userId === id) mine = saved;
    if (saved.best[key] > 0) best[o.userId] = saved.best[key];
  });
  if (luck > (best[id] || 0) && (mine.best[key] !== undefined || Object.keys(mine.best).length < DAILY_KEYS)) {
    mine.best[key] = best[id] = luck;
    nk.storageWrite([{ collection: "player", key: "daily", userId: id, permissionRead: 0, permissionWrite: 0, value: mine }]);
  }
  const names = displayNames(nk, Object.keys(best));
  return JSON.stringify({
    scores: Object.keys(best).map(function (i) { return { name: names[i] || DEFAULT_NAME, luck: best[i], me: i === id }; })
      .sort(function (a, b) { return b.luck - a.luck || Number(b.me) - Number(a.me); }),
  });
}

/** 用代碼送出好友邀請，或用編號加最近同場過的人；對方已經邀過我就直接成為好友。 */
function rpcFriendAdd(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  limit(nk, "friend:" + id, 20, 60);
  const p = parse(payload), raw = p.code;
  const code = typeof raw === "string" ? raw.trim().toUpperCase() : "";
  let target: nkruntime.User | undefined;
  if (CODE.test(code)) target = nk.usersGetUsername([code])[0];
  // 只有編號不算數，要真的同場過
  else if (recentPlayers(nk, id).some(function (r) { return r.id === p.id; })) target = nk.usersGetId([p.id])[0];
  if (!target) throw fail(nkruntime.Codes.NOT_FOUND, "沒有這個好友代碼，最近也沒有同場過");
  if (target.userId === id) throw fail(nkruntime.Codes.INVALID_ARGUMENT, "不能加自己");
  const mine = friendsOf(nk, id);
  if (!mine.some(function (f) { return f.user !== undefined && f.user.userId === target.userId; }) &&
      (mine.length >= MAX_FRIENDS || friendsOf(nk, target.userId).length >= MAX_FRIENDS))
    throw fail(nkruntime.Codes.FAILED_PRECONDITION, "好友已滿");
  if (refusals(nk, target.userId)[id] !== undefined) throw fail(nkruntime.Codes.PERMISSION_DENIED, "對方最近拒絕過，過幾天再試");
  // 自己主動加對方，就不再擋他
  setRefused(nk, id, target.userId, false);
  nk.friendsAdd(id, friendCode(nk, id), [target.userId], [], {});
  // 1.0.9 以前的遊戲只認得字串，不能放別的型別
  return JSON.stringify({ name: target.displayName || DEFAULT_NAME, state: hasFriend(nk, id, target.userId, 0) ? "friend" : "asked" });
}

function friendId(payload: string): string {
  const target = parse(payload).id;
  if (typeof target !== "string" || !UUID.test(target)) throw fail(nkruntime.Codes.INVALID_ARGUMENT, "編號格式不合");
  return target;
}

function hasFriend(nk: nkruntime.Nakama, id: string, target: string, state: number): boolean {
  return friendsOf(nk, id).some(function (f) { return f.user !== undefined && f.user.userId === target && (f.state || 0) === state; });
}

/** 答應對方送來的邀請。 */
function rpcFriendAccept(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), target = friendId(payload);
  if (!hasFriend(nk, id, target, 2)) throw fail(nkruntime.Codes.NOT_FOUND, "沒有這個邀請");
  nk.friendsAdd(id, friendCode(nk, id), [target], [], {});
  return "{}";
}

/** 移除好友、收回或拒絕邀請，兩邊的名單都會消失。 */
/** 我拒絕過、還在期限內的人，值是拒絕的時間。 */
function refusals(nk: nkruntime.Nakama, id: string): { [id: string]: number } {
  const found = nk.storageRead([{ collection: "player", key: "refused", userId: id }])[0];
  const all: { [id: string]: number } = found ? found.value : {}, since = Math.floor(Date.now() / 1000) - REFUSED_SECONDS;
  Object.keys(all).forEach(function (who) { if (all[who] < since) delete all[who]; });
  return all;
}

function setRefused(nk: nkruntime.Nakama, id: string, target: string, refused: boolean): void {
  const all = refusals(nk, id);
  if (!refused && all[target] === undefined) return;
  if (refused) all[target] = Math.floor(Date.now() / 1000); else delete all[target];
  nk.storageWrite([{ collection: "player", key: "refused", userId: id, permissionRead: 0, permissionWrite: 0, value: all }]);
}

function rpcFriendRemove(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), target = friendId(payload);
  if (hasFriend(nk, id, target, 2)) setRefused(nk, id, target, true);
  nk.friendsDelete(id, friendCode(nk, id), [target], []);
  nk.localcacheDelete(inviteKey(id, target));
  nk.localcacheDelete(inviteKey(target, id));
  return "{}";
}

/** 請好友到某個房號；對方下次讀名單時看到。已經在房裡的人會附上伺服器位址。 */
function rpcFriendInvite(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), target = friendId(payload), room = cleanRoom(parse(payload).room);
  if (room === "") throw fail(nkruntime.Codes.INVALID_ARGUMENT, "需要房號");
  if (!hasFriend(nk, id, target, 0)) throw fail(nkruntime.Codes.PERMISSION_DENIED, "只能邀請好友");
  // 只認得登記過的伺服器，不能把好友帶去別的地方
  const p = parse(payload), here = liveServers(nk).filter(function (s) { return s.host === p.host && s.port === p.port; })[0];
  if (p.host && !here) throw fail(nkruntime.Codes.UNAVAILABLE, "找不到這台遊戲伺服器");
  const last = readInvite(nk, target, id);
  if (last !== null && last.skipped && last.room === room) throw fail(nkruntime.Codes.ABORTED, "對方這次不來，晚點再邀請");
  const invite: Invite = { room: room, server: here ? here.id : "" };
  nk.localcachePut(inviteKey(target, id), JSON.stringify(invite), INVITE_SECONDS);
  return "{}";
}

/** 略過好友的邀請。邀請留著，三分鐘內改變主意還是能從「好友」頁加入。 */
function rpcFriendSkip(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), from = friendId(payload), invite = readInvite(nk, id, from);
  if (invite === null || invite.skipped) return "{}";
  invite.skipped = true;
  nk.localcachePut(inviteKey(id, from), JSON.stringify(invite), INVITE_SECONDS);
  return "{}";
}

// ---- 玩家資料 ----

/** 讀回來的鍵沒有固定順序，照職業編號排。 */
function jobList(s: Stats): { profession: number; matches: number; wins: number }[] {
  return Object.keys(s.jobs || {}).sort().map(function (k) { const j = s.jobs![k]; return { profession: Number(k), matches: j.matches, wins: j.wins }; });
}

/** 打最多場的職業，一樣多時取編號小的；分職業統計之前的舊戰績沒有，是 null。 */
function favorite(s: Stats): number | null {
  return jobList(s).reduce(function (best: { profession: number; matches: number } | null, j) { return best === null || j.matches > best.matches || j.matches === best.matches && j.profession < best.profession ? j : best; }, null)?.profession ?? null;
}

/** 自己更早的對局，新的在前，每次一頁；`profile` 只帶最近的 20 場。 */
function rpcHistory(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), skip = parse(payload).skip;
  if (!isInt(skip, 0, 1e6)) throw fail(nkruntime.Codes.INVALID_ARGUMENT, "頁數不對");
  // 要掃過所有對局
  limit(nk, "history:" + id, 60, 60);
  const rows = nk.sqlQuery(
    `SELECT s.key AS id, (s.value->>'time')::bigint AS time, (s.value->>'map')::int AS map, (m->>'rank')::int AS rank, jsonb_array_length(s.value->'players') AS players,
       (m->>'luck')::int AS luck, (m->>'profession')::int AS profession, (s.value->>'ranked')::boolean AS ranked,
       coalesce((m->>'team')::int, 0) AS team, (s.value->>'side')::int AS side,
       coalesce((m->>'left')::boolean, false) OR coalesce((m->>'idle')::boolean, false) AS carried
     FROM storage s, jsonb_array_elements(s.value->'players') m
     WHERE s.collection = 'matches' AND s.value @> jsonb_build_object('players', jsonb_build_array(jsonb_build_object('userId', $1::text))) AND m->>'userId' = $1
     ORDER BY 2 DESC, 1 LIMIT ${HISTORY_PAGE + 1} OFFSET $2`, [id, skip]);
  const matches: HistoryEntry[] = rows.slice(0, HISTORY_PAGE).map(function (r) {
    const entry: HistoryEntry = { matchId: r.id, time: Number(r.time), map: Number(r.map), rank: Number(r.rank), players: Number(r.players), luck: Number(r.luck), profession: Number(r.profession), ranked: r.ranked === true };
    if (r.carried === true) entry.carried = true;
    // 舊的對局沒有存哪一隊贏
    return Number(r.team) > 0 && r.side !== null ? withSide(entry, Number(r.team), Number(r.side)) : entry;
  });
  return JSON.stringify({ matches: matches, more: rows.length > HISTORY_PAGE });
}

/** 自己在各張場地的場數、奪運次數與勝過的對手人數，只算列入戰績的。沒有另外累計，從保留的對局算，以前打的也算得到。 */
function rpcMapStats(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  // 要掃過所有對局
  limit(nk, "maps:" + id, 20, 60);
  const rows = nk.sqlQuery(
    // 中途離開或掛機時是電腦代打，贏過誰都不算他的
    `SELECT (s.value->>'map')::int AS map, count(*) AS matches,
       count(*) FILTER (WHERE (m->>'rank')::int = 1 AND ${PLAYED_ALONE}) AS wins,
       coalesce(sum(b.beaten) FILTER (WHERE ${PLAYED_ALONE}), 0) AS beaten,
       coalesce(sum(jsonb_array_length(s.value->'players') - 1) FILTER (WHERE ${PLAYED_ALONE}), 0) AS rivals
     FROM storage s, jsonb_array_elements(s.value->'players') m,
       -- 並列時名次相同（1、1、3），不能拿人數減名次；數名次比我後面的人
       LATERAL (SELECT count(*) AS beaten FROM jsonb_array_elements(s.value->'players') o WHERE (o->>'rank')::int > (m->>'rank')::int) b
     WHERE s.collection = 'matches' AND s.value @> jsonb_build_object('ranked', true, 'players', jsonb_build_array(jsonb_build_object('userId', $1::text)))
       AND m->>'userId' = $1 GROUP BY 1`, [id]);
  return JSON.stringify({ maps: rows.map(function (r) { return { map: Number(r.map), matches: Number(r.matches), wins: Number(r.wins), beaten: Number(r.beaten), rivals: Number(r.rivals) }; }) });
}

/** 好友的戰績，與最近幾次和我同場的名次，新的在前。只給互為好友的人看。 */
function rpcFriendProfile(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), target = friendId(payload);
  if (!hasFriend(nk, id, target, 0)) throw fail(nkruntime.Codes.PERMISSION_DENIED, "只能看好友的戰績");
  const s = readPlayers(nk, [target])[target].stats;
  const solo = nk.storageRead([{ collection: "player", key: "solo", userId: target }])[0];
  const base = { stats: { matches: s.matches, wins: s.wins, bestLuck: s.bestLuck }, jobs: jobList(s), solo: solo ? solo.value : null };
  // 同場紀錄要掃過所有對局，翻太快就先不給；戰績本身很便宜，照樣看得到
  if (over(nk, "versus:" + id, 30, 60)) return JSON.stringify(base);
  const recent = nk.sqlQuery(
    `SELECT s.key AS id, (s.value->>'time')::bigint AS time, (s.value->>'map')::int AS map, jsonb_array_length(s.value->'players') AS players, (m->>'rank')::int AS mine, (f->>'rank')::int AS his
     ${TOGETHER} ORDER BY 2 DESC, 1 LIMIT ${VERSUS_KEEP}`, [id, JSON.stringify([target])]);
  // 朋友之間常玩分隊與特別玩法，不列入戰績的也算；1.0.13 以前的對局沒有記隊伍，不會算成同隊
  const all = nk.sqlQuery(
    `SELECT count(*) AS matches, count(*) FILTER (WHERE (m->>'team')::int > 0 AND m->>'team' = f->>'team') AS allied,
       count(*) FILTER (WHERE (m->>'team')::int > 0 AND m->>'team' = f->>'team' AND s.value->>'side' = m->>'team') AS won
     FROM storage s, jsonb_array_elements(s.value->'players') m, jsonb_array_elements(s.value->'players') f
     WHERE s.collection = 'matches' AND s.value @> jsonb_build_object('players', jsonb_build_array(jsonb_build_object('userId', $1::text)))
       AND m->>'userId' = $1 AND f->>'userId' = $2 AND ${PLAYED}`, [id, target])[0];
  return JSON.stringify({ stats: base.stats, jobs: base.jobs, solo: base.solo,
    together: { matches: Number(all.matches), allied: Number(all.allied), won: Number(all.won) },
    recent: recent.map(function (r) { return { matchId: r.id, time: Number(r.time), map: Number(r.map), players: Number(r.players), mine: Number(r.mine), his: Number(r.his) }; }) });
}

function rpcProfile(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  const account = nk.accountGetId(id);
  const saved = readPlayers(nk, [id])[id], s = saved.stats, live = liveServers(nk);
  return JSON.stringify({ name: account.user.displayName || "", email: account.email || "", devices: (account.devices || []).length, stats: { matches: s.matches, wins: s.wins, bestLuck: s.bestLuck }, history: saved.history,
    jobs: jobList(s),
    // 只讀不記：玩家可能在別台，只是來看這台有沒有人
    others: Math.max(0, countOnline(nk, [], 0) - (nk.localcacheGet("place:" + id, "") !== "" ? 1 : 0)),
    outdated: isOutdated(live, clientVersion(parse(payload).version)),
    // 版本不合時玩家才知道是自己舊還是伺服器舊
    serverVersion: live.reduce(function (most, s) { return Math.max(most, s.version); }, 0),
    server: { name: cleanText(ctx.env["SERVER_NAME"], MAX_SERVER_NAME), notice: cleanText(ctx.env["SERVER_NOTICE"], MAX_NOTICE),
      // 用內建的 HTTPS 架設時，網域的首頁有下載連結
      page: !!ctx.env["DOMAIN"],
      // 約時間之前要讓玩家知道，看得到的不只是好友
      discord: !!ctx.env["DISCORD_WEBHOOK"] } });
}

/** 自己打過的某一場，所有人的結果。只看得到最近對局裡有的，也不給別人的編號。 */
function rpcMatchDetail(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), matchId = parse(payload).matchId;
  const found = typeof matchId === "string" && UUID.test(matchId) ? nk.storageRead([{ collection: "matches", key: matchId, userId: SYSTEM_USER }])[0] : undefined;
  // 自己沒打的和不存在的一樣，不透露有這一場
  if (!found || !(found.value["players"] as ReportedPlayer[]).some(function (p) { return p.userId === id; })) throw fail(nkruntime.Codes.NOT_FOUND, "沒有這場對局");
  const players = (found.value["players"] as ReportedPlayer[]).map(function (p) {
    // 刪除帳號時編號與名字會一起抹掉；電腦沒有編號但有名字
    return { name: p.name, profession: p.profession, luck: p.luck, rank: p.rank, hits: p.hits, taken: p.taken, bot: p.userId === null && p.name !== "" && !p.with, mate: !!p.with, left: p.left, idle: p.idle === true, me: p.userId === id, team: p.team || 0 };
  });
  // 1.0.13 以前的對局沒有記原因與隊伍
  return JSON.stringify({ players: players.sort(function (a, b) { return a.rank - b.rank; }), why: found.value["why"] || [] });
}

function rpcRename(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  const name = cleanName(parse(payload).name);
  nk.accountUpdateId(id, null, name);
  return JSON.stringify({ name: name });
}

/** 已登入的裝置可以直接換密碼，忘記舊密碼時也能用。 */
function rpcChangePassword(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  const password = parse(payload).password;
  if (typeof password !== "string" || password.length < 8 || password.length > 64) throw fail(nkruntime.Codes.INVALID_ARGUMENT, "密碼要 8 到 64 個字");
  const account = nk.accountGetId(id);
  if (!account.email) throw fail(nkruntime.Codes.FAILED_PRECONDITION, "還沒有綁定信箱");
  // 先解除再綁定。中途失敗時裝置登入仍在，重新綁定即可
  nk.unlinkEmail(id, account.email);
  nk.linkEmail(id, account.email, password);
  return "{}";
}

/** 給自己的另一台裝置用的登入代碼，只能用一次。再要一組時舊的就失效。 */
function rpcDeviceCode(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  limit(nk, "device_code:" + id, 10, 60);
  const old = nk.localcacheGet("login_code:" + id, "");
  if (old !== "") nk.localcacheDelete("login:" + old);
  const code = randomCode(nk, LOGIN_CODE_LENGTH);
  nk.localcachePut("login:" + code, id, LOGIN_CODE_SECONDS);
  nk.localcachePut("login_code:" + id, code, LOGIN_CODE_SECONDS);
  return JSON.stringify({ code: code });
}

/** 用另一台裝置上的代碼，把這個裝置編號綁到那個帳號。代碼等同密碼，所以限制猜的次數；原本的帳號不動。 */
function rpcDeviceLogin(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), p = parse(payload);
  limit(nk, "device_login:" + id, 10, 600);
  limit(nk, "device_login:" + ctx.clientIp, 60, 600);
  const code = typeof p.code === "string" ? p.code.toUpperCase().replace(/[^0-9A-Z]/g, "") : "";
  if (typeof p.device !== "string" || !UUID.test(p.device)) throw fail(nkruntime.Codes.INVALID_ARGUMENT, "編號格式不合");
  const owner = code.length === LOGIN_CODE_LENGTH ? nk.localcacheGet("login:" + code, "") : "";
  if (owner === "" || owner === id) throw fail(nkruntime.Codes.NOT_FOUND, "代碼不對，或已經過期");
  nk.localcacheDelete("login:" + code);
  nk.linkDevice(owner, p.device);
  return "{}";
}

/** 只留下 device 這一台，其他裝置都登出：解除綁定，讓已經發出的登入憑證失效，還沒用掉的登入代碼也作廢。這一台會自動重新登入。 */
function rpcDeviceLogout(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx), keep = parse(payload).device;
  const devices = (nk.accountGetId(id).devices || []).map(function (d) { return d.id; });
  if (typeof keep !== "string" || !UUID.test(keep)) throw fail(nkruntime.Codes.INVALID_ARGUMENT, "編號格式不合");
  // 留下的那台要真的綁在這個帳號上，否則會把自己也登出；另一台剛好也按了、先把這台登出時也是這樣
  if (devices.indexOf(keep) < 0) throw fail(nkruntime.Codes.FAILED_PRECONDITION, "這台裝置已經不在這個帳號上");
  const code = nk.localcacheGet("login_code:" + id, "");
  if (code !== "") nk.localcacheDelete("login:" + code);
  // 一台解除失敗也要把其他台解完，而且一定要讓已經發出的憑證失效
  let failed = 0;
  devices.forEach(function (d) {
    if (d === keep) return;
    try { nk.unlinkDevice(id, d); } catch (e) { failed++; logger.warn("登出其他裝置時有一台解除不了：%s", String(e)); }
  });
  nk.sessionLogout(id);
  if (failed > 0) throw fail(nkruntime.Codes.INTERNAL, "有裝置沒有登出，請再按一次");
  return "{}";
}

/**
 * 刪除帳號。登入方式、戰績、歷史與排行榜紀錄由 Nakama 一起刪；
 * 對局紀錄別人也有份所以留著，只抹掉這個人的編號與名字；同一台電腦的 2P 用他的名字加編號，一起抹掉。
 */
function rpcDeleteAccount(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  // 先抹紀錄再刪帳號：中途失敗時帳號還在，玩家可以再刪一次
  nk.sqlExec(
    `UPDATE storage SET value = jsonb_set(value, '{players}', (
       SELECT jsonb_agg(CASE WHEN p->>'userId' = $1 THEN p || '{"userId": null, "name": ""}' WHEN p->>'with' = $1 THEN (p - 'with') || '{"name": ""}' ELSE p END ORDER BY n)
       FROM jsonb_array_elements(value->'players') WITH ORDINALITY AS t(p, n)))
     WHERE collection = 'matches' AND value @> jsonb_build_object('players', jsonb_build_array(jsonb_build_object('userId', $1::text)))`, [id]);
  nk.accountDeleteId(id, false);
  logger.info("玩家刪除了帳號");
  return "{}";
}

interface Saved { stats: Stats; history: HistoryEntry[]; statsVersion: string; historyVersion: string }

/** 沒有資料的人回傳空戰績；版本 "*" 表示只在不存在時寫入。 */
function readPlayers(nk: nkruntime.Nakama, ids: string[]): { [id: string]: Saved } {
  const result: { [id: string]: Saved } = {};
  const keys: nkruntime.StorageReadRequest[] = [];
  ids.forEach(function (id) {
    result[id] = { stats: { matches: 0, wins: 0, bestLuck: 0 }, history: [], statsVersion: "*", historyVersion: "*" };
    keys.push({ collection: "player", key: "stats", userId: id }, { collection: "player", key: "history", userId: id });
  });
  if (keys.length === 0) return result;
  nk.storageRead(keys).forEach(function (o) {
    const saved = result[o.userId];
    if (o.key === "stats") { saved.stats = o.value as Stats; saved.statsVersion = o.version; }
    else { saved.history = o.value["matches"]; saved.historyVersion = o.version; }
  });
  return result;
}

// ---- 排行榜 ----

/** 同分同名次；Nakama 自己的名次在同分時依先後分高下。 */
function tieRanks(records: nkruntime.LeaderboardRecord[]): void {
  records.forEach(function (r, i) { r.rank = i > 0 && Number(records[i - 1].score) === Number(r.score) ? records[i - 1].rank : i + 1; });
}

function rpcLeaderboard(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  const id = requireUser(ctx);
  const p = parse(payload), board = p.board;
  if (board !== "week_wins" && board !== "wins" && board !== "best_luck") throw fail(nkruntime.Codes.INVALID_ARGUMENT, "沒有這個排行榜");
  let records: nkruntime.LeaderboardRecord[], own: nkruntime.LeaderboardRecord[], ids: string[] | null = null;
  if (p.friends === true) {
    // 只和好友比
    ids = friendsOf(nk, id).filter(function (f) { return !f.state && f.user !== undefined; }).map(function (f) { return f.user!.userId; }).concat(id);
    records = (nk.leaderboardRecordsList(board, ids, 1).ownerRecords || []).sort(function (a, b) { return Number(b.score) - Number(a.score); });
    tieRanks(records);
    own = records.filter(function (r) { return r.ownerId === id; });
    records = records.slice(0, BOARD_SIZE);
  } else {
    const list = nk.leaderboardRecordsList(board, [id], BOARD_SIZE);
    records = list.records || [];
    own = list.ownerRecords || [];
    tieRanks(records);
    // 自己在榜外但和榜上的人同分時，也是同一個名次
    own.forEach(function (o) { records.forEach(function (r) { if (Number(r.score) === Number(o.score)) o.rank = r.rank; }); });
    // 同分的人都在榜外時，看自己前後的人：同分裡排最前面的那個名次就是大家的
    own.forEach(function (o) {
      if (Number(o.rank) <= BOARD_SIZE || records.some(function (r) { return Number(r.score) === Number(o.score); })) return;
      const around = nk.leaderboardRecordsHaystack(board, id, 50, "", 0).records || [];
      around.forEach(function (r) { if (Number(r.score) === Number(o.score) && Number(r.rank) < Number(o.rank)) o.rank = r.rank; });
    });
  }
  const owners = records.concat(own).map(function (r) { return r.ownerId; }), names = displayNames(nk, owners), saved = readPlayers(nk, owners);
  const row = function (r: nkruntime.LeaderboardRecord) {
    return { rank: Number(r.rank), name: names[r.ownerId] || DEFAULT_NAME, score: Number(r.score), me: r.ownerId === id, profession: favorite(saved[r.ownerId].stats) };
  };
  return JSON.stringify({ records: records.map(row), own: own.length > 0 ? row(own[0]) : null, last: board === "week_wins" ? lastWeek(nk, id, ids) : null });
}

/** 用已存的戰績寫排行榜，停用的帳號不上榜。 */
function rankFromStats(nk: nkruntime.Nakama, ids: string[]): void {
  const saved = readPlayers(nk, ids), week = weekOf(Math.floor(Date.now() / 1000));
  nk.accountsGetId(ids).forEach(function (a) {
    if (a.disableTime > 0) return;
    const id = a.user.userId, name = a.user.displayName, s = saved[id].stats;
    if (s.wins > 0) nk.leaderboardRecordWrite("wins", id, name, s.wins);
    // 換週後才重送的舊結果，不能算進新的一週
    if (s.week === week && s.weekWins) nk.leaderboardRecordWrite("week_wins", id, name, s.weekWins);
    if (s.bestLuck > 0) nk.leaderboardRecordWrite("best_luck", id, name, s.bestLuck);
  });
}

// ---- 對局結果 ----

/** 上週奪運最多的人，同分的都算，另附自己的名次；ids 不是空的就只看這些人。上週沒有人奪運時是 null。 */
function lastWeek(nk: nkruntime.Nakama, id: string, ids: string[] | null): { names: string[]; score: number; own: { rank: number; score: number } | null } | null {
  // 上週的紀錄以本週開始的時刻為到期時間，換週後仍然留著
  const ended = WEEK_ORIGIN + weekOf(Math.floor(Date.now() / 1000)) * 7 * 86400;
  const list = nk.leaderboardRecordsList("week_wins", ids || [id], ids ? 1 : BOARD_SIZE, undefined, ended);
  const records = withoutBanned(nk, (ids ? list.ownerRecords : list.records) || []).sort(function (a, b) { return Number(b.score) - Number(a.score); });
  if (records.length === 0 || Number(records[0].score) === 0) return null;
  tieRanks(records);
  const score = Number(records[0].score);
  const top = records.filter(function (r) { return r.ownerId === id; })[0];
  const outside = top ? undefined : (list.ownerRecords || []).filter(function (r) { return r.ownerId === id; })[0];
  // 自己在榜外但和榜上的人同分時，也是同一個名次；不同分就不寫名次，和本週的榜一樣
  const tied = outside ? records.filter(function (r) { return Number(r.score) === Number(outside.score); })[0] : undefined;
  const own = top ? { rank: Number(top.rank), score: Number(top.score) } : outside ? { rank: tied ? Number(tied.rank) : 0, score: Number(outside.score) } : null;
  const owners = records.filter(function (r) { return Number(r.score) === score; }).map(function (r) { return r.ownerId; }), names = displayNames(nk, owners);
  return { names: owners.map(function (o) { return names[o] || DEFAULT_NAME; }), score: score, own: own };
}

/** 停用帳號的紀錄。停用時只刪得掉這一期的，上週已經結算的還留著，讀上週的人要自己濾掉。 */
function withoutBanned(nk: nkruntime.Nakama, records: nkruntime.LeaderboardRecord[]): nkruntime.LeaderboardRecord[] {
  if (records.length === 0) return records;
  const off: { [id: string]: boolean } = {};
  nk.accountsGetId(records.map(function (r) { return r.ownerId; })).forEach(function (a) { if (a.disableTime > 0) off[a.user.userId] = true; });
  return records.filter(function (r) { return !off[r.ownerId]; });
}

function weekOf(time: number): number { return Math.floor((time - WEEK_ORIGIN) / (7 * 86400)); }

/** 只接受遊戲伺服器以 http_key 呼叫。同一個 matchId 重送多次，結果和送一次相同。 */
function rpcReportMatch(ctx: nkruntime.Context, logger: nkruntime.Logger, nk: nkruntime.Nakama, payload: string): string {
  if (ctx.userId) throw fail(nkruntime.Codes.PERMISSION_DENIED, "只有遊戲伺服器能回報");
  const report = checkReport(parse(payload));
  const ids = report.players.filter(function (p) { return p.userId !== null; }).map(function (p) { return p.userId as string; });
  // 對局期間刪除的帳號會讓整筆寫入失敗，先排除
  const known = displayNames(nk, ids);
  const members = report.players.filter(function (p) { return p.userId !== null && known[p.userId] !== undefined; });
  const memberIds = members.map(function (p) { return p.userId as string; });
  const ranked = !report.casual && members.filter(function (p) { return !p.idle; }).length >= RANKED_MIN;

  const duplicate = saveReport(nk, report, members, memberIds, ranked);
  // 排行榜由已存的戰績重算，所以重送時也能補上之前沒寫成功的部分
  if (ranked) rankFromStats(nk, memberIds);
  if (!duplicate && report.series) announceSeries(ctx, logger, nk, report.series);
  logger.info("對局 %s：%d 名玩家%s%s", report.matchId, members.length, ranked ? "，列入戰績" : "", duplicate ? "（重複回報）" : "");
  return JSON.stringify({ duplicate: duplicate, ranked: ranked });
}

/** 分隊時哪一隊贏，平手或沒有分隊是 0。算法同遊戲的 Teams.Luck：人數不同時比平均。 */
function winningSide(players: ReportedPlayer[]): number {
  const sums = [0, 0, 0], counts = [0, 0, 0];
  players.forEach(function (p) { sums[p.team] += p.luck; counts[p.team]++; });
  // 和遊戲的 Teams.Luck 一樣四捨六入五成雙：2.5 是 2，否則遊戲裡平手、這裡卻記成有一隊贏
  const score = function (team: number): number { return counts[1] === counts[2] || counts[team] === 0 ? sums[team] : roundHalfEven(sums[team] / counts[team]); };
  return score(1) === score(2) ? 0 : score(1) > score(2) ? 1 : 2;
}

/** 和 C# 的 MathF.Round 相同：剛好一半時取偶數。 */
function roundHalfEven(x: number): number {
  const down = Math.floor(x), rest = x - down;
  return rest > 0.5 || rest === 0.5 && down % 2 !== 0 ? down + 1 : down;
}

function withSide(entry: HistoryEntry, team: number, side: number): HistoryEntry {
  entry.team = team;
  entry.side = side;
  return entry;
}

/** 對局紀錄、戰績與歷史在同一個交易寫入。 @returns 這場是否早已存過。 */
function saveReport(nk: nkruntime.Nakama, report: Report, members: ReportedPlayer[], memberIds: string[], ranked: boolean): boolean {
  const marker = { collection: "matches", key: report.matchId, userId: SYSTEM_USER };
  const time = Math.floor(Date.now() / 1000), side = winningSide(report.players);
  for (let attempt = 0; ; attempt++) {
    if (nk.storageRead([marker]).length > 0) return true;
    const saved = readPlayers(nk, memberIds);
    const writes: nkruntime.StorageWriteRequest[] = [{
      collection: marker.collection, key: marker.key, userId: marker.userId, version: "*", permissionRead: 0, permissionWrite: 0,
      value: { time: time, map: report.map, seconds: report.seconds, ranked: ranked, why: report.why, side: side, players: report.players },
    }];
    members.forEach(function (p) {
      const id = p.userId as string, s = saved[id];
      if (ranked) {
        // 中途離開或掛機的人由電腦代打，不算他贏，也不計入最高氣運
        const bot = p.left || p.idle, won = p.rank === 1 && !bot ? 1 : 0, week = weekOf(time);
        const jobs = s.stats.jobs || {}, job = jobs[p.profession] || { matches: 0, wins: 0 };
        jobs[p.profession] = { matches: job.matches + 1, wins: job.wins + won };
        const stats: Stats = {
          matches: s.stats.matches + 1,
          wins: s.stats.wins + won,
          week: week,
          weekWins: (s.stats.week === week ? s.stats.weekWins || 0 : 0) + won,
          bestLuck: bot ? s.stats.bestLuck : Math.max(s.stats.bestLuck, p.luck),
          jobs: jobs,
        };
        writes.push({ collection: "player", key: "stats", userId: id, version: s.statsVersion, permissionRead: 1, permissionWrite: 0, value: stats });
      }
      const entry: HistoryEntry = { matchId: report.matchId, time: time, map: report.map, rank: p.rank, players: report.players.length, luck: p.luck, profession: p.profession, ranked: ranked };
      if (p.left || p.idle) entry.carried = true;
      writes.push({ collection: "player", key: "history", userId: id, version: s.historyVersion, permissionRead: 1, permissionWrite: 0, value: { matches: [p.team > 0 ? withSide(entry, p.team, side) : entry].concat(s.history).slice(0, HISTORY_KEEP) } });
    });
    try {
      nk.multiUpdate(null, writes, null, null);
      return false;
    } catch (e) {
      // 同一人的另一場剛好同時寫入：重讀後再試
      if (attempt >= 4) throw e;
    }
  }
}

const UUID = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/;

function isInt(v: any, min: number, max: number): boolean {
  return typeof v === "number" && Math.floor(v) === v && v >= min && v <= max;
}

function checkReport(r: any): Report {
  const bad = fail(nkruntime.Codes.INVALID_ARGUMENT, "對局結果格式不合");
  if (typeof r.matchId !== "string" || !UUID.test(r.matchId) || !isInt(r.map, 0, 255) || !isInt(r.seconds, 0, 86400)) throw bad;
  if (!Array.isArray(r.players) || r.players.length < 1 || r.players.length > MAX_PLAYERS) throw bad;
  const seen: { [id: string]: boolean } = {};
  const players = r.players.map(function (p: any): ReportedPlayer {
    if (p === null || typeof p !== "object") throw bad;
    const userId = p.userId === undefined ? null : p.userId;
    if (userId !== null) {
      if (typeof userId !== "string" || !UUID.test(userId) || seen[userId]) throw bad;
      seen[userId] = true;
    }
    if (typeof p.name !== "string" || p.name.length > 32 || typeof p.left !== "boolean") throw bad;
    if (!isInt(p.profession, 0, 255) || !isInt(p.luck, 0, 1e6) || !isInt(p.rank, 1, MAX_PLAYERS) || !isInt(p.hits, 0, 1e6) || !isInt(p.taken, 0, 1e6)) throw bad;
    const player: ReportedPlayer = { userId: userId, name: p.name, profession: p.profession, luck: p.luck, rank: p.rank, hits: p.hits, taken: p.taken, left: p.left, idle: p.idle === true, team: isInt(p.team, 0, 2) ? p.team : 0 };
    // 和誰坐在同一台電腦前；他沒有自己的帳號，1.0.14 以前的遊戲伺服器不會送
    if (userId === null && typeof p.with === "string" && UUID.test(p.with)) player.with = p.with;
    return player;
  });
  const why = (Array.isArray(r.why) ? r.why : []).slice(0, MAX_WHY).map(function (w: any) { return cleanText(w, MAX_WHY_TEXT); }).filter(function (w: string) { return w !== ""; });
  return { matchId: r.matchId, map: r.map, seconds: r.seconds, casual: r.casual === true, why: why, players: players, series: checkSeries(r.series) };
}

/** 只拿來到 Discord 說一聲，格式不對就當作沒有，不影響戰績。1.0.11 以前的遊戲伺服器不會送。 */
function checkSeries(s: any): Series | null {
  if (s === null || typeof s !== "object" || !isInt(s.games, 1, 99) || !Array.isArray(s.standings) || s.standings.length < 2 || s.standings.length > MAX_PLAYERS) return null;
  const standings = s.standings.map(function (p: any) { return { name: cleanName(p && p.name), score: p && isInt(p.score, 0, 1e6) ? p.score : 0 }; });
  return { games: s.games, standings: standings };
}
