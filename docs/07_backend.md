# 帳號與配對後端（v1 暫定）

Nakama 3.43.1 加 PostgreSQL 17，只管對局前後的事；對局仍由 Godot 伺服器模擬（設計基準第 12、15 節）。沒有後端時，單機、區網與專用伺服器完全照舊。

## 在本機啟動

需要 Docker：

```bash
cd backend
./setup.sh                       # 第一次執行，產生隨機密鑰到 backend/.env
docker compose up -d --build
node --test tests/smoke.mjs      # 選用，端到端檢查，需要 Node 22
```

同時會啟動一台只收後端玩家的遊戲伺服器（首次建置約下載 1.3 GB；只要後端就加上 `nakama`）。玩家連線用 7350；管理後台在 <http://127.0.0.1:7351>，帳號 `admin`，密碼是 `.env` 的 `NAKAMA_CONSOLE_PASSWORD`。`docker compose down` 停止，加上 `-v` 會連同所有帳號資料一起刪除。

## 在遊戲裡使用

主選單的「線上配對」會自動建立帳號並登入，帳號只存在這台電腦；打到第 5 場還沒綁定信箱會提醒一次，之後場數變成四倍才再提醒。預設連本機的後端。

- 主頁的「伺服器：」按鈕可以新增、選擇與移除伺服器，只填網域就好。登入成功過的會記住，下次自動連最後用的那台；打錯或連不上的網址不會取代它。
- 每台伺服器的帳號、好友與戰績分開，登入用的裝置編號也各用一組，不會把這台的登入資料送到別台。換回來時原本的帳號還在。
- 移除一台會連那裡的登入資料一起丟掉，沒綁信箱的帳號就登不回去，所以要按兩次。`server.cfg` 指定的那台會一直在清單上。
- `http://` 開頭的伺服器會標「沒有加密」。
- 遊戲自動更新以現在選用的這台為準：它還沒換版就先不更新。更新後，清單上還沒換版的其他伺服器會暫時連不進場，等它們換版就好。

- 「開始配對」等 20 秒，沒湊到人就進公開房由電腦補位。有真人正在打、還有電腦可以接手時，等待畫面會出現「加入進行中的對局」，不必等。填房號再按「進房」可以和朋友同房。
- 「好友」頁有自己的 6 碼代碼，朋友輸入後你答應就成為好友。最近十場同場過的真人會列在名單最後，按「加好友」就能送出申請，不必知道代碼；剛打完時結算畫面也能直接加。名單上看得到誰在線上，按「邀請進房」對方就會收到，按「加入」就到同一間，不必唸房號。好友正在玩而且房間還有空位時，也能直接按「加入」，對局中就接手一個電腦（暫定）。進了大廳之後也能按「邀請好友」再找人。邀請三分鐘內有效、只能用一次；對方停在主選單、線上配對或打單機時都看得到：主選單與單機會跳出紙牌，按「加入」、F2 或手把 Back 就過去，按「略過」就不再提醒這個邀請。用位址直接連線的房間裡看不到。停在主選單時，有人想加你好友也會提示一次，可以直接答應；沒理會的話之後到「好友」頁處理。
- 對局中遊戲閃退或離開，座位由電腦代打；再打開「線上配對」按「回到對局」就能接手，打完仍算數。全部的人都離開超過 60 秒，那場就會關閉。
- 帳號存在這台電腦的 `account.cfg`，裡面的裝置編號等同密碼，不要分享。綁定信箱後可以在別台電腦登入；目前沒有寄驗證信，忘記密碼時，只要還有一台電腦是登入狀態就能在「帳號」頁重設。
- 「帳號」頁可以刪除帳號，無法復原。已經做好的備份裡仍有舊資料，約 14 天後才會隨備份輪替消失；還原備份會讓刪掉的帳號回來。

給別台電腦的人玩時，修改 `backend/.env`：`GAME_HOST` 填他們連得到的位址，`BIND_ADDRESS` 改成 `0.0.0.0`，再執行一次 `docker compose up -d`。

`backend/tests/match.sh` 會用兩個真正的客戶端從登入跑到結算。

客戶端用官方 Nakama .NET SDK 3.24.0，全部包在 `client/Backend/BackendClient.cs`。SDK 預設的 WebSocket 轉接器在關閉 IPv6 的電腦上連不出去，所以改用內建的 `WebSocketStdlibAdapter`。

## 介面

邏輯在 `backend/nakama/src/main.ts`。客戶端只用登入、配對、通知與下列 RPC，不直接碰 Nakama 的儲存與排行榜，日後要換後端時影響範圍小。

| RPC | 呼叫者 | 內容 |
|---|---|---|
| `profile` | 玩家 | 名字、戰績（場數、勝場、單局最高氣運）、最近 20 場、各職業的場數與勝場（1.0.5 之後打的才有） |
| `match_detail` | 玩家 | 最近對局裡某一場（`matchId`）所有人的結果；自己沒打的看不到 |
| `rename` | 玩家 | 改名，規則和 `Wire.CleanName` 相同 |
| `change_password` | 玩家 | 已登入的電腦重設信箱帳號的密碼 |
| `delete_account` | 玩家 | 永久刪除帳號、戰績與排行榜紀錄；對局紀錄保留但抹掉編號與名字 |
| `play` | 玩家 | 不等配對，直接取得公開房、指定房號，或好友那裡（`from`：先看邀請，再看他現在的房間）的票證 |
| `leaderboard` | 玩家 | `week_wins`（每週一 00:00 台灣時間歸零）、`wins` 或 `best_luck` 的前 20 名與自己的名次；`week_wins` 另附上週榜首 `last`；`friends` 為真時只和好友比 |
| `friends` | 玩家 | 自己的代碼與名單，每 5 秒讀一次；20 秒沒讀就當作離線。`online` 是選單與對局中的總人數，`playing` 是現在直接進場會遇到幾個真人，都只供顯示 |
| `friend_add`、`friend_accept`、`friend_remove` | 玩家 | 用代碼送出邀請、答應、移除（也用來拒絕與收回）；最多 50 人。被拒絕的人 7 天內不能再送申請，除非對方主動加他 |
| `recent_players` | 玩家 | 最近十場同場過的真人，帶 `matchId` 就只看那一場；`friend_add` 除了代碼，也接受其中一人的 `id` |
| `friend_records` | 玩家 | 和每位好友同場的場數與名次在前的場數，只算列入戰績、雙方都打完的對局。每次都掃過所有對局，只在打開好友頁時讀 |
| `friend_invite` | 玩家 | 請好友到某個房號，只能邀請互為好友的人；已經在房裡時附上伺服器位址，只接受登記過的 |
| `server_heartbeat` | 遊戲伺服器 | 登記位址、房間數與憑證；玩家呼叫會被拒絕 |
| `report_match` | 遊戲伺服器 | 以 `http_key` 回報結果；玩家呼叫會被拒絕 |

其餘用不到的入口（直接寫儲存、改帳號欄位、查別人的帳號、聊天、隊伍、轉送對局）都關閉。

## 配對與交接

1. 客戶端加入 Nakama 配對。人數條件由伺服器決定：先湊 8 人，約 15 秒後 2 人以上就成局。
2. 後端挑一台遊戲伺服器，產生房號，用通知（代碼 100）把位址、房號、票證與伺服器憑證發給每個人；沒有伺服器可用時改發代碼 101。等不到人時改呼叫 `play`，空位由電腦補上。配對成局的房開打後也開放接手電腦，好友房不開放。
3. 客戶端以 DTLS 加密連到遊戲伺服器並出示票證，只接受第 2 步拿到的那張憑證。

遊戲伺服器每 15 秒登記一次，順便回報誰在房裡，好友名單的「對局中」以此為準；40 秒沒消息就不再分配。登記資料含連線格式的版本（`Wire.Version`），玩家只會配到同版本的人與伺服器；沒有同版本的伺服器時，登入後就會提醒更新。可以開很多台：配對成局的放到最空的一台；自己進場的人依房號決定，同房號會到同一台；沒填房號則去有真人可以一起打的那台，都沒有就集中到第一台有空房的。開關伺服器的瞬間，同房號的人可能被分到不同台。

憑證與私鑰每次啟動重新產生，私鑰不離開伺服器的記憶體。伺服器對外的位址由 `LUCKFALL_PUBLIC_HOST` 與 `LUCKFALL_PUBLIC_PORT` 指定，`compose.yaml` 會從 `.env` 的 `GAME_HOST`、`GAME_PORT` 帶入。

票證是 `userId.到期秒數.房號.名字.亂數.簽章`，簽章為前五段的 HMAC-SHA256，效期 90 秒。配對產生的房號前面有 `~`，伺服器據此分辨陌生人的房間與好友房。遊戲伺服器和後端共用 `TICKET_SECRET`，不需要連線就能驗證。

## 對局結果

- 以 `matchId` 去重，伺服器可以放心重送。
- 對局紀錄、戰績與歷史在同一個交易寫入；排行榜由戰績重算。
- 至少 2 名有帳號、而且沒有掛機的玩家才列入戰績與排行榜（暫定），只有自己和電腦的對局只留在歷史。
- 用房號或邀請開的好友房由房主按準備才倒數，也能改時間、請人離開；改過時間的對局不列入戰績，改人數不影響（暫定）。
- 換過按鍵的秒數不到全場四分之一算掛機（暫定），一開場就離線的人也算。
- 中途離開的人不算贏，也不計入最高氣運（暫定）。

## 公開架設

需要：

- 一台有固定 IP 的 Linux 主機，裝好 Docker 與 Compose。建議 2 核心、記憶體 2 GB 以上，可同時開 10 間滿房，量測見 [06_network_protocol.md](06_network_protocol.md)。
- 防火牆開放 TCP 80、TCP 443 與 UDP 7777。這份文件沒有附連線限速的指令，因為還沒有實測過任何一條。
- 一個 A 記錄指到主機的網域。用 Cloudflare 時要設成「僅 DNS」，它的代理與 Tunnel 不能轉送遊戲用的 UDP。

映像放在 GHCR，標籤就是遊戲版本，只有 x86_64。目前是公開的，不用登入。之後改成私有的話，主機要先登入一次：到 GitHub 的 Settings → Developer settings → Personal access tokens → Tokens (classic) 建立只有 `read:packages` 權限的權杖，執行下一行，密碼貼上權杖。

```bash
docker login ghcr.io -u 你的GitHub帳號
```

然後啟動：

```bash
git clone https://github.com/dwvwdv/Luckfall.git
cd Luckfall/backend
./setup.sh play.example.com
docker compose pull
docker compose up -d --no-build
```

`.env` 的 `LUCKFALL_VERSION` 決定用哪一版，要和發給朋友的遊戲相同（主選單左上角看得到），`setup.sh` 會填目前的版本。`--no-build` 避免拉不到映像時改用主機上的程式碼建置，那可能和玩家的版本不同。

確認成功：

```bash
./check.sh
```

它會檢查服務、版本、登記、位址設定與 HTTPS，每一項不通過都會寫原因，不會印出密鑰，可以整段貼給別人看。UDP 有沒有被防火牆擋住檢查不到；要實際進遊戲按「開始配對」，能進到對局才算通。

會多啟動一個 Caddy，自動申請 HTTPS 憑證，並擋下只給遊戲伺服器用的入口。Nakama 本身只留在本機。玩家不必自己輸入網址：在發給朋友的遊戲資料夾裡，執行檔旁邊放一個 `server.cfg`，內容如下。玩家自己改過網址時以他的為準。沒有這個檔案的人，在「線上配對」頁填網域也連得到。

```ini
[backend]
url="https://play.example.com"
```

`.env` 已經存在時 `setup.sh` 不會覆寫（換掉密鑰會讓資料庫連不上），請自行加上或修改：`GAME_HOST=網域`、`BIND_ADDRESS=0.0.0.0`、`PROXY_COUNT=1`、`API_BIND=127.0.0.1`、`DOMAIN=網域`、`COMPOSE_PROFILES=public`。

內建的 HTTPS 只在本機以 `localhost` 的自簽憑證測過，還沒有在真正的網域上跑過。

### 主機上已經有別的網站

80 和 443 被占用時，不要啟動內建的 HTTPS：執行 `setup.sh` 後，刪掉 `.env` 的 `COMPOSE_PROFILES` 與 `DOMAIN` 兩行，再由原本的反向代理轉送到 `127.0.0.1:7350`。`PROXY_COUNT` 填代理層數，一層就維持 1。nginx 的設定：

```nginx
server {
    listen 443 ssl;
    server_name play.example.com;
    # ssl_certificate 與 ssl_certificate_key 用你原本的做法
    client_max_body_size 64k;
    location ~* ^/v2/rpc/(report_match|server_heartbeat) { return 404; }
    location / {
        proxy_pass http://127.0.0.1:7350;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection "upgrade";
        proxy_read_timeout 1h;
    }
}
```

用 Cloudflare Tunnel 也可以，但 Tunnel 只能負責登入與配對，遊戲的 UDP 7777 仍要直接連到主機：Tunnel 的網域轉到 `http://127.0.0.1:7350`，`.env` 的 `GAME_HOST` 改填主機的 IP，防火牆只需要開 UDP 7777。cloudflared 自己跑在容器裡時，讓它加入 `luckfall-backend_default` 網路，改轉到 `http://nakama:7350`。玩家會看得到主機的 IP。

nginx 的轉送規則用端到端檢查測過（未含憑證），Tunnel 還沒有測過。

### 沒有網域

可以先這樣試：`./setup.sh` 不加網域，把 `.env` 的 `GAME_HOST` 改成主機的 IP、`BIND_ADDRESS` 改成 `0.0.0.0` 再啟動，防火牆開放 TCP 7350 與 UDP 7777，`server.cfg` 填 `http://主機IP:7350`。這樣登入資料沒有加密，只適合短期測試。每個網址用各自的帳號，之後改用網域時要保留帳號的話，先綁定信箱再用信箱登入。

## 更新版本

在 `backend` 資料夾執行：

```bash
git pull
./update.sh
```

它會拉下新版映像、改好 `.env` 的 `LUCKFALL_VERSION`、換版，最後跑一次 `./check.sh`。帳號與戰績都會留著。拉不到映像時不會更改任何東西。要指定版本就寫 `./update.sh 1.0.4`，新版有問題時也這樣退回舊版；朋友的遊戲不會自動換回舊版，兩版協定不同時要請他們到 Releases 下載那一版。

換版時會通知遊戲伺服器關閉：還在大廳的人會被請出去，進行中的對局打完、看完結算並送出結果後才換成新版，最多等 10 分鐘。這段時間不能開新的對局，沒有人在玩時會立刻換好。不想等就在另一個終端機執行 `docker compose kill game`。

新舊版的遊戲可能連不起來。1.0.6 起玩家的遊戲會自動更新：線上伺服器換版以前，用過線上配對的人會先留在舊版；換版以後，他們回到主選單就會更新。所以伺服器晚一點換版沒關係，換好就不必再通知朋友。版本對不上的人登入後會看到「遊戲版本和線上伺服器不同」。

### 自動換版

不想每次自己換版的話可以啟用，預設是關的：

```bash
./autoupdate.sh on      # 每小時檢查一次
./autoupdate.sh on 5    # 或每天 5 點檢查一次，用這台主機的時間
./autoupdate.sh off     # 停用
```

它在目前使用者的 crontab 加一行，讀 GitHub Releases 的最新穩定版（和玩家的遊戲讀同一份），有新版才把程式碼換到那一版並執行 `./update.sh`，所以同樣會等對局打完、保留帳號與戰績。需要 `cron`、`curl`、`flock`，以及能執行 `docker` 的使用者。紀錄在 `backend/autoupdate.log`。

- 每一版只自動換一次。用 `./update.sh 舊版本` 退回後不會又被換上去，要等再下一版。
- 新版不正常時不會自己退回，因為退回舊版後，已經更新的玩家就連不進來；紀錄裡會寫退回的指令。
- 拉不到映像、讀不到版本、或你改過 repo 裡的檔案而合併不了時，伺服器維持原狀。
- 啟用代表信任這個 repo 之後發布的每一版，會在你的主機上直接執行。想先看過再換就不要啟用。

改版本號的 PR 合併後，`映像` 工作流程會用那個 commit 建置兩個映像、確認整套能啟動，再放到 GHCR，最後不登入拉下來啟動一次。已經有的版本不會覆寫。

每個服務的紀錄檔最多留 50 MB，舊的會自動刪掉。用 `docker compose logs --tail 50 服務名稱` 查看。

## 備份與還原

`backup` 服務每天備份一次到 `backend/backups/`，保留最近 14 份。備份含玩家信箱與密碼雜湊，不要公開；要防主機損壞，請另外複製到別的地方。

```bash
docker compose exec backup sh /backup.sh now                # 立刻備份
docker compose stop nakama game                             # 還原前先停止使用資料庫的服務
docker compose exec backup sh /backup.sh restore 備份檔名   # 會先替現況留一份備份
docker compose start nakama game
```

## 已知的限制

- 登入已限流：同一位址每分鐘 60 次裝置登入、20 次信箱登入，同一信箱 10 分鐘 10 次。擋不住用很多位址的攻擊。
- 管理後台與 PostgreSQL 不可對外開放。現在的設定只把後台開在本機，資料庫完全不開。
- 好友的在線狀態與房間邀請只放在 Nakama 的記憶體，重啟會清空，也不能跨多台 Nakama 共用。
- 兩個自己的帳號都有人（或程式）操作時仍可刷勝場。刻意不擋同一個網路位址，否則住在一起的朋友會打不了戰績。
- `NAKAMA_SERVER_KEY` 內建在客戶端，任何人都看得到，不能當成密鑰。
