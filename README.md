# 奪運 Luckfall

沒有死亡、以氣運掠奪為核心的中式 2D 橫版亂鬥。4–8 人、8 分鐘、各自為戰：把別人炸得氣運四散，搶到最後的人贏。

目前進度：Phase 0，單機可玩（1 名玩家對電腦）。設計基準見 `奪運_Luckfall_遊戲設計與技術架構基準.md`，原型暫定的規則與數值見 [docs/01_core_rules.md](docs/01_core_rules.md)。

## 執行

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
| 拋爆竹 | W + J | 上 + X |

## 測試

```bash
dotnet test tests/Luckfall.Shared.Tests
```

自動對戰並截圖，方便檢查畫面：

```bash
godot --path . -- --demo --seed=5 --speed=60 --shots=/tmp/shots --shot-ticks=420,1500
```

## 結構

| 目錄 | 內容 |
|---|---|
| `shared/` | 規則、地圖、模擬、Bot。純 .NET，不依賴 Godot，Client 與 Server 共用 |
| `client/` | 畫面、介面、輸入。只讀 `MatchSnapshot`，不改規則 |
| `assets/` | 圖片與字型。角色圖每格 48x48，四列依序為待機、跑、跳、受擊 |
| `tests/` | 規則與完整 Bot 對局測試 |

字型為 [Fusion Pixel](https://github.com/TakWolf/fusion-pixel-font)，採 OFL 1.1 授權，授權文件在 `assets/fonts/`。美術素材以 PixelLab 產生。
