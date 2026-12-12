# Plain Craft Launcher Unbound Edition

[简体中文](README.md) | [English](README-EN.md) | **繁體中文**

<div align="center">

<img src="Plain Craft Launcher 2/Images/icon.ico" alt="Logo" width="80" height="80">

**基於 [PCL CE](https://github.com/PCL-Community/PCL-CE) 的改版啟動器**

解除功能限制 · 恢復完整主題 · 找回彩蛋 · 恢復聯機與便攜開服

[![Build](https://github.com/hans9999-star/PCL-Unbound/actions/workflows/build.yml/badge.svg)](https://github.com/hans9999-star/PCL-Unbound/actions/workflows/build.yml)
![GitHub Release](https://img.shields.io/github/v/release/hans9999-star/PCL-Unbound?label=release&style=flat-square)

</div>

---

## 這是什麼

這是一個基於 [PCL CE](https://github.com/PCL-Community/PCL-CE)（Minecraft 啟動器 Plain Craft Launcher 的社群版）二次開發的改版。

上游 PCL CE 出於維護與合規考量，移除了部分原版 PCL 的功能，並對某些功能做了區域限制。本專案把這些限制去掉，同時把原版的主題、彩蛋、聯機找回來，並在此基礎上補齊了上游沒有的伺服器相關能力。

**只做功能層面的還原與新增，不改變啟動器原有的核心能力。**

## 改動內容

### 解除功能限制

| 項目 | 說明 |
|---|---|
| 地區限制 | 移除基於國家/地區的功能封鎖，共 15 處呼叫點：Minecraft 下載、檔案補全、載入器安裝、整合包安裝、修復、重置 |
| 正版勸導 | 移除強制試玩模式，任何帳戶類型均可直接啟動；正版購買勸導僅在累計啟動 10000 次後彈出 |
| 離線檔案 | 移除「必須先登入正版才能建立其他檔案」的限制 |
| 單實例限制 | 允許多開啟動器 |

### 移除贊助相關

- 按啟動次數彈出的贊助勸導
- 設定頁的「藍色困境 / 取得官方快照版」面板
- 關於頁中面向 PCL CE 的贊助連結（原作者的贊助按鈕保留在首位）
- 更新後的社群版說明彈窗
- 主頁的 CE 說明卡片

### 恢復完整主題

| 項目 | 說明 |
|---|---|
| 主題數量 | 4 個 → 15 個，編號與原版 `UiLauncherTheme` 一致（0–14） |
| 選擇介面 | 還原為原版的 3×5 網格佈局，所有主題預設可選，不再需要解鎖 |
| 主題背景圖 | 從官方 PCL 提取 10 張 `Themes/{編號}.png`，按原版邏輯疊加到標題列（跳票紅帶 Mojang 圖示） |
| 多彩主題 | 滑稽彩、歐皇彩會隨時間循環變色 |
| 自訂配色 | 支援色相 / 飽和度 / 亮度三個滑桿調節 |

主題列表：

| 常規 | 隱藏 | 其餘 |
|---|---|---|
| 龍貓藍 | 玄素黑 | 秋儀金 |
| 甜檸青 | 滑稽彩 | 活躍橙 |
| 小草綠 | 鐵杆粉 | 跳票紅 |
| 菠蘿黃 | 神秘紫 | 極客藍 |
| 橡木棕 | 歐皇彩 | 自訂 |

> 龍貓藍的配色參數保持 CE 原值 `(色相 255, 明度 0, 色度 -0.2)` 不變。

### 個人化主題

在上游「一套色相/飽和度/亮度」的基礎上做了擴充：

- **亮色與暗色各有一套自訂值**，切換深淺色模式時各自生效（上游只有一套，亮暗混搭時語義是壞的）
- **自訂標題圖**：用自己的圖片替換主介面頂部標題圖，優先順序高於內建主題背景圖
- **自訂背景圖**：用自己的圖片作為主介面背景，失敗時自動回落到漸層或純色
- **主題檔案**：把「亮暗配色 + 標題圖 + 背景圖」儲存成一個主題，支援套用、刪除、匯出 zip、匯入 zip

主題檔案存放在 `PCL/Theme/{主題名}/`，內含 `theme.json` 與可選的圖片。圖片會被複製進主題目錄，因此匯出的主題在別人電腦上也能直接使用。

### 恢復「千萬別點」

百寶箱中的經典彩蛋，按官方 PCL 的反編譯原始碼 1:1 複刻：

- 從 8 種效果中隨機抽取，並有機率**繼續疊加**（`while` 循環，非單次判斷）
- 效果包括：眼瞎白、真·滑稽彩、介面鏡像翻轉、放大全螢幕、縮小、無限旋轉、無限平移繞屏、開啟影片
- 抽到眼瞎白時先彈癲癇警告，取消則隱藏按鈕
- 無論抽到什麼都會給出「PCL 作者不會受理……」的最後警告
- 結束後隱藏按鈕（與原版一致）

### 恢復聯機

上游移除了聯機功能，本專案按 PCL2 2.11.2 的介面還原：

- 頂層「聯機」標籤，包含「建立房間 / 加入房間 / 本地開服」三張卡片
- `LobbyService` 恢復自動啟動，EasyTier 以 `no-tun` 模式執行（無需系統管理員權限）
- 還原 2.11.2 的完成頁樣式：邀請碼、IP、連接埠分列顯示，一鍵複製

### 便攜開服

上游完全沒有伺服器能力，本專案補了一套完整的本地開服流程：

| 能力 | 說明 |
|---|---|
| 伺服器類型 | 原版 / Paper（插件端）/ Fabric（模組端）/ Forge / NeoForge |
| 版本選擇 | 獨立於遊戲實例，可自由選擇任意版本 |
| 一鍵開服 | 缺伺服器時自動下載，寫好 `eula.txt` 與 `server.properties`，用啟動器已偵測到的 Java 啟動 |
| 內建控制台 | 即時輸出 + 指令輸入（`stop` / `list` / `op` 等），滾輪可滾動 |
| 分享到大廳 | 伺服器跑起來後一鍵發佈到聯機大廳，朋友輸入邀請碼即可進服 |

Forge 與 NeoForge 走官方安裝器流程：下載 installer → 以伺服器目錄為工作目錄執行 `--installServer` → 從產生的 `win_args.txt` 取啟動參數。NeoForge 的官方 maven 在國內不可達，改用 bmclapi 鏡像。

### mod / 插件管理

開服頁的「內容管理」直接複用 PCL 原有的資源管理頁與下載頁，沒有另做一套簡陋列表：

- **本地管理**：搜尋、篩選、排序、多選批次啟用停用刪除、開啟資料夾
- **線上下載**：按當前伺服器的載入器與遊戲版本過濾，從 Modrinth 取資源
- **插件獨立分類**：插件與模組並列，是獨立入口，只在伺服器插件管理時出現
- **伺服器過濾**：伺服器 mod 管理只列 `server_side` 為 required/optional 的資源，避免純客戶端 mod 混入

> CurseForge 沒有 `server_side` 欄位，無法過濾客戶端 mod，因此伺服器場景只走 Modrinth。

### AI 崩潰日誌分析

內建崩潰分析是查表式的，遇到規則庫沒收錄過的崩潰就只剩「未知錯誤」。這種情況下崩潰視窗會多一個「讓 AI 分析」按鈕：

- 把日誌交給 OpenAI 相容介面再分析一次，日誌過長時只取尾部
- 端點在**設定 → 啟動器 → 雜項 → AI 崩潰日誌分析**裡填寫，預設留空（即不啟用），需自行指向任意 OpenAI 相容服務
- 端點回傳 401 時就地彈框讓使用者填 Key 並自動重試；模型名格式不對（400）則讓使用者填模型名
- 分析期間顯示進度窗（PCL 對話框外觀 + 鐳子載入動畫 + 已等待秒數 + 取消）

### 遊戲內疊加面板

遊戲跑起來後按 `Shift+Tab`，直接在遊戲畫面上疊出一塊面板，不用切回啟動器：

| 標籤頁 | 內容 |
|---|---|
| 查詢 | 內建 Wiki 搜尋 + 當前實例的全景圖（按實例版本識別） |
| 筆記 | 隨手記，按實例儲存 |
| 控制台 | 實例執行日誌 |
| 快捷操作 | 常用操作與快捷指令 |

面板是一個跟隨遊戲視窗的獨立置頂視窗，位置與尺寸即時跟隨。為避免打字時被遊戲打斷，啟動前會關掉遊戲自帶的「失焦自動暫停」（只改 `options.txt` 的 `pauseOnLostFocus` 一個鍵）。遊戲視窗被最小化時按熱鍵，會先把遊戲視窗還原再開啟面板。

### 由啟動器接管的無邊框全螢幕

遊戲自帶的全螢幕是「無邊框 + 覆蓋整個顯示器」，會觸發 Windows 的**獨立翻轉（Independent Flip）**而繞過桌面合成器 —— 覆蓋層就沒有繪製路徑了（表現為：面板明明開著卻看不見，按 `Win` 鍵畫面會「黑一下」）。

本專案改由啟動器做全螢幕：

- **F11 被啟動器接管**（`RegisterHotKey` 全域熱鍵），遊戲收不到 F11，因此進不了自帶全螢幕
- 啟動器把遊戲視窗設為**無邊框**，尺寸取工作區並**刻意比顯示器小 1 像素** —— 這樣就構不成「覆蓋整個顯示器」，不會觸發獨立翻轉，DWM 保持合成，覆蓋層始終可用
- 原視窗樣式與位置會被完整儲存，再按一次 F11 即還原

> 之所以要「小 1 像素」而不是只用工作區：當工作列設為自動隱藏時，工作區等於整個螢幕，仍然會踩中獨立翻轉。

可在設定裡用 `ToolF11BorderlessFullscreen` 關掉此接管（關掉後 F11 交還系統）。

### 單實例與接管執行中的遊戲

- 啟動器用命名互斥體保證**同時只有一個啟動器實例**；重複啟動會把已有視窗喚到前台而不是再開一個
- 啟動時會透過 WMI 掃描命令列，**識別出已經在執行的 Minecraft 程序並接管**（含非本啟動器啟動的遊戲），這樣覆蓋層能找到遊戲視窗；識別時按實例路徑優先、並採用最長路徑優先配對，避免 `1.21` 誤配到 `1.21-Fabric`
- 這只是「識別」，**不影響多開** —— 啟動按鈕始終可用來再開一個實例

## 與上游的差異對照

| 功能 | 上游 PCL CE | 本專案 |
|---|---|---|
| 地區限制 | 有 | 無 |
| 正版購買勸導 | 每次非正版啟動彈出 | 僅累計啟動 10000 次後彈出 |
| 主題數量 | 3–4 個 | 15 個 |
| 主題解鎖 | 需贊助/條件 | 全部開放 |
| 主題背景圖 | 無 | 有（10 張） |
| 自訂主題 | 單套配色 | 亮暗各一套 + 自訂標題圖/背景圖 + 主題檔案 |
| 千萬別點 | 無 | 有 |
| 聯機功能 | 無 | 有（並新增本地開服） |
| 伺服器管理 | 無 | 有（mod / 插件） |
| AI 崩潰分析 | 無 | 有 |
| 多開 | 不允許 | 允許 |
| 遊戲內疊加面板 | 無 | 有（`Shift+Tab`） |
| 全螢幕方式 | 遊戲自帶（覆蓋層不可用） | 啟動器接管無邊框全螢幕 |
| 單實例 | 無 | 有（並接管執行中的遊戲） |

## 建置

### 環境要求

- **.NET 10 SDK**（[下載](https://dotnet.microsoft.com/download/dotnet/10.0)）
- Windows 10 1809 (17763) 或更高版本

> 注意：需要 .NET 10 SDK **10.0.400 或更高版本**。專案引用的 `Microsoft.CodeAnalysis.CSharp 5.6.0` 需要 Roslyn 5.6+，而 SDK 10.0.100 自帶的是 Roslyn 5.0，會導致原始碼產生器無法載入、出現大量 `CS9248` 錯誤。

### 命令列建置

```powershell
# 還原依賴
dotnet restore "Plain Craft Launcher 2/Plain Craft Launcher 2.csproj" -p:Platform=x64

# 編譯
dotnet build "Plain Craft Launcher 2/Plain Craft Launcher 2.csproj" -c Release -p:Platform=x64

# 發佈為單檔自包含 exe
dotnet publish "Plain Craft Launcher 2/Plain Craft Launcher 2.csproj" `
  -c Release -p:Platform=x64 -o ./publish --self-contained
```

產物位於 `./publish/Plain Craft Launcher 2.exe`（約 187 MB，內含 .NET 10 執行時，無需另行安裝）。

> 發佈產物的檔名由 `AssemblyName` 決定，保持為 `Plain Craft Launcher 2.exe` 是刻意的：全專案的 pack URI（`pack://application:,,,/Plain Craft Launcher 2;component/Images/...`）都寫死了組件名，改 `AssemblyName` 會讓所有圖片與 XAML 資源載入失敗。對外發佈的 exe 是在發佈之後重新命名的。

### 直接下載

前往 [Releases](https://github.com/hans9999-star/PCL-Unbound/releases) 下載最新建置。

## 關於啟動器更新功能

本專案的更新功能指向本倉庫的 GitHub Releases。啟動器會讀取：

```
https://api.github.com/repos/hans9999-star/PCL-Unbound/releases/latest
```

因此需要在本倉庫發佈 Release 才能觸發更新提示。CI 工作流程會自動完成建置與發佈。

## 專案結構

```
PCL.Core/                      核心庫（設定、網路、Minecraft、UI 主題等）
PCL.Core.SourceGenerators/     原始碼產生器（設定屬性、生命週期）
PCL.Core.Test/                 單元測試
Plain Craft Launcher 2/        主程式（WPF）
├── Images/Themes/             主題背景圖（從官方 PCL 提取）
├── Modules/                   業務模組
│   ├── Minecraft/ModServerHost.cs     伺服器下載與啟動
│   ├── Minecraft/ModServerContent.cs  伺服器內容管理目標
│   └── UI/Theme/ModThemeFile.cs       主題檔案讀寫
├── Pages/                     頁面
└── Resources/hints/           啟動提示文案
```

執行期資料（不在倉庫內）：

```
PCL/Theme/{主題名}/            使用者儲存的主題
PCL/Server/{類型}-{版本}/       伺服器檔案（mods/ 或 plugins/、world、設定）
```

## 授權條款

本專案的授權條款繼承自上游：

- `Plain Craft Launcher 2/` 目錄使用 [PCL 分發有限授權](Plain Craft Launcher 2/LICENCE)
- 其餘所有目錄使用 [Apache License 2.0](LICENSE)

**重要**：PCL 分發有限授權要求第三方改版：

1. 明確標註這是基於 PCL 的第三方二次創作
2. 名稱以 `Plain Craft Launcher (PCL)` 開頭並附加足以表明第三方修改的後綴
3. 在關於頁首位給出龍騰貓躍的署名及贊助連結
4. 保留 Minecraft 正版購買勸導（本專案已在累計啟動 10000 次後彈出）
5. 不得有與 PCL 贊助解鎖類似的功能（本專案已解除所有主題限制）

本專案已盡力遵守上述條款。**請在遵守授權條款的前提下使用與分發。**

## 致謝

- [龍騰貓躍 (LTCat)](https://github.com/Meloong-Git/PCL) — PCL 原作者
- [PCL Community](https://github.com/PCL-Community/PCL-CE) — PCL CE 社群版
- 以及所有為 PCL 與 PCL CE 做出貢獻的開發者

本專案與龍騰貓躍、PCL-Community 均無從屬關係，出現任何問題請勿向上游倉庫回報。

## 免責聲明

本專案僅供學習交流使用。使用本專案造成的任何後果由使用者自行承擔。請支持正版 Minecraft。
