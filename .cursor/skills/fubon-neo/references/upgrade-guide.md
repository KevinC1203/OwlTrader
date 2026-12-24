# 安裝與升級指南（更版）

> 涵蓋：安裝來源、各語言升級步驟、升版檢查清單（從舊版升上來要改什麼）、升級後驗證、降版。
> 「哪個功能需要哪一版」的反查見 `language-version-matrix.md` 版本門檻表。

## 安裝來源（先講清楚）

- **官網 SDK 下載頁**：https://www.fbs.com.tw/TradeAPI/docs/download/download-sdk ——列最新正式版，版號以這裡為準。五個語言都可以**下載檔案、本地安裝**（下載檔為 `.zip`，解壓後為 Python `.whl`、Node.js `.tgz`、C# `.nupkg`；C++ / Go 為 SDK 檔案）；Node.js、C#、C++、Go 只有這個管道。安裝管道以官網下載頁的最新指示為準。
- **Python 預設用 PyPI**：`pip install fubon-neo`（官網下載頁列的安裝指令；2026-11-12 查核：PyPI 與官網下載頁同為 2.5.0）。pip 會依作業系統與 CPU 自動挑對應的安裝檔（含 Linux ARM64），不必自己下載、解壓。已經用 pip 裝過舊版的環境，再跑一次 `pip install fubon-neo` 不會升級，要用 `pip install -U fubon-neo`。⚠️ **PyPI 與官網下載頁的版本是否隨時同步，官方未載明**，實際也落後過：官網的 2.4.0 沒有上架 PyPI（2026-12-08 查核）。裝完一定用 `python -c "import fubon_neo; print(fubon_neo.__version__)"` 對照官網下載頁的最新版號。以下情況改用官網下載的 `.whl`：PyPI 的版本比官網舊（否則新版功能會缺）、離線或連不到 PyPI 的環境、要裝 PyPI 上沒有的版本。不要去裝其他相似名稱的套件。
- ⚠️ **官方文件沒有把 npm 公開 registry 列為發布管道**：官方 Node.js 安裝方式是在 `package.json` 用 `file:` 指向官網下載的 `.tgz`。不要用 `npm install fubon-neo` 直接從 registry 安裝——裝到的內容不保證是官網發布的 SDK。

### 先確認官網目前的最新版號

- 協助安裝、升級或排查版本問題前，手上有網頁讀取工具就先讀官網 SDK 下載頁（`https://www.fbs.com.tw/TradeAPI/docs/download/download-sdk.txt`，頁首「本頁重點」載明最新版本），回答時講明查到的最新版號。讀不到就明講這次沒有查到，請用戶自己打開官網下載頁對照；不要猜版號，也不要把本知識基準 v2.5.0 說成目前的最新版。只讀官網下載頁，不改查其他網站。
- **最新版號或用戶已安裝的版本高於 v2.5.0 時**：本知識庫的內容對應 SDK v2.5.0，下面的升版檢查清單只列到 v2.5.0。回答一開頭先說明這一點，請用戶以官方技術文件與官網下載頁的版本遷移資訊確認新版的變動，並到富邦新一代 API 官網的安裝說明頁確認有沒有新版 plugin（更新步驟見 README「更新到新版」）。
- 版本與 v2.5.0 相同或較舊時，不必提醒更新 plugin。

### 安裝檔完整性驗證（選用）

- 只從 PyPI 的 `fubon-neo` 或官網 SDK 下載頁取得安裝檔。PyPI 每個安裝檔都公布 SHA-256（PyPI 套件頁的「Download files」），部署流程需要固定雜湊（例如 CI 鎖版本）時可以直接對照、記錄這個值。官網下載頁目前沒有公布雜湊值，用官網下載的檔案就自行計算 SHA-256 並納入版本管理。
- Windows：可用 PowerShell 檢查 SDK 原生模組 `_fubon_neo.pyd` 的數位簽章狀態與簽署者（官方文件未公布預期的簽署者；有疑慮請洽富邦官方技術支援）：

```powershell
$dir = python -c "import fubon_neo, os; print(os.path.dirname(fubon_neo.__file__))"
$sig = Get-AuthenticodeSignature "$dir\_fubon_neo.pyd"
$sig.Status                      # 簽章狀態（Valid 表示簽章有效）
$sig.SignerCertificate.Subject   # 簽署者
```

## 各語言升級步驟

升級＝換成**新版**：Python 用 pip 升級；其他語言從官網下載新版安裝檔，重複一次安裝流程：

| 語言 | 升級作法 | 備註 |
|------|---------|------|
| Python | `pip install -U fubon-neo` | 用 pip 裝過舊版時，不加 `-U` 不會升級。用官網 whl 安裝的，改裝新版 whl：`pip install fubon_neo-<新版>-<平台>.whl`（同版本重裝才需 `--force-reinstall`；選對平台與 Python 版本的 whl）。⚠️ 有 venv／多個 Python 時，用 `python -m pip install ...` 確保裝進執行程式的那個直譯器 |
| Node.js | 把 `package.json` 的 `"fubon-neo": "file:<path>/fubon-neo-<新版>.tgz"` 改指向新版檔案後 `npm install` | 若版本沒換成功，刪除 `node_modules` 與 lock 檔重裝。`file:` 直接指向官網 zip 解壓出來的 `.tgz`，不要解開後自己重新打包。官方文件寫的安裝方式是 npm；用其他套件管理工具安裝卡住時，先改用 `npm install`。安裝時仍會從 npm registry 下載 SDK 的相依套件，公司網路或代理環境要能連到 registry |
| C# | 以新版 `.nupkg` 更新本機 NuGet 來源，在專案更新套件版本（Visual Studio NuGet Package Manager 或 CLI） | dev 與 CI 的本機來源都要換到新檔 |
| C++ / Go | 以新版 SDK 檔案覆蓋原路徑後**重新編譯** | 依官方範例專案的路徑設定 |

### 在 Jupyter／VS Code notebook 裡安裝

- 在 notebook 裡安裝，用 `%pip install fubon-neo`（升級用 `%pip install -U fubon-neo`），會裝進目前 kernel 用的 Python 環境；或在終端機執行 `python -m pip install fubon-neo`。
- 改用官網下載的 whl 時，指令換成 `%pip install <whl 檔路徑>`。官網下載下來的是 `.zip`，要先解壓才拿得到 `.whl`；照官方範例 notebook 安裝時，指令裡的檔名請換成你實際下載的檔名。
- 裝完後重新啟動 kernel，再用 `import fubon_neo; print(fubon_neo.__version__)` 確認版本。

## 升版檢查清單：從哪一版升上來，要改什麼

| 你目前的版本 | 升上新版要注意 |
|------------|---------------|
| < v2.2.4（行情 Web API） | **行情 Web API 的錯誤改用例外回報，要用 `try/except FugleAPIError` 處理**（官方 2.2.4 版更新紀錄：Python 行情 Web API 例外情況改用 Exception 回報；2.2.6 版起可直接 `from fubon_neo.sdk import FugleAPIError` 匯入，更早版本的匯入路徑見官方行情 Web API 範例）——升版後舊寫法要改，且兩種風格不可混用（見 `error-troubleshooting.md`「錯誤處理風格速記」）。這是近年最大的改寫點 |
| < v2.2.8 | `user_def` 欄位規則檢核：v2.2.8 起僅可用大小寫英文字母及 0-9、最多 10 字元（v2.2.4～v2.2.7 可用 ASCII 33–126，含 `-`、`_` 等符號）；超長會截斷、含非英數會清空，但**委託仍照常送出**——升版後若回報的 user_def 變空，先查這裡 |
| v1.x | 兩個結構性改版（①自 v1.0.4、②自 v1.3.1 起；已在這兩版以上的不必改）：①行情初始化可帶 Mode（`init_realtime(Mode.Normal)` 等；不帶時預設 `Mode.Speed`，官方指引：`/docs/market-data/websocket-api/upgrade-guide`）②C# 交易回報從繼承 `Callback` 類別改為**事件委派**（`sdk.OnOrder +=`、`sdk.OnEvent +=` 等，官方指引：`/docs/trading/library/csharp/upgrade-guide`）。v1.x 已大幅落後，建議直接升到最新版再逐項對照 |
| < v2.5.0（期貨帳務、期權批次） | **查無資料的回傳改了**：`query_single_position`（單式部位）、`close_position_record`（平倉查詢）與期權 `batch_order_lists`，查無資料時從「`is_success=False`＋『查無任何資料』」改為「`is_success=True`＋空清單」。原本用 `is_success` 判斷有沒有資料的程式，升版後要改成判斷 `data` 是否為空 |
| 任何版本（Python） | 執行環境支援窗：官網下載頁列 Python **3.8 ～ 3.13**（v2.0.1 起停止支援 3.7）——升 SDK 前先確認直譯器版本在清單內。PyPI 的套件資訊標示 Python 3.7 以上可安裝，但官方支援的是 3.8～3.13；3.7 就算裝得上，也不在官方支援範圍 |

非破壞性、但升上去才可用的功能（API Key 登入 v2.2.7+、網頁憑證匯出 v2.2.8+、圈存 v2.2.9+、盤後籌碼三端點 v2.4.0+、期貨選擇權歷史日行情 v2.5.0+ 等）：完整表見 `language-version-matrix.md`。

## 升級後驗證（改程式前先確認版本真的換了）

1. **確認版本**（指令見 `language-version-matrix.md`「版本確認指令」，Python 為 `fubon_neo.__version__`）。
2. **版本沒換成功時，可以先檢查**：Python 裝進了別的環境（`pip show fubon-neo` 看 `Location` 是否為執行程式用的環境）；Node.js 舊 `node_modules` 殘留；C# NuGet 本機來源仍指舊檔。
3. **smoke 順序**（建議先在官方測試環境）：登入 → `init_realtime()` ＋訂閱一檔確認收到資料 → 帳務查詢 → 需要時才做小量委託驗證 → 切回正式環境。

## 執行時產生的 log 檔（五個語言相同）

- 建立 `FubonSDK` 物件時，SDK 會在**當下的工作目錄**建立 `log/` 資料夾，寫入 `program.log.YYYYMMDD`、`client.log.YYYYMMDD`、`notify.log.YYYYMMDD`（每天一個檔）。
- 目前**沒有關閉或改路徑的參數**（v2.5.0）。log 位置由程式啟動後**第一次**建立 `FubonSDK` 時的工作目錄決定。想集中到指定位置可以：
  - 從指定目錄啟動程式；或在第一次建立 `FubonSDK` 前切到該目錄，之後不要再切換工作目錄（憑證等路徑改用絕對路徑）；
  - 把工作目錄下的 `log` 建成連結：macOS／Linux `ln -s /var/log/myapp ./log`、Windows `mklink /J log D:\logs\myapp`；
  - 容器部署：把工作目錄的 `log/` 掛到 volume。
- SDK 不會自動清除舊檔，而且 log 量可能很大（2026-11-23 SDK v2.5.0 實測：約 7 分鐘的登入與重連測試，`program.log` 約 18 MB）；長期執行請自行排程清理或封存。
- log 內容含登入 ID 與連線細節，請當成敏感資料：把 `log/` 加進 `.gitignore`，不要上傳或貼到公開場合（回報問題時只節錄必要的錯誤行，並遮蔽帳號資訊）。

## 降版（回滾）

- Python：PyPI 上有的版本直接 `pip install fubon-neo==<版本>`（`pip index versions fubon-neo` 可列出 PyPI 上有哪些版本，pip 標示為實驗性指令）；PyPI 上沒有的版本（例如 2.4.0，2026-12-08 查核），用留存的舊版 whl 安裝。
- 其他語言：留存舊版安裝檔，照升級作法換回舊檔。
- ⚠️ 降版前對照版本門檻：程式若已使用新版功能（如 v2.4.0 盤後籌碼、v2.2.9 圈存），降回門檻以下會直接失效；**登入方式也有門檻**（網頁匯出憑證需 v2.2.8+、API Key 需 v2.2.7+，C++ 的 API Key 需 v2.5.0+），降過頭會連登入都失敗。
