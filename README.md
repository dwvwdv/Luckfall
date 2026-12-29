# 奪運 Luckfall

沒有死亡、以氣運掠奪為核心的中式 2D 橫版亂鬥。4–8 人、一局 5 分鐘、各自為戰：把別人炸得氣運四散，搶到最後的人贏。

**[下載最新版（Windows、Linux、安卓）](https://github.com/dwvwdv/luckfall/releases/latest)**　電腦版解壓縮就能玩，之後會自動更新；安卓下載 `.apk` 安裝。

![八個人在市集混戰，木匠立起一面牆](docs/images/play.webp)

| ![主選單](docs/images/menu.png) | ![龍宮](docs/images/dragon_palace.png) |
|---|---|
| ![懸山](docs/images/peaks.png) | ![寒江](docs/images/river.png) |
| ![染坊](docs/images/dyeworks.png) | ![黃昏的烽火台](docs/images/beacon_dusk.png) |
| ![竹林](docs/images/bamboo.png) | ![除夕](docs/images/new_year.png) |

![八種職業與技能](docs/images/professions.webp)

單機、多人同機、同網路與線上配對都能玩，空位由電腦補滿；八種職業、十七張場地，也能每局現排新場地或自己畫。設計基準見 `奪運_Luckfall_遊戲設計與技術架構基準.md`，原型暫定的規則與數值見 [docs/01_core_rules.md](docs/01_core_rules.md)，職業見 [docs/04_professions.md](docs/04_professions.md)。

## 直接試玩

到 [Releases](https://github.com/dwvwdv/luckfall/releases/latest) 下載 Windows 的 `.zip` 或 Linux 的 `.tar.gz`，解壓縮後執行。執行檔與 `data_` 資料夾要放在一起；Windows 第一次會出現 SmartScreen 警告（程式沒有簽章），按「其他資訊」再按「仍要執行」。

想試還沒發布的版本，到 [Actions](https://github.com/dwvwdv/luckfall/actions/workflows/ci.yml?query=branch%3Amaster) 點最新一次成功的執行，在頁面底部的 Artifacts 下載（需登入 GitHub，保留 30 天）。

給朋友看的說明在 [docs/試玩說明.txt](docs/試玩說明.txt)，下載檔裡也有一份。

## 安卓版

需要 Android 7.1 以上、64 位元（arm64）的手機。操作鈕會出現在畫面上，大小、左右手與位置可以在「設定」或暫停時的「操作鈕」調整，接藍牙手把或鍵盤時自動收起；可以和同一版本的電腦版連線。

自己匯出（要有 Android SDK 的 `build-tools;36.1.0`、`platforms;android-36`、`cmdline-tools;latest`，Java 17 以上，與 Godot 的安卓匯出範本）：

```bash
ANDROID_HOME=~/Android/Sdk tools/export_android.sh build/android/Luckfall.apk
```

CI 每次都會匯出，並在模擬器上實際玩一次（`tests/android.sh`）。要隨版本一起發布，先在 repo 的 Settings → Secrets and variables → Actions 設定：

- `ANDROID_KEYSTORE_BASE64`：簽章金鑰檔（PKCS12 或 JKS）的 base64，別名不限，會用第一把能簽章的
- `ANDROID_KEYSTORE_PASSWORD`：金鑰檔的密碼；金鑰本身的密碼要和它相同

沒有設定時只發布電腦版。金鑰遺失或換掉後，已經安裝的人就不能直接更新，要先移除再裝，請自己另外備份，不要放進 repo。

## 發布與自動更新

改 `project.godot` 的 `config/version` 並合併到 master，就會自動發布：先由「映像」把同版本的伺服器放上 GHCR，再由「發布」把那個 commit 通過 CI 的 Windows 與 Linux 版公開到 [Releases](https://github.com/dwvwdv/Luckfall/releases)。中途失敗時，修好後在 Actions 手動執行「發布」。

遊戲回到主選單時會查最新的 Release（最多每 10 分鐘一次），有新版就下載、核對 SHA-256、替換並重新開啟，`server.cfg` 等自己放的檔案會留著。1.0.5 以前的版本沒有這個功能，要手動換最後一次。

- 更新後第一次開到主選單會顯示這一版的新東西，內容寫在 `client/News.cs`；發布前加一筆，只有修正的版本不必加。
- 按「這次先不更新」可以略過；沒有網路時直接照常玩。
- 新版的連線協定不同，而玩家現在選用的線上伺服器還沒換版時，會先不更新，等伺服器換好；想先換的人可以按「現在更新」。
- 替換由下載好的新版執行，它在這台電腦上跑不起來就不會動到舊版；替換到一半失敗，或新版一開就異常結束，會還原並重開舊版。
- 安卓不能自己替換：有新版時主選單會出現更新按鈕，在遊戲裡下載並核對後打開系統的安裝畫面，由玩家按「更新」。
- 更新只信任這個 repo 的 Release。能發布 Release 的人就能把程式送到所有玩家的電腦，GitHub 帳號請開啟兩步驟驗證。
- 遊戲不會自動換回舊版。發布了有問題的版本時，把它改成 pre-release 就不會再有人更新到它，再發布一個版本號更高的修正版。

實作在 `client/Update/`；`tests/update.sh` 用匯出的遊戲實際更新一次，CI 在 Linux 與 Windows 都會跑。

## 從原始碼執行

需要 [Godot 4.8 .NET 版](https://godotengine.org/download) 與 .NET SDK 10。

```bash
dotnet build Luckfall.sln
godot --path .
```

| 操作 | 鍵盤 | 手把 |
|---|---|---|
| 移動 | A / D 或方向鍵 | 左類比、十字鍵 |
| 跳躍（按久跳高） | 空白鍵或 K | A |
| 穿下平台 | S + 跳躍 | 下 + A |
| 放爆竹 | J 或 X | X |
| 拋爆竹 | U 或 V | Y |
| 職業技能 | L 或 C | B |
| 喊話（四句，可在「設定」的「喊話」從十六句裡挑） | 1、2、3、4 | 右類比 上、右、下、左 |
| 打字聊天（連線時）| Enter 打字與送出，Esc 取消；打字時可按「不看 某人」關掉他的話 | |
| 選單 | Esc | Start |
| 接受好友邀請 | F2，或按紙牌上的「加入」 | Back |
| 全螢幕 | F11，或選單裡的「全螢幕」 | |

主選單「設定」與暫停選單裡的「自訂按鍵」可以更改鍵盤與手把按鍵。

## 全新場地與自己做的場地

- 單機頁選「新」，每一局都現排一張沒人玩過的場地。排好的場地會先檢查走不走得通，再讓電腦試打，挑出熱鬧的一張。
- 單機頁的「闖關」連過九關，電腦愈來愈強、要求的名次愈來愈高，三炷香燒完就從頭來。進度會存著。
- 單機頁的「多人同機」讓兩到四個人用同一台電腦玩：鍵盤可以分左右兩人，手把按 Start 就加入當 3P、4P，所以一支手把就能三個人玩。可以單挑、加入電腦混戰、同隊打電腦，或一起闖關（一人進名次就過關，進度和單人闖關分開存）。接了手把就是 1P 鍵盤、2P 手把（兩支時 1P 也能拿第二支）；沒有手把時鍵盤分左右兩邊，1P 用 WASD 與 F、G、H，2P 用方向鍵與 `,` `.` `/`（或數字鍵盤 1、2、3）。不留成績，手機版沒有這一項。
- 單機頁的「畫新的」可以自己畫，畫好就能試玩，也可以讓電腦試打，看哪些平台沒人去。滑鼠、鍵盤、手把都能畫，最多留六張。
- 玩到喜歡的場地，暫停或結算時按「留下這張場地」，之後能再玩或拿來改。
- 主頁右下是「今日差事」，每天三件，做完蓋一個章；左下是自己的角色牌，按下去換顏色與跟班（成績與章集夠了會愈來愈多）。
- 結算按「存成圖片」會存下名次，這局有「最佳一炸」的話再附一張動圖，可以直接貼給朋友看。
- 跟朋友玩時，房主在大廳按「場地」就能選「全新」或自己畫的，朋友不必先下載。也可以在編輯器按「複製代碼」，把一行文字貼給朋友。

![場地編輯器](docs/images/editor.png)

作法與檢查規則見 [docs/02_maps.md](docs/02_maps.md)。

## 連線

在主選單進入「連線對戰」後按「開房間」，同一個網路的朋友會在同一頁看到你的房間，點一下就能加入（遊戲用 UDP 7777，搜尋用 UDP 7778）。看不到時可以手動輸入位址，通常是防火牆或路由器擋下廣播。

朋友不在同一個網路時，房主先把「外網朋友加入」切成「開」再開房間。遊戲會請路由器自動開放 UDP 7777，大廳會顯示要給朋友的位址，朋友在「連線對戰」的位址欄輸入後按「加入」。關房時會收回。路由器不支援時，大廳會說明原因，可以：

- 自己在路由器把 UDP 7777 轉到這台電腦，再把外網位址（搜尋「我的 IP」）給朋友。
- 大家都裝 [Tailscale](https://tailscale.com/) 並加入同一個網路，朋友輸入房主的 `100.` 開頭位址。電信商沒有給獨立外網位址時只能用這個方法，或改用下面的伺服器。

第一次開房時 Windows 會詢問是否允許連線，要按「允許」。

大廳右上角的「系列賽」讓好友房連打 3、5 或 7 局，累計各人的氣運，最後公布總冠軍。

房主可以在大廳按座位旁的「請離」（按兩次確認）請人離開，對方一分鐘內不能回到這間房。對局中 20 秒沒有操作會由電腦代打，按任一操作鍵就接手。

也可以開專用伺服器：

```bash
godot --headless --path . -- --server --port=7777
```

或在 Linux 主機用 Docker（首次建置會下載約 1.3 GB）：

```bash
docker compose up -d --build
```

一台伺服器預設最多 10 間房（`--rooms=N`）。房號留空會自動配對；填相同房號就能和朋友同房。

在大廳待最久的人是房主，可以更改場地、人數、電腦難度與時間。人數是 4 到 8，真人不足時才用電腦補到這個數字。時間預設 5 分鐘，可改成 3、8 或 10 分鐘；公開配對的房間，時間與人數固定用伺服器的設定。改設定會取消所有人的準備。

專用伺服器的地圖預設每局輪替（依人數跳過不適合的，結算時可以投票選下一張），加上 `--map=0`（廟埕）、`1`（市集）、`2`（懸山）、`3`（石窟）、`4`（龍舟渡）、`5`（茶樓）、`6`（戲台）、`7`（燈會）、`8`（寒江）、`9`（烽火台）、`10`（擂台）、`11`（染坊）、`12`（竹林）、`13`（除夕）、`14`（龍宮）、`15`（溫泉）或 `16`（雲海）可固定，房主也不能改；`--bots=0`（輕鬆）、`1`（普通）或 `2`（困難）設定補位電腦的初始難度，`--match-seconds=480` 設定一局的秒數（省略為 300；3、5、8、10 分鐘以外的長度房主不能改）。

協定與已知限制見 [docs/06_network_protocol.md](docs/06_network_protocol.md)。這種直接連線沒有加密與帳號驗證，請只在信任的網路使用；下面的線上配對兩者都有。

## 帳號與配對後端

選用。以 Nakama 與 PostgreSQL 提供帳號、配對、戰績與排行榜，可用 Docker 在本機執行，見 [docs/07_backend.md](docs/07_backend.md)。啟動後在主選單按「線上配對」。沒有後端也能照常單機與區網遊玩。

## 測試

```bash
dotnet test tests/Luckfall.Shared.Tests -c Release
```

自動對戰並截圖，方便檢查畫面：

```bash
godot --path . -- --demo --seed=5 --speed=60 --shots=/tmp/shots --shot-ticks=420,1500
```

## 結構

| 目錄 | 內容 |
|---|---|
| `shared/` | 規則、地圖、模擬、Bot。純 .NET，不依賴 Godot，Client 與 Server 共用 |
| `server/` | ENet 伺服器節點，可 headless 執行，也可由客戶端開房時內嵌 |
| `client/` | 畫面、介面、輸入。只讀 `MatchSnapshot`，不改規則 |
| `tools/` | 產生素材的腳本 |
| `assets/` | 圖片、字型與聲音。角色圖每格 48x48，十列依序為待機、跑、跳、受擊、放爆竹、施法、勝利、休息、游泳、作揖，`_master` 是名家裝，以 `tools/pack_characters.py` 組成 |
| `backend/` | Nakama 後端與本機 Docker 設定 |
| `tests/` | 規則與完整 Bot 對局測試 |

字型為 [Fusion Pixel](https://github.com/TakWolf/fusion-pixel-font)，採 OFL 1.1 授權，授權文件在 `assets/fonts/`。角色、場景等美術以 PixelLab 產生。介面圖與特效由 `tools/make_ui.py`、`tools/make_fx.py` 產生（需要 Pillow）。音效與音樂由 `tools/make_audio.py` 合成（需要 numpy 與 ffmpeg），修改後重跑即可。
