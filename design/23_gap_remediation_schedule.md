# 23 內容與系統缺口補強排程（Wave 1 ～ Wave 5）

建立日期：2026-11-17；**最新對帳更新：2026-12-02 01:58（Asia/Taipei）**。唯一工作副本：`C:\Users\typa3\dev\game_dev`。
執行狀態：Unity 6000.6.5f1 授權已恢復，已完成 Wave 1～5 核心開發、長期內容擴充、`.NET` **635/635**、Unity EditMode **134/134** 與 Windows Standalone 重新封裝（874/874 StreamingAssets SHA-256 一致）。詳見 `F:\DOC\game_dev\20261202-longterm-content-expansion\REPORT.md`。

---

## 一、量化缺漏總表（2026-12-02 01:58 實地對帳現況）

| 面向 | 現況量測數據（2026-12-02） | 剩餘缺口與待驗收說明 | 對應工單 |
|---|---|---|---|
| **系統與程式碼** | `DEV-01`～`DEV-13`、`StaticPortraitView`/`StoryPlayerView` `face_{expr}` 接線、`EncounterView` 角色專屬巧遇劇本與 `PortraitFactory` 正式 Live2D 路徑皆已實作並通過 `.NET` **635/635** 與 Unity EditMode **134/134** | 尚待使用者實機操作 `build\Windows\GameClient.exe` 體驗驗收 | `DEV-08`～`DEV-13` ✅ |
| **角色主資料** | `presets/characters_dna.json` 共 **50** 位；`data/master/characters.json` 已達 **50** 位（100% 覆蓋）、**150** 立繪階段、`character_stats_db` 50/50 零漂移 | 已完成全 50 角色主資料與數值對帳 | `CONT-09` ✅ |
| **巧遇事件** | `encounters.json` 共 **73** 筆、3 地點（含 G/R15/R18），覆蓋全部 **50/50** 角色；12 核心角色均具備獨立巧遇劇本（12 份） | 待實機體驗檢視巧遇演出與獎勵節奏 | `CONT-08A` ✅ |
| **服裝與分級** | `costumes.json` 共 **100** 套（50 位角色皆具備標準服裝＋`outfit2` 與四語系名稱，全為 `G` 級） | 尚缺 R15/R18 進階專屬服裝 | `CONT-08B` 🟡 |
| **關卡與卡池** | `stages.json` 共 **9** 關（Ch.1～3）；`banners.json` 共 **6** 池（含 `banner_vanguard_up` / `banner_mystic_up` / `banner_celestial_up`，覆蓋全 50 角色） | 關卡尚未擴充 Ch.4+ | `CONT-09` 🟡 |
| **劇本數量與深度** | 共 **263** 份劇本（50 角色 × 5 章＋序章＋12 巧遇，**915** 節點，0 錯誤）；60 核心章補齊 `bgm`(60)/`expr`(289)/`se`(132)/`cg`(49)/`voice`(84)，全部 50 角色 Ch.5 皆含安全 `fallback` 之 `rating:R18` 節點 | 全部新擴充與深化文案待人工潤飾與實機驗收 | `CONT-01`～`03`、`CONT-08C` ✅ |
| **UI 語系與畫面** | 四語系各 **3,797** 鍵（來源與 `StreamingAssets/Loc` 同步，0 錯誤）；全 12 畫面完成 Tier-1 UI 重塑與 1920×1080 GPU 截圖審計 | 待使用者實機視窗縮放與操作體驗驗收 | `CONT-06` ✅ |
| **音訊資產** | 6 首自研 BGM＋13 個一般 SE（`audio_manifest.json` SHA-256 驗證）＋ **12 核心角色共 96 條 VOICEVOX 語音**（44.1kHz Stereo WAV，含 `voice_manifest.json` 授權署名與 `F:\game` 備份） | 11 新語音包標為 `generated_awaiting_user_audition` 待試聽；其餘 38 角色尚未配音 | `CONT-04` 🟡 |
| **美術與 Live2D** | `asset_manifest.csv` **618** 筆（Base **611** / DLC R18 **7**，零洩漏）；`StreamingAssets` 共 **874** 檔 SHA-256 一致；已以 WebUI Forge 生成 **12 核心角色 × 5 表情 ＝ 60 張頭身對位 `face_{expr}`**（登記於 `character_seed_db.json`，`status: generated`） | 60 張 `face_{expr}` 待使用者最終核定 `accepted`；其餘 38 角色尚未生成 `face_{expr}`；**正式角色 Live2D 模型仍為 0 個**（受限於需人工分層 PSD 與 Cubism Editor Pro 綁骨） | `CONT-05`、`DEV-10` 🟡 |
| **環境與封裝** | Unity 6000.6.5f1 授權正常；最新 `build\Windows\GameClient.exe` 已封裝（`Game.Unity.dll` 2026-12-02 01:56，874/874 StreamingAssets 一致） | 待使用者實機試玩驗收與決定 `git commit` | `CONT-07` ✅ |

---

## 二、五階段補強排程（Wave 1 ～ Wave 5）

### Wave 1：系統與演出契約收斂（不依賴外部素材與 Unity 授權）
1. **`DEV-08`：分級動態切換時之畫面即時重繪防線**
   - 目標：`SettingsModalView` / `GameCore` 變更 `RatingOptIn` / `RatingPolicy.PlayerMax`（或通過／取消 `AgeGate`）時，發布領域事件 `Ev.RatingChanged` 並同步 `GameServices.Rating`。
   - 範圍：當前開啟與下層之 `StoryPlayerView`、`LobbyView`、`WardrobeView`、`CharacterRosterView`、`StoryHubView` 即時重評估立繪、背景與 CG；若新分級不再允許（例如 `R18` 降至 `G`），立即清除受限 CG／預覽彈窗並退回允許之立繪階段或預設服裝／佔位圖，禁止殘留受限 Sprite。
2. **`DEV-09`：`StoryStaging` 擴充保存契約**
   - 目標：不更動 `PlayerState` schema，於 `StoryStaging` 擴充可選欄位 `Cg`、`LastSpeaker`、`LastText`、`Backlog`（`StagedBacklogEntry` 列表），於 `StagedCharacter` 擴充 `Pose`、`Motion`。
   - 範圍：確保 `Copy()` 深拷貝與舊 JSON 缺欄位向下相容；`StoryPlayerView.CaptureStaging` / `ApplyStaging` 完整擷取與還原，且還原 `Cg` 必須經 `SetCg`（含 `StoryVisualAssetResolver` 與有效 `RatingPolicy` 雙分級檢查），若不允許則攔截清圖；還原 `Backlog` 與最後台詞使選項前讀檔畫面與歷史紀錄銜接無重複。
3. **`DEV-10`：`StoryPresenter` 演出指令與 `StaticPortraitView` 差分追蹤**
   - 目標：`StoryPresenter.Wait` / `Fade` / `Shake` 轉交 `IStoryView` 可選擴充介面紀錄與呈現狀態；`StaticPortraitView` 依 `design/15 §3` 支援 `face_{expr}` 表情差分與狀態追蹤。
4. **`DEV-11`：權威 `CgDef` 主資料定義與 `SceneDef.Variants` 對齊契約**
   - 目標：建立主資料級 `cgs.json` 結構與驗證規則，取代 `GalleryService` 未知歷史 ID 降為 G 級之臨時備援；對齊 `SceneDef.Variants` 與 manifest 鍵名解析契約。
5. **`DEV-12`：戰鬥介面全面補強（`BattlePageView`／`BattleRunner`／`StageSelectView`，狀態：`implemented_unverified`）**
   - 目標：補齊頂部據點特性徽章（含 `immune_single`）、HP 百分比與暫停橫幅；戰場橫向捲動／tick 間平滑插值／獨立單位血條；出擊與大招 Cut-in 立繪（含 `RatingPolicy` 分級防線與 `Ev.RatingChanged` 即時清理）及語音／音效接線；10 格卡槽頭像／費用／冷卻遮罩／技能充能條／能量升級花費與禁用閘門；鍵盤快捷鍵（`1`～`0`、`E`、`Space`、`Tab`、`Esc`）；結算星號與四語系即時切換。
6. **`DEV-13`：全遊戲美術管線打通、`F:\game` 現有美術資產同步與 12 個 UI 畫面去色塊實作（狀態：`implemented_unverified`）**
   - 目標：同步 `F:\game` 12 位角色 RGBA 去背立繪、12 位 `_bust` 半身像、12 套 `outfit2` 第二服裝（同步更新 `costumes.json` 與四語系 `1,105` 鍵）、7 張戰場背景與 4 種關卡 `bg`、標題／大廳日夜／咖啡廳日夜／巧遇 3 地點／3 卡池橫幅／20 張 `G`/`R18` 分流 CG 與 6 顆新 UI 圖示；修正 `data/asset_manifest.csv`（166 筆全數對齊存在來源）並拆分 `base_manifest.csv`（159 筆 G）／`dlc_adult_manifest.csv`（7 筆 R18），同步修正 `AddressablesCatalogAuditor` 對 `char18_` 誤判；打通 `AssetService.LoadSprite` 映射 `StreamingAssets/` 與分級防線，並更新 12 個 UI View／Portrait 元件改顯示實圖。

### Wave 2：既有 12 角色橫向內容與劇本深度補強
1. **`CONT-08A`：其餘 9 位已實裝角色專屬巧遇**
   - 目標：為 `char02`、`char03`、`char05`～`char10`、`char26` 補齊 `data/master/encounters.json` 專屬巧遇事件、對應巧遇劇本與四語系字典（含好感／碎片／服裝獎勵與 R15/R18 選用事件）。
2. **`CONT-08B`：其餘 11 位角色額外服裝定義**
   - 目標：在 `data/master/costumes.json` 為 `char02`～`char10`、`char18`、`char26` 補齊額外服裝（含對應解鎖條件、分級標記與四語系名稱）。
3. **`CONT-08C`：強化 60 章角色路線劇本演出深度**
   - 目標：將既有 60 章（特別是模板化的 47 章）擴充演出指令（`command bgm`、`command expr`、`command se`、`command cg`），並於 Ch.5 等關鍵章節補齊具安全 `fallback` 之 `rating:R18` 分支節點與對應多語系文案。

### Wave 3：美術對帳匯入與音訊資產補齊（需資產確認／供給）
1. **`CONT-05`：美術來源對帳與正式角色模型**
   - 與使用者確認 `F:\game\assets\` 中 22 筆缺 `source` 的同檔名／目錄候選映射，更新 `data/asset_manifest.csv` 與逐檔 SHA-256。
   - 依 `AssetImporterFromManifest` 規則分流匯入 G/R15（`BaseGame`）與 R18（`AdultDLC`）合法靜態圖，取代 `Placeholder`；導入首波正式角色 Live2D 模型，維持無模型時之靜態立繪替代路徑。
2. **`CONT-04`：BGM、一般音效與語音實檔導入**
   - 補齊大廳、咖啡廳、戰鬥、勝敗 BGM 與一般按鈕／戰鬥／結算 SE 實檔，補充其餘 11 位角色語音並建立授權／使用權證據。

### Wave 4：剩餘 38 位角色（`char11`～`char50`）分梯隊擴充
1. **`CONT-09`：依 `presets/characters_dna.json` 分三梯隊擴充**
   - Tier 2（+12 位）、Tier 3（+13 位）、Tier 4（+13 位）：依序擴充 `characters.json`、`portrait_stages.json`、`costumes.json`、`encounters.json`、`banners.json`、數值資料庫（`build_character_stats_db.py`）、對應 5 章路線劇本、四語系字典與美術／音訊資產。

### Wave 5：Unity 授權恢復後全量驗證與 Windows 封裝
1. **`CONT-06` & `CONT-07`：恢復驗證、Native 實測與建置封裝**
   - 前置條件：使用者於 Unity Hub 登入原帳號並確認／啟用有效 License（解除 exit 198）。
   - 依序執行：`DEV-01`～`DEV-11` 隔離 red/green 測試 → G4 雙端交叉審查（Codex + Gemini）→ Unity 隔離 EditMode/PlayMode 測試（含 `LocalizedUiLabelTests`、`GameBootstrapRetryTests`、`ServiceRebuildIntegrationTests`，**嚴禁執行會刪除真實 saves 的舊整合測試**）→ 逐頁四語系 glyph／長字串排版檢查與音訊試聽 → 重新建置 Windows Standalone `GameClient.exe` 並核對封裝 SHA-256。
