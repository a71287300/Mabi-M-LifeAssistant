# MABI HUB｜瑪奇工具入口

作者：**RenKai**

MABI HUB 是瑪奇 Mobile 的 Windows 桌面工具入口，提供生活助手、S1 職業攻略、歷史紀錄與設定。

生活助手只分析使用者指定的遊戲視窗，支援八種採集項目：日常採集、採礦、伐木、剪羊毛、鋤地、收割、採集藥草與昆蟲採集。

> 目前版本只提供繁體中文介面與繁體中文 OCR。

如果這個工具對你有幫助，歡迎在 [Ko-fi 支持 Kai](https://ko-fi.com/kai1120)。

## 下載與安裝

到 [GitHub Releases](https://github.com/a71287300/Mabi-M-LifeAssistant/releases) 下載 Windows x64 ZIP，解壓縮整個資料夾，再執行 `MabiLifeAssistant.exe`。請將模型與其他附帶檔案留在解壓縮後的資料夾內。生活助手不需要另外安裝 .NET 或 Python，內嵌職業攻略需要網路與 Microsoft Edge WebView2 Runtime。

## 功能

- MABI HUB 首頁與側邊模組導覽。
- 生活助手模組：執行生活技能自動流程。
- 職業攻略：直接在程式內開啟 [瑪奇 Mobile S1 符文攻略](https://mabi-mobile-s1-rune-guide.constantmyna16.chatgpt.site/)。
- 歷史紀錄模組：保存生活助手活動摘要，最多保留最近 100 筆。
- 自動偵測並連結唯一的瑪奇 Mobile 視窗，提供唯讀即時預覽；也可手動切換角色視窗。
- 支援 720p、1080p、1440p 和直式視窗。直式採集指南會自動捲動以尋找所選技能。
- 可關閉即時預覽，或將目標預覽更新率設為 5、10、15 或 30 FPS。
- 按 `C` 開啟角色面板，辨識「生活力」卡片與生活力指南。
- 使用 RapidOCR／ONNX Runtime 在本機辨識繁體中文，預設使用 CPU。
- 自動定位所選技能的綠色「進行」按鈕，確認後執行十次採集。
- 搜尋整張遊戲畫面的指南針、工作圖案與載入轉場畫面。
- 能辨識遊戲的「跳過對話」按鈕，處理阻擋採集流程的 NPC 對話。
- 採集中會等待這輪結束，背包超重時可依設定執行整理。無法確認畫面時會等待或顯示錯誤。
- 支援全域快捷鍵：預設 `PageUp` 開始、`PageDown` 暫停，可在介面中修改。
- 錯誤訊息包含辨識階段與完整堆疊，可直接複製診斷內容。

## 使用方式

1. 開啟瑪奇 Mobile，助手會自動連結遊戲視窗；先開助手、再開遊戲也會持續偵測。若有多個遊戲視窗，請從清單選取角色。
2. 確認左側預覽畫面正確。如需調整大小，先將遊戲切回一般視窗模式，再選擇 720p、1080p、1440p 或直式。接著選擇要執行的生活技能。
3. 按「開始自動生活」，或使用預設 `PageUp`。
4. 程式會等待條件符合後，在指定遊戲視窗中按 `C`，等待約 2 秒，再辨識生活力指南與採集項目。
5. 每輪完成十次採集後，等待工作圖案消失並確認指南針穩定，再開始下一輪。
6. 按「暫停」、`PageDown` 或 `Esc` 停止流程。`Esc` 永遠保留為緊急暫停鍵。

### 自動延續工作與背包整理

- **自動延續工作**預設開啟。若目前技能缺少工具或道具，助手會取消提示並切換到下一個生活技能。關閉後遇到缺少道具會停止。
- **自動清理背包**預設關閉。開啟後，助手會在背包超重時依遊戲內的「大膽整理」規則整理，並在確認完成後接續採集。整理可能販售或分解高級道具，請先在遊戲內確認整理規則與勾選項目。

## 輸入穩定

生活助手固定等待鍵盤與滑鼠停止操作 3 秒，並確認指南針畫面穩定 5 秒，才會開始操作。程式自行送出的輸入不會重設計時。

## 快捷鍵

預設快捷鍵：

- `PageUp`：開始自動生活。
- `PageDown`：暫停自動生活。
- `Esc`：緊急暫停，不可重新指定。

點選介面中的快捷鍵按鈕後，直接按下新的按鍵即可完成設定。開始與暫停不能使用同一個按鍵。設定會儲存在 `%APPDATA%\MabiLifeAssistant\settings.json`。

## 辨識與安全行為

生活力與技能文字使用隨程式附帶的 RapidOCR 模型，在本機執行。可在「設定」開啟「啟用 OCR 硬體加速」，重新開啟助手後使用相容顯示卡。若 GPU 無法使用，程式會改用 CPU，並在設定中顯示目前模式。工作狀態分類、按鈕搜尋與畫面擷取仍使用原有方式。

若生活力文字、技能卡片、進行按鈕或確認按鈕無法確認，程式會停止並顯示原因。即時預覽只供查看，所有遊戲操作都會送到使用者選取的指定視窗。

## 專案結構

```text
MabiLifeAssistant/
├─ MainWindow.xaml            # MABI HUB 外殼、首頁與生活助手畫面
├─ MainWindow.xaml.cs         # 導覽、UI 事件、快捷鍵與流程入口
├─ PortalModule.cs            # 入口層功能模組目錄與能力標示
├─ AutomationOrchestrator.cs  # 可測試的自動化回合流程
├─ BackpackCleanup.cs         # 超重處理、整理確認與返回採集
├─ AutomationSettings.cs      # 設定讀寫、版本遷移與快捷鍵安全規則
├─ WorkStateRoundTracker.cs   # 工作回合狀態機與去抖動
├─ SkillCatalog.cs            # 八種支援的生活技能
├─ GameWindowService.cs        # 視窗擷取、焦點與輸入
├─ GameWindowServices.cs       # 自動流程使用的視窗服務邊界與原生實作
├─ RecognitionRules.cs         # 可測試的生活力與指南 OCR 判斷規則
├─ ScreenTextRecognizer.cs    # RapidOCR 文字辨識
├─ WorkStateClassifier.cs     # 工作／閒置畫面分類
├─ GameMotionDetector.cs       # 指南針與畫面穩定判定
├─ UserActivityMonitor.cs      # 鍵盤滑鼠與全域快捷鍵
├─ tests/                      # OCR、影像辨識、狀態與流程邊界測試
├─ models/v6/                  # RapidOCR ONNX 模型
├─ models/work-state-model.json # 工作狀態模型
├─ assets/                     # 圖示、背景與技能圖案
├─ tools/                      # 訓練與驗證工具
├─ docs/                       # 操作流程、開發計畫、流程圖與示意圖
├─ CONTEXT.md                  # 領域詞彙與功能邊界
├─ publish.ps1                 # Windows x64 發佈腳本
├─ LICENSE                     # 授權條款
└─ NOTICE                      # 作者標示
```

自動流程由 `AutomationOrchestrator` 維持循環與取消流程；`RecognitionRules` 負責 OCR 結果的純判斷；`GameWindowServices` 將擷取、焦點與點擊隔離成可替換邊界。這讓辨識規則與流程安全分支可以在不操作真實遊戲視窗的情況下測試。

## GitHub Actions

- `CI` 會在推送至 `main` 或 `master`、開啟或更新 pull request，以及手動執行時還原、建置、執行測試和收集覆蓋率，並驗證 Windows x64 打包與發布版 OCR 啟動。
- `Release` 會在推送 `v*` 標籤時建立 GitHub Release，並附上 `MabiLifeAssistant-<版本>-win-x64.zip`。
- 本機也可以用 `dotnet test .\tests\MabiLifeAssistant.Tests\MabiLifeAssistant.Tests.csproj -c Release` 執行同一批核心測試。

## 操作流程

完整操作步驟與畫面示範請見 [docs/操作流程.md](docs/操作流程.md)。

![程式運行邏輯](docs/operation-flow.svg)

文件中的畫面為去識別化 UI 示意圖，不包含遊戲標題、角色名稱、視窗名稱或其他個人資訊；原始遊戲截圖不納入版本庫。

## 建置與發佈

需要 .NET 8 SDK 與 Windows 環境。

```powershell
dotnet build .\MabiLifeAssistant.csproj -c Release
.\publish.ps1
```

打包結果位於 `dist-final/`，執行檔為 `MabiLifeAssistant.exe`。分享或部署時請打包整個資料夾。

從 GitHub 乾淨建置可以使用：

```powershell
git clone https://github.com/a71287300/Mabi-M-LifeAssistant.git
cd Mabi-M-LifeAssistant
dotnet restore .\MabiLifeAssistant.sln
dotnet test .\tests\MabiLifeAssistant.Tests\MabiLifeAssistant.Tests.csproj -c Release
.\publish.ps1
```

## Dataset 與模型開發

工作狀態的訓練與測試圖片由 `tools/train_work_state.py` 產生，驗證程式為 `tools/validate_work_state.py`。來源圖片以 `artifacts/work-state-sources.json` manifest 指定，不依賴某一台電腦的暫存路徑；可從 `tools/work-state-sources.example.json` 複製範本開始。

訓練工具預設會從每個類別保留一個完整來源做測試，其他來源才會產生訓練資料。這讓測試結果能反映不同來源畫面的泛化能力。驗證結果會輸出 accuracy、unknown rate 和 confusion matrix：

```powershell
python .\tools\train_work_state.py --manifest .\artifacts\work-state-sources.json
python .\tools\validate_work_state.py --model .\models\work-state-model.json --dataset .\artifacts\work-state-dataset\test
```

本機產生的擴增資料與診斷截圖放在 `artifacts/`，為避免把大量測試資料上傳到 Git，該資料夾已列入 `.gitignore`。

## 隱私與限制

生活助手只擷取指定視窗畫面並在本機辨識，活動摘要也保留於本機。職業攻略直接連線至攻略網站。

## 第三方與免責聲明

本專案是個人製作的第三方工具，與遊戲開發商、發行商、平台或官方組織沒有隸屬、合作、授權或背書關係。遊戲名稱、商標、介面與素材權利歸各自權利人所有。

使用者必須自行確認使用方式符合遊戲服務條款、使用者協議、反作弊規範與所在地法律。自動化操作可能造成遊戲行為異常、資料損失或帳號限制，作者不保證工具適用於所有版本與環境，也不對使用本工具造成的直接或間接損失負責。完整內容請見 [DISCLAIMER.md](DISCLAIMER.md)。

## 授權

本專案採用 [MIT-style Attribution License](LICENSE)。任何人都可以免費使用、修改、重新發布與 fork，但必須保留作者 `RenKai` 的著作權與作者標示，並保留 `LICENSE` 與 `NOTICE`。
