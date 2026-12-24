# 《奪運》Luckfall 遊戲設計與技術架構基準

> 文件版本：v0.1.1（2026-12-24：英文名稱與內部代號定為 Luckfall）  
> 整理日期：2026-09-10  
> 文件用途：作為《奪運》後續 Game Design、Prototype、多人網路、後端與部署開發的共同基準。  
> 原則：**已定案、技術決策、候選方向、未定案事項分開記錄，不把討論中的提案當成既定需求。**

---

## 1. 專案摘要

《奪運》是一款 **2D 橫版、4–8 人、8 分鐘限時、全員各自為戰（FFA）的即時多人競技遊戲**。

玩法的外層參考「炸彈人式」空間控制與爆炸博弈，但遊戲真正的勝負核心不是擊殺，而是 **爭奪「氣運」**。

玩家在場上利用中式風格的爆炸／術法道具攻擊與干擾其他玩家。玩家被炸中時不會死亡，而是掉落自己當前持有氣運的 30%，並進入短暫僵直。掉出的氣運會成為所有附近玩家可爭奪的資源，因此一個成功的爆炸事件會直接造成局部資產重新分配。

同時，場上還會週期性自然生成新的氣運，讓玩家除了掠奪其他玩家之外，也能透過跑圖、預判與區域控制獲取資源。

整場以 **即時氣運排行榜** 呈現局勢；8 分鐘結束時，以最終持有氣運作為目前預定的核心勝負依據。

一句話定位：

> **一款沒有死亡、以氣運掠奪與局勢翻盤為核心的中式 2D 多人亂鬥遊戲。**

---

# 2. 已定案的遊戲規格

以下內容視為目前《奪運》的正式基準，不應在實作中自行更改。

## 2.1 基本類型

| 項目 | 已定案內容 |
|---|---|
| 中文名稱 | 奪運 |
| 英文名稱 | Luckfall |
| 內部代號 | `luckfall`（取代 `duoyun`） |
| 遊戲類型 | 2D 橫版即時多人競技 |
| 核心戰鬥原型 | 炸彈人式爆炸／空間控制 |
| 題材 | 中式風格 |
| 每場人數 | 4–8 人 |
| 對戰模式 | Free For All，各自為戰 |
| 單局時間 | 8 分鐘 |
| 核心資源 | 氣運 |
| 排名呈現 | 即時排行榜 |
| 死亡機制 | **沒有死亡** |
| 重生機制 | **沒有重生** |

## 2.2 「炸彈」的題材處理

傳統炸彈人的 Bomb 不直接以現代炸彈形象出現。

《奪運》會使用 **中式風格的爆炸、術法、器物或其他符合世界觀的道具**取代傳統炸彈。

目前只確定「中式替換」這個設計方向；具體道具名稱、爆炸規則、外觀與職業關聯尚未定案。

曾討論過但**僅屬候選概念**的例子包括：

- 爆竹
- 火藥罐
- 符籙／雷符
- 丹爐
- 酒罈
- 銅錢陣

這些不能視為正式道具清單。

---

# 3. 核心勝負資源：氣運

## 3.1 氣運是整場遊戲的主要競爭資產

玩家最重要的狀態不是 HP、Kill Count 或 Lives，而是：

```text
Luck / 氣運
```

遊戲的核心行為不是「殺死對方」，而是：

```text
讓對手失去氣運
        ↓
製造可被所有人爭奪的資源
        ↓
自己或第三方取得氣運
        ↓
即時排行榜發生變化
```

因此《奪運》的攻擊本質上是 **資產轉移工具**。

## 3.2 被炸中的正式規則

玩家遭到有效爆炸／攻擊命中時：

```text
目前持有氣運
    ↓
掉落 30%
    ↓
氣運散落至附近
    ↓
所有玩家均可撿取
```

同時，被炸玩家會進入一定時間的：

```text
僵直（Hit Stun）
```

僵直期間，被炸玩家無法立即搶回剛掉出的氣運。

僵直解除後，原持有人可以重新加入爭奪。

### 例

玩家 A：

```text
1000 氣運
```

被炸後：

```text
掉落 = 1000 × 30% = 300
剩餘 = 700
```

如果之後又被炸一次：

```text
掉落 = 700 × 30% = 210
剩餘 = 490
```

這表示懲罰是依照「當前資產」按比例發生，而不是固定扣除值。

## 3.3 這個設計帶來的局勢特性

30% 比例掉落會自然形成：

### 高排名玩家具有更大的受擊風險

第一名持有的氣運越多，被炸時掉落的絕對數量越大。

因此即時排行榜本身也相當於向其他玩家揭露：

> 「現在攻擊誰最有價值。」

這形成天然的 Anti-Snowball 壓力。

### 不會因連續受擊直接清零

每次以「當前氣運的 30%」計算，所以連續受擊的損失會逐次降低。

它比固定大量扣除更能避免完全失去翻盤機會。

### 爆炸事件會產生局部爭奪熱點

成功炸中高氣運玩家後，場上不是單純播放一個扣分數字，而是產生可被其他玩家實際撿取的資源。

預期形成：

```text
高氣運玩家被炸
      ↓
大量氣運掉落
      ↓
周邊玩家靠近
      ↓
多名玩家進入同一區域
      ↓
新的爆炸 / 技能 / 控場
      ↓
再次掉落氣運
      ↓
排行榜快速洗牌
```

這應該成為《奪運》的主要高潮場面之一。

---

# 4. 場上自然氣運生成

氣運不是封閉總量。

除了從玩家身上掠奪外，系統會在場上不定時產生新的氣運。

目前已定案：

| 項目 | 規則 |
|---|---|
| 生成頻率 | 不定時 |
| 每分鐘上限 | 最多 2 次 |
| 每次生成量 | 約 10–15 個氣運 |

這提供第二條主要資源取得路線：

```text
PvP 掠奪
+
地圖資源爭奪
```

因此玩家不需要只靠攻擊其他玩家才能成長。

遊戲行為會形成至少三種相互交錯的循環：

```text
找氣運
  ↓
搶氣運
  ↓
搶其他玩家持有的氣運
```

## 4.1 Server 規則

自然生成必須由權威伺服器決定，包括：

- 生成時間
- 生成位置
- 生成數量
- 隨機種子或隨機結果
- 哪個玩家成功撿取

Client 不應提前知道完整生成結果。

這也能為某些情報型職業保留設計空間。

---

# 5. 沒有死亡的 PvP 設計

《奪運》**明確沒有死亡機制**。

玩家被攻擊後不會：

- 死亡
- 離場
- 等待 Respawn
- 損失一條 Life

受擊的主要代價是：

1. 掉落當前氣運 30%。
2. 短暫僵直。
3. 因僵直失去第一時間回收氣運的能力。

因此本作的 PvP 應被理解為：

> **Non-lethal Resource PvP / 無死亡資源掠奪型 PvP。**

這項決策非常重要，後續不應自行引入血條、死亡數、復活點等傳統 Deathmatch 系統，除非重新做正式設計決策。

## 5.1 設計目的

這個模型有幾個預期效果：

- 玩家完整參與整個 8 分鐘對局。
- 避免連續死亡造成長時間失去操作權。
- 對休閒多人亂鬥較友好。
- 戰鬥目的與「氣運」主題一致。
- 排名可以在整局中持續波動。
- 被圍攻的第一名仍然能繼續參與並嘗試翻盤。

---

# 6. 核心 Gameplay Loop

目前可以將《奪運》的核心循環定義為：

```text
移動 / 觀察局勢
      ↓
尋找自然生成氣運 or 尋找高價值玩家
      ↓
使用中式爆炸道具 / 職業能力
      ↓
控制空間、封路、逼走位
      ↓
命中玩家
      ↓
對方掉落 30% 氣運 + 僵直
      ↓
搶奪散落氣運
      ↓
排行榜更新
      ↓
重新判斷下一個目標
```

8 分鐘內持續重複。

## 6.1 遊戲的真正核心不是 Damage

目前不應把系統重心設計成：

```text
Attack Power
Defense
HP
DPS
Healing
```

更適合的設計維度是：

```text
空間控制
爆炸時機
氣運保護
氣運掠奪
移動與逃脫
情報
地圖控制
資源預測
干擾
反制
```

---

# 7. 即時排行榜

所有玩家都能看到當前氣運排名。

排行榜不是純 UI，而是 Gameplay Information。

它會影響玩家決策：

```text
誰是第一名？
誰最值得攻擊？
誰剛掉大量氣運？
自己該守成還是追分？
剩餘時間是否需要冒險？
```

因此排行榜應被視為核心戰鬥系統之一。

## 7.1 尚未定案

以下需後續決定：

- 排行榜是否精確顯示所有人的氣運數值。
- 是否只顯示排名、不顯示精確數量。
- 是否顯示玩家所在方向／位置。
- 最後 1 分鐘是否增加特殊 UI／音效壓力。
- 同分如何判定。
- 8 分鐘結束瞬間地面未撿取氣運如何處理。

---

# 8. 職業系統

玩家存在特殊職業系統。

目前已確認存在／考慮中的職業名稱包括：

- 符師
- 陣師
- 算命師
- 凡人
- 以及後續其他職業

**目前只確認職業系統與上述名稱存在，具體技能組尚未正式定案。**

## 8.1 建議的職業設計原則

職業最好不要退化成傳統 RPG：

```text
符師 = 傷害 +20%
陣師 = 防禦 +20%
```

因為《奪運》的核心並不是 HP 傷害。

更適合讓不同職業改變玩家操作「氣運與空間」的方式。

### 符師 — 候選定位

可能偏：

- 主動干擾
- 爆炸變體
- 延遲爆炸
- 遙控觸發
- 連鎖
- 封路

### 陣師 — 候選定位

可能偏：

- 區域控制
- 陣法
- 減速
- 限制某區行為
- 吸附／影響氣運
- 改變區域爆炸規則

### 算命師 — 候選定位

可能偏：

- 情報
- 預知
- 氣運規則
- 提前感知下一波自然氣運生成的大概區域
- 感知高氣運目標

例如 Server 已知下一波氣運生成資訊，但只對算命師提前透露部分情報。

### 凡人 — 候選定位

不建議單純做成「沒有技能的新手角色」。

可以考慮讓凡人沒有玄術機制，但擁有更穩定的基礎性能，例如移動、操作容錯或道具效率。

以上均屬設計候選，**不得直接視為已確認技能規格。**

---

# 9. 美術與題材方向

## 已確認

- 中式風格。
- Bomb 題材會被中式道具／術法取代。
- 核心資源名稱為「氣運」。
- 職業命名走符師、陣師、算命師、凡人這類中式／玄學語彙。

## 待設計

目前尚未定案：

- 朝代或歷史背景。
- 武俠 / 仙俠 / 民俗 / 志怪 / 戲曲 / 市井等具體視覺路線。
- 角色比例與美術風格。
- 地圖主題。
- 氣運視覺形態。
- UI 書法／印章／紙張／銅錢等視覺語言。
- 是否偏歡樂卡通或偏沉浸中國奇幻。

因此後續美術不能自行將「中式」等同於某一特定朝代或仙俠風。

---

# 10. 明確排除的舊資訊

## Gardens 與《奪運》沒有任何關聯

曾經錯誤把《奪運》與名為 Gardens / The Gardens 的桌遊產生關聯。

這已被明確否定。

後續所有設計、文件、架構與玩法討論均應遵守：

> **不要使用 Gardens 作為《奪運》的玩法來源、靈感、比較對象或既有設計資訊。**

---

# 11. 多人網路設計總原則

《奪運》是即時 PvP，因此目前技術方向應採：

> **Server Authoritative / 權威伺服器。**

Client 只提交玩家意圖，不能決定最終遊戲結果。

## 11.1 Client 可以提交

例如：

```text
move_left
move_right
jump / movement intent（若最終玩法存在）
place_item
skill_1
skill_2
```

具體 Input Protocol 待實作時確定。

## 11.2 Client 不可以自行宣告

Client 不應直接告訴 Server：

```text
我現在的位置就是 (x, y)
我成功撿到 50 氣運
我炸到玩家 B
玩家 B 必須掉 300 氣運
我的技能成功命中
```

這些必須由 Server 驗證／計算。

## 11.3 Server 必須掌握

- 玩家權威位置／狀態。
- 爆炸道具狀態。
- 爆炸範圍與命中判定。
- 僵直。
- 氣運持有量。
- 30% 掉落計算。
- 地上氣運 Entity。
- 氣運撿取歸屬。
- 自然氣運生成。
- 職業技能狀態。
- Cooldown。
- 即時排行榜。
- 比賽計時。
- 最終結算。

核心原則：

> **氣運必須是 Server State。**

---

# 12. 技術架構決策

目前最推薦的正式方向為：

```text
Godot Client
+
Nakama
+
Godot Dedicated Server (Headless)
+
PostgreSQL（由 Nakama 使用）
```

其中責任必須拆開。

## 12.1 架構圖

```mermaid
flowchart TD
    C1[Godot Client]
    C2[Godot Client]
    C3[Godot Client]
    C4[Godot Client]

    N[Nakama\nAuth / Profile / Matchmaking / Lobby / Leaderboard]
    DB[(PostgreSQL)]
    GS[Godot Dedicated Server\nAuthoritative Match Simulation]

    C1 <-->|帳號 / Lobby / 配對| N
    C2 <-->|帳號 / Lobby / 配對| N
    C3 <-->|帳號 / Lobby / 配對| N
    C4 <-->|帳號 / Lobby / 配對| N

    N <--> DB

    N -->|Match allocation / handoff| GS

    C1 <-->|Realtime gameplay| GS
    C2 <-->|Realtime gameplay| GS
    C3 <-->|Realtime gameplay| GS
    C4 <-->|Realtime gameplay| GS

    GS -->|Match result| N
```

---

# 13. Godot Client 職責

Client 主要負責：

- Render。
- UI。
- Input。
- Camera。
- Animation。
- Audio。
- VFX。
- 本地輸入回饋。
- Client Prediction（如有需要）。
- Remote player interpolation。
- 顯示 Server 同步的 Match State。

Client 不掌握：

- 氣運真實數值。
- 命中最終判定。
- 技能合法性。
- Cooldown 最終判定。
- 掉落最終結果。
- 撿取歸屬。

---

# 14. Godot Dedicated Server 職責

Godot Dedicated Server 是遊戲對局模擬層。

它不是另外一個付費產品，而是將 Godot Project 匯出成專用 Server Build，在 Linux 以 Headless 方式執行。

Godot 4 官方支援 Dedicated Server Export 與 `--headless` 執行，並可剝離不需要的視覺資源。

Godot Server 負責：

```text
8 分鐘內「到底發生了什麼」
```

包含：

- 4–8 玩家連線。
- 玩家移動模擬。
- 地圖碰撞。
- 爆炸道具。
- 爆炸命中。
- 僵直。
- 30% 氣運掉落。
- 氣運 Entity 生成／散落。
- 氣運撿取。
- 自然氣運 Spawn。
- 職業能力。
- Cooldown。
- Match Timer。
- 即時排行榜。
- Match Result。

## 14.1 為什麼 Gameplay Simulation 留在 Godot

如果把 Gameplay 全部改寫成 Nakama Go Runtime，會逐漸形成：

```text
Godot Client 有一套規則
Go Server 又有另一套規則
```

隨著符師、陣師、爆炸、碰撞、Buff / Debuff、特殊地形增加，Server 會越來越像另一套遊戲引擎。

Godot Headless 的優勢是 Client / Server 能共享較多 Gameplay Model、Resource、Collision 與資料結構，同時由 Server 保留權威。

---

# 15. Nakama 職責

Nakama 定位為：

> **Game Backend / Control Plane，而不是主要 Gameplay Simulation Engine。**

適合負責：

- Authentication。
- Session。
- Player Profile。
- Matchmaking。
- Lobby。
- Party。
- Friend / Social（若後續需要）。
- Leaderboard。
- Persistent Storage。
- Match History。
- Rating / MMR。
- Season。
- Daily Mission / Reward 等 Meta Game。
- Dedicated Server allocation / handoff 的協調。
- Game Server 回報 Match Result。

## 15.1 不建議 Nakama 負責的核心部分

目前不建議把以下邏輯長期放在 Nakama MatchLoop：

- 精細角色移動。
- Godot 地圖碰撞。
- 爆炸空間模擬。
- 所有職業技能碰撞。
- 高度依賴 Godot Scene / Physics 的 Gameplay。

技術上 Nakama authoritative match 可以做，但會增加 Gameplay Logic 雙份維護與 engine mismatch 風險。

---

# 16. Nakama 為什麼適合《奪運》

與一般 Supabase-only backend 相比，Nakama 原生就是為遊戲後端設計。

它提供與本作高度相關的能力：

- Auth。
- Matchmaking。
- Match / Lobby。
- Leaderboard。
- Realtime socket。
- Storage。
- Server Runtime。
- Social features。

因此如果採 Nakama，沒有必要再因為熟悉 Supabase 而讓 Supabase 同時承擔大量重疊的遊戲 backend 職責。

目前建議：

> **《奪運》的主要遊戲後端直接以 Nakama + PostgreSQL 為核心，Supabase 不列入初始必要依賴。**

未來若有獨立營運後台、分析服務或其他已有 Supabase 生態需要，再另外評估整合。

---

# 17. Nakama 風險評估（2026-09-10）

## 17.1 Server 活躍度：低風險

重新查證後，Nakama Server 2026 年仍持續發布版本。

截至本文件整理時，最新確認版本：

```text
Nakama 3.40.0
2026-07-13
```

2026 年可確認 release 包括：

```text
3.36.0
3.37.0
3.38.0
3.39.0
3.40.0
```

因此目前沒有「專案已死／接近停止維護」跡象。

## 17.2 Nakama Godot SDK：中度風險

`heroiclabs/nakama-godot` 確認支援 Godot 4，但正式 CHANGELOG 最新版本仍為：

```text
nakama-godot 3.4.0
2024-03-19
```

也就是：

> Nakama Server 本體很活躍，但專用 Godot SDK 的 release 節奏慢很多。

這是目前 Nakama + Godot 組合最大的技術風險點之一。

## 17.3 SDK 風險處理策略

若 Client 使用 Godot C#，優先評估：

```text
Godot C#
+
Nakama .NET SDK
```

而不是強依賴 GDScript 專用 `nakama-godot` SDK。

這可以降低單一 Godot SDK 維護停滯對整個專案的影響。

正式採用前必須做 Compatibility Spike，至少測：

- Auth。
- Session restore。
- Socket connect。
- Disconnect / reconnect。
- Matchmaking。
- Match join。
- Message send / receive。
- 大量連續 state message。
- Windows build。
- 最終目標平台 build。
- 長時間連線 memory usage。

## 17.4 安全性風險

Nakama 過去有公開 CVE，包括 2022 年：

- CVE-2022-2306：舊 Session Token 使用問題。
- CVE-2022-2321：Console 登入暴力嘗試限制不足。

公開漏洞資料顯示受影響版本最高到 3.12.0，3.13.0 起已修正。

目前規劃版本遠高於該範圍。

但自架時仍應遵守：

```text
Nakama Console
    ↓
不要裸露公開 Internet
```

部署最低要求：

- 修改預設 Server / Console Key。
- 修改 Console 管理密碼。
- TLS。
- Console 使用 VPN / IP Allowlist / Reverse Proxy Access Control。
- PostgreSQL 不直接開放 public Internet。
- Secrets 不寫進 Git。
- 定期更新 Nakama patch / minor release。
- Docker image 固定明確版本，不使用不受控的 `latest` 作為 Production 策略。

## 17.5 Vendor Lock-in

Nakama 提供大量遊戲功能，因此使用越深，Storage Schema、RPC、Matchmaking、Leaderboard 等越依賴 Nakama API。

風險可接受，但需要：

- Gameplay Simulation 不綁死 Nakama。
- 核心 Match Logic 留在 Godot Server。
- Persistent domain model 與 Nakama API 做清楚邊界。

這樣即使多年後更換 backend，也不需要重寫《奪運》的核心遊戲模擬。

---

# 18. Realtime Gameplay Protocol

目前推薦 Godot Client ↔ Godot Dedicated Server 使用：

> **ENet / UDP + Godot Multiplayer API**

而不是把 Gameplay State 每幀經由一般 REST 或資料庫同步。

建議分類：

| 資料 | 建議傳輸策略 |
|---|---|
| 玩家移動 Input | Unreliable Ordered |
| Position Snapshot | Unreliable Ordered |
| 放置爆炸道具 | Reliable |
| 使用技能 | Reliable |
| Match Start | Reliable |
| Match End | Reliable |
| 氣運 Spawn / Despawn | Reliable 或可重建 Event |
| 排行榜 | Reliable / Periodic Snapshot |
| 被炸結果 | Server Authority |
| 撿取結果 | Server Authority |

原則：

> 可以被下一個狀態覆蓋的高頻資訊，不需要每包必達；會改變遊戲規則或資產的事件，必須可靠處理。

---

# 19. Server Tick 與 Client Render

目前建議初始值：

```text
Server Simulation Tick：30 Hz
```

理由：

- 2D。
- 4–8 人。
- 非 FPS hitscan。
- 主要互動是移動、區域爆炸、資源撿取。
- 先避免不必要的 60/120Hz Server 成本。

Client Render 可以保持：

```text
60 / 120 / 144 FPS
```

並透過：

- Local Prediction。
- Remote Interpolation。
- Snapshot interpolation。
- 必要時 reconciliation。

來平滑 30Hz 權威狀態。

**30Hz 是目前的初始技術決策，不是不可改的永久規格。**

應透過實際網路測試決定是否需要 20 / 30 / 60Hz。

---

# 20. Persistent Data 與 Match State 分離

## Match State

8 分鐘內的高頻狀態應完全存在 Game Server RAM：

```text
MatchState
├── match_id
├── remaining_time
├── players
├── player_luck
├── player_status
├── cooldowns
├── explosives
├── luck_entities
├── profession_state
└── ranking
```

不要把每個 Position、Bomb、Luck Pickup 寫進 PostgreSQL / Supabase。

## Persistent Data

Match 完成後才寫入持久化 Backend，例如：

```text
match_history
player_match_stats
rating
mmr
xp
rewards
season_progress
```

資料庫只需要保存有長期價值的結果，而不是每一個 Simulation Tick。

---

# 21. 現有 VPS 與部署決策

目前已有：

```text
4 vCPU
6 GB RAM
VPS
```

對開發期與初期部署而言，沒有必要立即額外購買 Game Hosting。

第一階段可以將以下全部部署在同一台機器：

```text
Linux VPS 4C / 6G
│
├── Docker / Docker Compose
│
├── PostgreSQL
│
├── Nakama
│
└── Godot Dedicated Server Instance(s)
```

## 21.1 不應現在拍腦袋承諾 CCU

真正的限制不會只來自 Nakama。

主要 Capacity 取決於：

- Godot Server 每個 Match 的 CPU。
- Physics / Collision 複雜度。
- 每秒 RPC / packet 數。
- Snapshot 大小。
- Server Tick。
- 玩家數。
- 職業技能複雜度。
- Memory per match。
- Network bandwidth。

所以現階段不應宣稱「4C6G 一定可跑 X 百玩家」。

比較合理的第一階段壓測目標：

```text
10 Match × 8 Players ≈ 80 CCU
```

若穩定，再逐步測：

```text
20 Match = 160 CCU
30 Match = 240 CCU
50 Match = 400 CCU
```

觀察：

- CPU。
- RAM。
- Network。
- Simulation tick drift。
- Packet loss。
- p95 / p99 latency。
- Process crash / memory leak。

再決定 Capacity。

---

# 22. 未來 Scaling 路線

初期：

```text
VPS A
├── Nakama
├── PostgreSQL
└── Godot Match Servers
```

有實際流量後可拆成：

```text
VPS A
Nakama + PostgreSQL

VPS B
Godot Match Server Pool

VPS C
Godot Match Server Pool

VPS D
Godot Match Server Pool
```

Nakama 負責 Control Plane / Matchmaking，Game Server Pool 負責 Simulation。

不要在沒有 CCU 壓力以前提前引入 Kubernetes 等重型調度系統。

---

# 23. Matchmaking → Dedicated Server Handoff

這是後端架構中尚未完成設計、但必須優先解決的核心技術問題。

目標流程：

```text
Player Queue
     ↓
Nakama Matchmaking
     ↓
找到 4–8 玩家
     ↓
取得 / 啟動 Godot Dedicated Server Instance
     ↓
建立 Match ID + Session Credential
     ↓
把 IP / Port / Token 交給玩家
     ↓
Clients 連入 Game Server
     ↓
Server 驗證玩家身份
     ↓
8 分鐘 Match
     ↓
Match Result
     ↓
Nakama Persistent Backend
     ↓
回收 / 重用 Game Server
```

## 必須設計的問題

- 一個 Godot process 對應一場 Match，還是一個 process 多房間。
- Server process 怎麼啟動。
- Port pool 怎麼配置。
- Match server readiness check。
- 玩家 Authentication token 怎麼由 Nakama → Game Server 驗證。
- 玩家斷線重連。
- Server crash。
- Match timeout。
- 比賽結束 process teardown / reuse。
- 惡意 Client 偽造 Match ID。
- Dedicated Server 是否允許直接 Public Internet 連線。

這是 Prototype 後最重要的 Backend Spike 之一。

---

# 24. 建議的專案分層

若使用 Godot C#，推薦概念結構：

```text
Luckfall/
│
├── client/
│   ├── Presentation/
│   ├── UI/
│   ├── Input/
│   ├── Audio/
│   ├── VFX/
│   └── Networking/
│
├── shared/
│   ├── Gameplay/
│   ├── Rules/
│   ├── Definitions/
│   ├── Profession/
│   ├── Luck/
│   └── Protocol/
│
├── server/
│   ├── Match/
│   ├── Authority/
│   ├── Spawning/
│   ├── Validation/
│   └── Networking/
│
└── backend/
    ├── NakamaRuntime/
    ├── Matchmaking/
    ├── Rating/
    └── MetaGame/
```

重點不是實際 folder 名稱，而是：

> **把可共享的 deterministic / gameplay rules 與純 Client Presentation 分開。**

Server 不應依賴動畫、音效、UI 等 Presentation code。

---

# 25. MVP / Vertical Slice 實作順序

後續開發不應先從帳號系統、美術或大量職業開始。

最大風險是：

> 「多人移動 + 爆炸 + 氣運搶奪在真實延遲下到底好不好玩？」

因此推薦以下順序。

## Phase 0 — Offline Combat Sandbox

先完成單機：

- 2D 橫版移動。
- 一張灰盒地圖。
- 1 種爆炸道具。
- 爆炸範圍。
- 被炸僵直。
- 氣運值。
- 被炸掉 30%。
- 地上氣運 Entity。
- 玩家撿取。
- 8 分鐘 Timer。
- 排行榜 UI。

不做職業平衡。

## Phase 1 — Godot Dedicated Multiplayer Prototype

目標：

```text
4 個 Client
     ↓
同一個 Godot Headless Server
```

驗證：

- Server Authority。
- Player movement sync。
- 爆炸判定。
- 30% 掉落。
- 多人搶同一個氣運的 race condition。
- 僵直同步。
- 排行榜同步。

## Phase 2 — 網路品質

加入：

- Prediction。
- Interpolation。
- Reconciliation（需要時）。
- 50ms / 100ms / 150ms 模擬延遲。
- Packet loss。
- Disconnect / reconnect。

確認核心玩法仍然成立。

## Phase 3 — Nakama Integration

加入：

- Auth。
- Profile。
- Matchmaking。
- Match result。
- Persistent leaderboard / history。

## Phase 4 — Dedicated Server Allocation

完成：

```text
Nakama Queue
→ Allocate Godot Server
→ Client Handoff
→ Match
→ Result
→ Cleanup
```

## Phase 5 — 第一批職業

核心多人玩法穩定後再實作：

- 符師。
- 陣師。
- 算命師。
- 凡人。

技能設計必須圍繞《奪運》的核心資源與空間博弈，而非傳統 RPG 傷害數值。

## Phase 6 — Content / Polish

再處理：

- 多地圖。
- 更多職業。
- 更多道具。
- 美術。
- 音效。
- Season / Meta progression。
- Cosmetics。
- Social。

---

# 26. Prototype 驗收條件

第一個真正有意義的 Multiplayer Vertical Slice 應至少做到：

```text
4 名真人玩家
        ↓
連線進同一場 Match
        ↓
可正常移動
        ↓
可放置 1 種爆炸道具
        ↓
可炸中其他玩家
        ↓
被炸玩家掉 30% 氣運
        ↓
僵直期間無法立刻搶回
        ↓
所有人可競爭掉落氣運
        ↓
自然氣運會 Spawn
        ↓
排行榜即時更新
        ↓
8 分鐘正常結算
```

達成以前，不應大量投入：

- 職業數量。
- 長期養成。
- 商店。
- Skin。
- 複雜 Backend Admin。

---

# 27. 必須特別測試的 Race Condition

因為本作核心是「搶資源」，伺服器一致性非常重要。

至少測：

## 多人同時撿同一個氣運

Server 必須只允許一個 Winner。

```text
LuckEntity #123
claimed = false
```

第一個通過 Server 判定的 pickup：

```text
claimed = true
owner = Player B
```

後續 Client request 必須失敗。

## 同 Tick 多個爆炸命中

必須定義：

- 是否可同時觸發多次 30%？
- 同 Tick 的處理順序。
- 僵直是否疊加。
- 掉落如何生成。

這目前是重要未定案規則。

## 被炸與撿氣運同時發生

必須由 Server Tick ordering 決定，不可由 Client packet arrival 隨意決定結果。

## Match End 同 Tick

8:00 結算瞬間：

- 新氣運是否還能撿。
- 正在飛散的氣運是否計入。
- 最後一個爆炸是否生效。

必須建立明確 deterministic ordering。

---

# 28. Anti-Cheat 原則

Server Authority 是第一層，不等於完整 Anti-Cheat。

## Server 應驗證

- 移動速度上限。
- Input rate。
- 技能 Cooldown。
- 道具數量。
- 道具放置位置合法性。
- 玩家是否在可撿取距離。
- 玩家是否處於僵直。
- Match state 是否允許該行為。

Client 不應有可以直接提交「氣運增加」的 RPC。

正確應是：

```text
Client：我嘗試撿 LuckEntity #123
Server：驗證距離 + Entity 狀態 + 玩家狀態
Server：成功後修改 authoritative luck value
```

而不是：

```text
Client：我的 luck += 10
```

---

# 29. 目前沒有必要解決的問題

在 Prototype 之前，以下不是主要風險：

- 超大規模 Kubernetes cluster。
- 全球多 Region matchmaking。
- 1000+ CCU scaling。
- 複雜微服務拆分。
- Kafka / Event Bus。
- 大型 Data Warehouse。
- 多資料庫架構。

現階段優先順序應是：

```text
Gameplay > Multiplayer Feel > Authority Correctness > Matchmaking > Scale
```

---

# 30. 目前尚未定案的核心 Gameplay 問題

以下問題需要後續逐項做 Design Decision。

## 30.1 基礎操作

- 是否可以跳躍。
- 是否有平台穿越。
- 是否有衝刺。
- 是否有無敵幀。
- 受擊 Knockback。
- 僵直時間。
- 地圖是固定格子制還是自由移動。

## 30.2 爆炸道具

- 一次可以放幾個。
- Cooldown。
- 爆炸延遲。
- 爆炸形狀。
- 爆炸是否可穿牆。
- 是否連鎖。
- 是否會炸到自己。
- 是否有 friendly fire（FFA 下其實是 self-hit / source rules）。

## 30.3 氣運掉落

30% 已定案，但以下未定：

- 30% 的 rounding 規則。
- 掉落拆成幾個 Entity。
- 每個 Entity 價值是否相同。
- 散落半徑。
- 掉落是否帶初速度。
- 是否有 pickup delay。
- 掉落多久消失。
- 是否存在最大地面 Entity 數。

## 30.4 自然氣運

- 具體 Spawn interval random range。
- 10–15 是 Entity 數還是氣運 Value 數。
- Spawn 是否集中一區還是散布。
- 是否預警。
- 是否有高價值氣運。
- 生成點是否可預測。

## 30.5 排名與結算

- 勝者判定。
- 同分 tie-breaker。
- 最後 30 / 60 秒規則是否改變。
- 是否有 overtime。
- 中途離線如何排名。

## 30.6 職業

- 每職業主動技能數。
- 被動技能數。
- 是否有 Universal Bomb / Profession-specific Bomb。
- 職業是否在 Match 前選。
- 是否重複職業。
- 職業 Counter 關係。

---

# 31. 第一批需要建立的 Design Documents

在本文件之後，建議逐步建立：

```text
docs/
├── 00_game_vision.md
├── 01_core_rules.md
├── 02_luck_system.md
├── 03_combat_and_explosion.md
├── 04_professions.md
├── 05_map_design.md
├── 06_network_protocol.md
├── 07_server_authority.md
├── 08_matchmaking_and_session.md
├── 09_backend_schema.md
├── 10_balance.md
└── adr/
    ├── ADR-001-server-authoritative.md
    ├── ADR-002-nakama.md
    ├── ADR-003-godot-dedicated-server.md
    └── ADR-004-30hz-server-tick.md
```

這份 v0.1 可視為上述文件的 Source of Truth 起點。

---

# 32. ADR 摘要

## ADR-001：採 Server Authoritative

**Status：Accepted**

原因：

- 氣運具有競技價值。
- PvP 爆炸命中必須一致。
- Pickup 存在 Race Condition。
- 排行榜不可相信 Client。
- 避免最基本的修改封包作弊。

## ADR-002：Nakama 作 Game Backend 候選基準

**Status：Recommended / Pending Spike**

負責：

- Auth。
- Matchmaking。
- Lobby。
- Persistent Leaderboard。
- Profile。
- Match result。

採用前需完成 Godot/.NET SDK compatibility spike。

## ADR-003：Gameplay Simulation 使用 Godot Dedicated Server

**Status：Recommended / Pending Prototype Validation**

原因：

- 共用 Gameplay model。
- 避免 Go 重寫一套碰撞與技能規則。
- Godot 4 有官方 Headless / Dedicated Server 支援。
- 本作是 2D、4–8 人，適合以專用 Match Server 處理。

## ADR-004：初始 Server Tick 30Hz

**Status：Provisional**

以真實延遲與壓測結果決定最終值。

## ADR-005：不使用死亡／重生

**Status：Accepted**

受擊透過氣運掉落 + 僵直表現成本。

## ADR-006：氣運被炸掉落當前值 30%

**Status：Accepted**

## ADR-007：英文名稱與內部代號採用 Luckfall

**Status：Accepted**（商標、網域、商店站內撞名尚未查證）

中文名稱維持《奪運》，內部代號由 `duoyun` 改為 `luckfall`。

---

# 33. 當前最推薦的開發技術線

如果現在直接開始實作，推薦：

```text
Engine
  Godot 4.x

Language
  C#（若採 Nakama .NET SDK 路線）

Client
  Godot

Gameplay Server
  Godot Dedicated Server / Headless

Realtime Transport
  ENet / UDP

Game Backend
  Nakama OSS

Backend DB
  PostgreSQL

Deployment
  Linux + Docker

Initial Hardware
  現有 4 vCPU / 6 GB RAM VPS
```

Nakama Runtime 若需要客製 Backend Logic，可使用 Go。

因此語言責任可以形成：

```text
C# / Godot
    ↓
Gameplay + Client + Dedicated Simulation

Go / Nakama Runtime
    ↓
Matchmaking custom rules + Meta backend logic
```

---

# 34. 下一步開發順序（目前建議）

立即開始時：

1. 建立 Godot Project 與 `client/shared/server` 基礎分層。
2. 做灰盒橫版場景與玩家移動。
3. 完成最小爆炸道具。
4. 實作 Luck Component / Luck Entity。
5. 實作被炸 → 30% 掉落 → 僵直 → 撿取。
6. 實作自然氣運 Spawn Manager。
7. 實作 8 分鐘 Timer + 即時排行榜。
8. Export Godot Dedicated Server。
9. 讓 2 個 Client 連線，再擴到 4 個。
10. 驗證 Authority 與 Race Condition。
11. 做延遲模擬。
12. 再接 Nakama Auth / Matchmaking。
13. 最後才接 Dedicated Server allocation。
14. 核心穩定後開始職業系統。

這能把最大技術風險最早暴露。

---

# 35. 本文件的使用原則

後續開發如果新討論與本文件衝突：

1. 明確確認是否是新 Design Decision。
2. 若是，修改本文件對應規格。
3. 更新版本號與 Decision Status。
4. 不要讓聊天中的臨時提議默默覆蓋正式規格。

推薦版本演進：

```text
v0.1 目前對話整理
v0.1.1 英文名稱與內部代號定為 Luckfall
v0.2 核心操作與爆炸規則
v0.3 職業第一版
v0.4 Multiplayer Protocol
v0.5 Backend / Matchmaking
v1.0 Prototype 規格凍結
```

---

# 36. 外部技術查證紀錄

查證日期：2026-09-10。

主要官方／漏洞資料來源：

- Godot Engine 官方文件：**Exporting for dedicated servers**。
- Heroic Labs / Nakama GitHub：`nakama` CHANGELOG / Releases。
- Heroic Labs / Nakama Godot GitHub：`nakama-godot` CHANGELOG。
- OSV / GitHub Advisory Database：CVE-2022-2306、CVE-2022-2321。

截至查證時：

- Nakama Server 最新確認 Release：**3.40.0（2026-07-13）**。
- `nakama-godot` 最新正式 CHANGELOG Release：**3.4.0（2024-03-19）**。
- Godot 4 官方持續提供 Dedicated Server / Headless export 文件與支援。
- 上述兩個 Nakama 歷史安全問題影響至 3.12.0，已在後續版本修復。

---

# 37. 最終基準摘要

目前《奪運》應以以下內容作為最小不變核心：

```text
中文名《奪運》／英文名 Luckfall
2D 橫版
4–8 人
FFA
8 分鐘
中式風格
炸彈人式空間爆炸博弈
核心資源 = 氣運
沒有死亡
被炸 = 掉當前氣運 30% + 僵直
掉落氣運所有玩家都能搶
自然氣運每分鐘最多生成兩次
每次約 10–15 個
即時氣運排行榜
存在職業系統：符師 / 陣師 / 算命師 / 凡人 / ...
Server Authoritative
Godot Client
Godot Dedicated Server 做 Match Simulation
Nakama 做 Game Backend / Matchmaking / Persistent Services
PostgreSQL 持久化
現有 4C6G VPS 作第一階段部署與壓測環境
```

《奪運》的核心價值不是「能不能把別人殺掉」，而是：

> **你能不能用空間控制、爆炸時機、職業能力與局勢判斷，把別人的氣運變成一場所有人都想搶的資源事件，並在 8 分鐘結束前把最多氣運留在自己手上。**

這應該是後續所有玩法、職業、地圖、網路與平衡設計的共同判準。
