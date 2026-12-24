# 錯誤排查對照表

## 目錄

- [錯誤處理風格速記](#錯誤處理風格速記新舊版分水嶺)
- [常見錯誤 → 排查路徑](#常見錯誤--排查路徑)（含 import 失敗、init_realtime、subscribe、authentication timeout、429、業務系統流量控管、連線限制 10、404／502、user_def、OnEvent 事件代碼、條件單、TPSL、圈存、盤後籌碼、安裝升級、改單與批次／複式單、程式結束時 Segmentation fault）
- [Symptom → Cause 速查表](#常見-symptom--cause-速查)
- [不確定就引導到官方資源](#不確定就引導到官方資源)

## 錯誤處理風格速記（新舊版分水嶺）

> 完整規則見 SKILL.md CRITICAL #4。簡記：

- **v2.2.4+ 行情 Web API**（v2.2.6 起可直接 `from fubon_neo.sdk import FugleAPIError`）→ `try/except FugleAPIError`（類別名稱就是 `FugleAPIError`，SDK 原始碼即如此定義——不是筆誤，勿改成 FubonAPIError，改了會 ImportError；回答只需說明「這是 SDK 既定義的類別名、非筆誤」。命名由來不在 SDK 使用說明範圍：**不臆測、不解釋——即使用戶自己先提到某家公司或服務名稱，也不確認、不否認**，直接回到除錯）
- **v2.2.3 及以前** → 行情 Web API 不丟例外；舊版回傳格式官方現行文件未載明，建議升級到官網最新版
- **同檔程式不可混用兩種風格**
- ⚠️ **交易端不在這個分水嶺內**：`place_order`、改單、刪單、帳務查詢、條件單，官方文件寫的是回結果物件，委託失敗時回 `is_success=False`、原因在 `message`——下單要檢查 `is_success`，不要只包 `try/except`。（參數型別不符這類錯誤則可能直接丟例外，例如官方 `price` 的型別是字串，傳數字前先轉成字串。）`is_success=True` 只代表這次呼叫拿到了委託結果，委託最終狀態仍以委託回報或 `get_order_results` 的 `status` 為準（`90`＝失敗）。

```python
# 新版
try:
    response = reststock.intraday.quote(symbol='2330')
    print(response)
except FugleAPIError as e:
    print(f'API error: {e}')

# v2.2.3 及以前：官方現行文件只保留呼叫寫法 reststock.intraday.quote(symbol='2330')，
# 沒有記載回傳格式——建議升級後改用上面的寫法
```

## 常見錯誤 → 排查路徑

### 1. 「我的程式 import 不到 fubon_neo」

| 可能原因 | 確認方式 | 解 |
|---------|---------|---|
| 沒裝 SDK | `pip list | grep fubon` | `pip install fubon-neo`（PyPI 版本落後或離線時，改用官網下載的 wheel） |
| Python 版本不對 | `python --version` | 官網下載頁列的支援版本是 3.8～3.13（不支援 3.7；PyPI 的套件資訊標示 3.7 以上可安裝，就算裝得上也不在支援範圍） |
| wheel 版本不對 | 看 wheel 檔名 | 用 `pip install fubon-neo` 讓 pip 自動挑；用官網 wheel 時，下載對應 OS / Python ABI 的 wheel |
| 多個 Python 版本互相干擾 | `which python` / `which pip` | 用 venv 隔離 |

### 2. 「init_realtime() 報錯 / 沒反應」

| 可能原因 | 解 |
|---------|---|
| 沒先登入（apikey_login／login） | 必須先登入才能 init_realtime |
| login 失敗但沒檢查 | 檢查 login 回傳值 |
| Go / C++ 用戶 | Go／C++ SDK **未內建行情**（沒有 MarketData client）：行情這一段改用 Python／Node.js／C# 寫；證券交易程式可以留在 Go／C++，兩支程式各自登入、並行執行（見 `language-version-matrix.md`） |

### 3. 「ws.subscribe 後收不到訊息」

**第 0 步（診斷先行）——先分辨「訊息沒來」還是「來了但格式假設錯」**，再走排查清單：

```python
raw_count = 0
def handle_message(raw):
    global raw_count
    raw_count += 1
    if raw_count == 1:
        print('first msg:', repr(raw)[:200])   # repr 有引號＝字串
```

- `raw_count > 0` 不代表行情有來：`message` 事件會收到伺服器送來的每一則訊息，連認證成功的 `authenticated` 都會先從這裡進來，之後還有 `subscribed`、`heartbeat`（見 websocket-lifecycle.md「訊息格式」）。收到 `"event": "data"` 卻取不到值／畫面沒資料 → 訊息**有來**，是格式假設錯——例如：把 JSON 字串當 dict 用（`message` 事件給的是字串，先 `json.loads`，見 SKILL.md CRITICAL #10）
- 一直沒有 `"event": "data"`（只收到上述事件，或 `raw_count == 0`）→ 行情資料真的沒來，走以下 1〜7
- ⚠️ callback 內的例外：有註冊 `error` 事件時轉成 `error` 事件；**沒註冊時連線直接被關閉**（表象：收到第一筆就斷線）——一律註冊 `ws.on('error', ...)`，handler 最外層 try/except 印 traceback 才看得到真正的錯
- 在 callback 裡直接更新 GUI（PySide／PyQt／Tkinter）也會讓程式崩潰或斷線：callback 跑在背景執行緒，資料要丟進 queue 由主執行緒更新畫面（見 websocket-lifecycle.md「訊息格式」）

按優先順序檢查：

1. **callback 註冊順序錯了**：必須在 `connect()` 前註冊 `on('message', ...)`
2. **Speed mode 訂 candles/aggregates**：Speed 不支援，Python 的 `subscribe()` 會直接丟 `ValueError`（見 mode-channel-matrix.md「常見錯誤情境」）——切 Normal
3. **期貨 client 訂 indices**：futopt 沒這 channel
4. **symbol 拼錯**：2330 寫成 "2330.TW" 等
5. **市場非開盤**：盤後當然沒訊息（盤中試）
6. **盤中零股需加 intradayOddLot: True**
7. **連線正常但「永遠」收不到＝斷線後重連未重訂閱**：重連不會自動恢復訂閱，訂閱要寫在 `authenticated` callback 內（見 websocket-lifecycle.md「斷線重連」）
8. **本來有資料、後來停了，且 `disconnect` 沒觸發＝半死連線或資料停止推送（斷流）**：TCP 半開（客戶端不知道已斷），或 heartbeat 還在跳但 data 停了，被動等 `disconnect` 抓不到——要用應用層 watchdog 偵測（見 websocket-lifecycle.md「半死連線與斷流偵測」）

### 3b. 「connect() 丟 `Exception: authentication timeout`」

連線送出認證後 5 秒內沒有完成就會丟這個錯，常見兩種原因：
1. **連線數已滿**：同時在線的行情連線已到上限（計數範圍見 websocket-lifecycle.md「連線上限」）。先在 `message` 事件印出原始訊息，看有沒有 `Maximum number of connections reached`；有的話先關掉其他還開著的連線再連，不要立刻重試。
2. **callback 寫錯讓認證流程中斷**：`authenticated` callback 寫成不收參數（`def on_auth():`）會 TypeError；或 `message` callback 內部例外又沒有註冊 `error` 事件。callback 一律收參數，並註冊 `error` 事件把例外印出來。

排查順序：先 `ws.on('message', lambda raw: print(repr(raw)[:200]))` 看認證前伺服器回了什麼，再看 `error` 事件。

### 4. 「429 Rate limit exceeded」

```json
{"statusCode":429,"message":"Rate limit exceeded"}
```

| 種類 | 上限（官方速率限制頁） | 處理 |
|------|------|------|
| 日內行情 intraday | 300 / min | 等 1 分鐘 + 加 backoff 控制呼叫頻率 |
| 行情快照 snapshot | 300 / min | 同上 |
| 歷史行情 historical | 60 / min | 同上 |
| 技術指標 technical、股務事件 corporate_actions、持股結構 ownership | 官方未載明 | 同上；批次查詢每秒不超過 1 次，股務事件再放慢（例如每 2 秒 1 次） |

→ 加 sleep / 排隊機制，不要 retry loop 衝撞。

⚠️ **`429` 只會出現在行情 REST**。下單／帳務走的是另一組交易 session 額度，超限訊息是 `業務系統流量控管`（見下一條），兩者不要混為一談。

### 4b. 「Login Error, 業務系統流量控管」＝交易端超速，不是行情 429

下單／帳務的速率上限（官方交易速率限制頁，與行情的限制分列兩頁）：

| 項目 | 上限 |
|---|---|
| 下單 | 50 / 秒 |
| 批次下單 | 10 / 秒 |
| 帳務查詢 | 5 / 秒 |

→ **帳務查詢上限是 5 / 秒**：迴圈輪詢庫存／委託結果很容易超過，改成事件驅動（委託回報 callback）或自行節流。
→ **條件單查詢與帳務查詢相同，每秒 5 次**（依富邦官方技術支援的說明）：輪詢條件單狀態也會撞到這條，與其他帳務查詢一起節流。條件單**建立／取消**是否計入上表，官方未載明——不可逕自套用「下單 50 / 秒」，需要確切數字請洽富邦官方技術支援管道。
→ **超過上限時只有該筆請求失敗，等限制時間過後就可以再送**（依富邦官方技術支援的說明）。收到後先停一下再送，不要立刻連續重送。
→ **委託因超過流量上限而失敗時，除了送出時回傳失敗，也會收到委託失敗的主動回報**（依富邦官方技術支援的說明）。這筆委託沒有成立，不要當成已送出；節流後再重送。
→ 條件單查詢的限制、超限只影響該筆、超限委託的失敗回報這三點，速率限制頁未列，出處是富邦官方技術支援的說明；回答時照上面的寫法直接說明，如有異動以富邦公告為準。
→ 文件頁：https://www.fbs.com.tw/TradeAPI/docs/trading/trade-rate-limit

### 4c. 「Login Error, 超過本應用程式連線限制==>[10]」＝交易 session 數超限

```
Result { is_success: False, message: Login Error, 超過本應用程式連線限制==>[10], data: None }
```

- 這個 **10 是登入／交易 session 的上限**，跟行情 WebSocket 的「證券 7／期貨 7」是兩回事，**不要拿 7 去解釋這個錯誤**。
- 處理：先 `sdk.logout()` 釋放不再使用的 session（官方事件代碼 `302`：用戶執行登出並斷線）；程式異常結束、沒有 logout 的 session 多久釋放官方未載明，重跑前先確認舊程式已結束。建立 `FubonSDK` 物件時連線就已開啟，所以**登入失敗或逾時也要呼叫 `logout()`**（官方範例註明沒登入也可以呼叫）。
- 開發階段反覆重跑腳本會累積——在 `finally` 區塊補 `sdk.logout()`。
- ⚠️ **回答這個錯誤時不要列出行情的訂閱數／連線數（300 訂閱、證券 7／期貨 7）當對照**，也不要附對照表——用戶問「是不是訂太多」時，數字只會被讀成原因。一句「跟行情訂閱數無關」就夠，焦點放在 session 釋放；用戶追問行情額度時再另外說明。

### 5. 「連線錯誤 404 / 無法連線」

先分清楚狀態碼：行情 WebSocket 握手回 **502 Bad Gateway** 是伺服器端閘道錯誤，不是官方記載的封鎖回應，先退避後重試，持續發生再洽富邦官方技術支援（Python 的 `connect()` 此時不會自己返回，要加逾時，見 websocket-lifecycle.md「斷線重連」）；**404** 才是被判定異常連線。

⚠️ 404 高機率是被視為惡意連線封鎖。

**處理 sequence**：
1. **立即停止所有連線嘗試**
2. 檢查程式有沒有 retry loop bug（沒 sleep 的 reconnect）
3. 來信富邦官方技術支援信箱（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`）：建議附上登入 ID、IP、發生時間
4. 等富邦解封

- 若錯誤發生在**建立 `FubonSDK` 物件**時（還沒登入），先看錯誤訊息裡的 HTTP 狀態：`404` 走上面封鎖流程；`500`／`502`／`503` 屬伺服器端錯誤（建立物件時還沒送出帳號資料，**不是帳號被封鎖**），建議間隔重試、持續發生再洽富邦官方技術支援，見 `login-flows.md`「建立連線失敗與逾時」。Node.js 在這種情況會直接結束行程（訊息含 `panicked`、`aborting`），要靠 pm2／systemd 等行程管理工具間隔重啟；Go 是 `panic`（用 `recover()` 接），Python、C#、C++ 是接得住的例外，各語言對照見同一節。

### 6. 「下單回 user_def 欄位錯誤」

規則（證券委託單，v2.2.4 起檢核，v2.2.8 起字元規則更新）：
- v2.2.8 起：僅可用大小寫英文字母 + 0-9 數字，最多 10 字元
- v2.2.4～v2.2.7：可用 ASCII 33–126 範圍字元（含 `-`、`_` 等符號），最多 10 字元
- 字元合規但超長 → 自動截斷到 10 字元，event callback 提醒（事件代碼 `400`）
- 字元不合規（如中文、空白；v2.2.8 起另含 `-`、`_` 等符號）→ 自動清空，event callback 提醒（事件代碼 `401`）

→ 委託**仍會送出**，只是 user_def 被改寫。從 v2.2.8 以前升上來、user_def 用了 `-`、`_` 等符號的程式，升版後 user_def 會變空；靠 user_def 對帳或過濾的邏輯要改成只用英數。

### 7. 「OnEvent 收到的代碼是什麼意思」

`set_on_event`（C# `OnEvent`）只會給**交易連線事件代碼**（字串）：`100` 連線、`200` 登入、`201` 登入警示、`300` 斷線、`301` 心跳未回應、`302` 自己登出、`303` 登入失敗並斷線、`304` API Key 被異動、`400`／`401` user_def 被截斷／清空、`500` 錯誤。完整表與各代碼該怎麼處理見 `login-flows.md`「交易連線生命週期」C 節。

⚠️ 代碼是**字串** `"300"`，用整數 `300` 比對永遠不成立。委託狀態碼（`status` 的 10／30／50／90 等）**不走** `on_event`，看委託回報（`set_on_order`）與 `get_order_results`；條件單狀態看 `ConditionStatus`／`HistoryStatus`。

### 8. 「條件單期貨夜盤不生效」

v2.2.0 文件明確列出：以下三類條件單**不支援期貨夜盤**：
- 分時分量
- 移動鎖利
- 時間觸發條件

→ 這三類只能掛日盤。夜盤要用條件單，改用價量觸發的單一／多條件單（含附停損停利；官方未列為夜盤不支援，使用前先在測試環境確認），`market_type` 設 `FutureNight`／`OptionNight`；寫法見 `conditional-orders.md`「期貨/選擇權夜盤支援限制」。

### 9. 「TPSLOrder 在 C# 報參數錯誤」

v2.2.0 新增 `trigger` 參數。
- C# **預設值要傳 `null`**（不像 Python/JS 可省略）
- 若不需要設 trigger，傳 null 而不是省略

```csharp
// ✅ 正確（官方範例：建構子最後一個參數 trigger 傳 null）
new TpslOrder(TimeInForce.Rod, ConditionPriceType.Limit, ConditionOrderType.Stock, "85", "85", null)

// ❌ 不要省略最後一個 trigger 參數（官方註明 C# 使用預設值須填入 null）
```

### 10. 「FutOptTpslOrder 在 C# 也要傳 trigger」

同樣 v2.2.0 加的。期貨條件單的 `FutOptTpslOrder` 也新增 `trigger`，目前**尚無具體功能**但 C# 仍要傳 `null`，Python/JS 可忽略。

### 11. 「圈款／圈券呼叫不到或一直被拒」

| 可能原因 | 確認方式 | 解 |
|---|---|---|
| SDK 版本太舊 | 版本 < v2.2.9 | 這組是 **v2.2.9 新增**，升版 |
| 打錯入口 | 寫成 `sdk.accounting.reserve_cash` | 入口是 **`sdk.stock`** |
| 超出服務時段 | 現在是否為交易日 08:00 ～ 14:30 | 申請類（圈款／圈券）時段外會被後端拒絕；查詢類不受限 |
| 電子集保約定未簽署 | 帳戶前置狀態 | 未完成簽署會被後端拒絕 |
| API 金鑰權限不足 | 金鑰是否勾選**「證券業務」權限** | 這組的申請與查詢都需要這項權限 |
| 圈款被拒、交割銀行不是台北富邦銀行 | 帳戶的交割銀行 | 圈款限交割銀行為台北富邦銀行的帳戶 |

⚠️ 排查時**不要反覆重送申請試錯**——這組作業沒有取消介面，重送會實際重複執行。詳見 `reserve-transfer.md`。

### 12. 「盤後籌碼（三大法人／集保／董監）查回空陣列或 400」

| 可能原因 | 確認方式 | 解 |
|---|---|---|
| SDK 版本太舊 | 版本 < v2.4.0（`ownership` 底下沒有這三個 method） | 這三支是 **v2.4.0 新增**，升版 |
| 查詢區間 ≥ 1 年 | 回 `400` | 單次查詢 `from`～`to` 須**小於 1 年**，拆多次查 |
| 只給 `from` 或 `to` 其一 | `tdcc_distribution`／`director_holdings` 會**視同單日（月）查詢** | 集保單日不落在公布基準日（多為週五）就回 `data: []`——想查區間就 `from`／`to` 都給 |
| 該股當日無法人進出 | `institutional_trades` 只在有法人交易的日子才有一筆 | 屬正常行為，不是資料缺漏 |
| 代號不存在或該代號無此類資料 | 回 `200` ＋ `data: []`（**不回 404**） | 檢查代號；此時回應的 `type`／`exchange`／`market` 是預設值，不代表該代號真實屬性 |

### 13. 「裝不起來／升級後版本沒變／新功能用不了」（安裝與升級）

| 可能原因 | 確認方式 | 解 |
|---|---|---|
| 用 pip 裝的版本是舊的 | `fubon_neo.__version__` 比官網下載頁的版號舊，新功能的 method 不存在 | 先跑 `pip install -U fubon-neo`（已裝過舊版時，不加 `-U` 不會升級；2026-11-12 查核：PyPI 與官網下載頁同為 2.5.0）。升級後仍比官網舊，就到官網下載頁抓對應平台的 `.whl` 本地安裝（`upgrade-guide.md`） |
| 從 npm 公開 registry 裝 | `package.json` 依賴不是 `file:` 開頭 | **官方的 Node.js 安裝方式是以 `file:` 指向官網下載的 `.tgz`**，registry 上的同名套件不在官方文件列出的安裝方式內、版本可能與官網不同——改用 `file:` 指向官網下載的 `.tgz` 重裝 |
| 裝進了別的 Python 環境 | `pip show fubon-neo` 的 `Location` vs 執行程式的直譯器 | 用 `python -m pip install fubon-neo`（或 `<whl 檔路徑>`）裝進正確環境 |
| Node 舊版殘留 | `npm list fubon-neo` 版本沒變 | 更新 `file:` 路徑後刪 `node_modules` 與 lock 檔重裝 |
| C# NuGet 來源仍指舊檔 | 專案套件版本沒變 | 本機 NuGet 來源換成新版 `.nupkg` 再更新套件 |
| 升了版但新 method 不存在 | 版本確認指令（`language-version-matrix.md`） | 先確認 `__version__` 真的是新版，再對照版本門檻表 |
| Linux ARM64 主機裝不上 | `uname -m` 回 `aarch64`，`pip` 報 `is not a supported wheel on this platform` | 拿到的是 x86-64 包或舊版——直接 `pip install fubon-neo`，pip 會自動挑 aarch64 安裝包；用官網下載的話，官網下載頁現行版有 **Linux Arm64** 的 Python 包，抓 `manylinux_2_17_aarch64` 那個 |
| Android／Termux 裝不上 | `pip` 報 `is not a supported wheel on this platform` | 不在支援平台內：Linux Arm64 包需要 glibc，Android 沒有——改用 Linux Arm64 主機（`language-version-matrix.md`） |
| Jupyter／VS Code notebook 裡 `pip install` 那行報錯，或裝完 import 不到 | 在 notebook cell 直接寫 `pip install ...` | 改用 `%pip install fubon-neo`（用官網 whl 時是 `%pip install <whl 檔路徑>`），才能確定裝進目前的 kernel（`upgrade-guide.md`「在 Jupyter／VS Code notebook 裡安裝」） |

### 14. 「改單 TypeError」「批次被擋」「複式單被拒」

| 訊息／現象 | 原因 | 解 |
|---|---|---|
| `TypeError: argument 'order_res': 'OrderResult' object cannot be converted to 'ModifyPrice'`（或 `ModifyQuantity`） | 把委託結果直接傳給 `modify_price`／`modify_quantity` | 先 `make_modify_price_obj`／`make_modify_quantity_obj`（期權 `make_modify_lot_obj`）包成改單物件再傳（證券、期權都一樣） |
| 改量回 `[164]證券減量使用剩餘數量大於有效單位數量`，回報 `status=29` | 改量只能減少：填的改後數量沒有讓委託量變少（等於或大於目前有效委託量，常見於委託已部分成交後仍沿用舊數字；台股、期貨都不能加量） | 重新查 `get_order_results` 取得目前的 `after_qty`（期權 `after_lot`）與已成交量，再依改量規則填更小的數（`api-quick-reference.md`「改單 / 刪單」）；要加量就另下一筆新單 |
| `Exceeded the maximum limit for batch orders per order. … Max of 30 orders.` | 一批超過 30 筆，整批都沒送出 | 切成每批 ≤30 筆（`batch-orders.md`） |
| 批次下單回傳每筆 `status=4`、`order_no` 是 `None` | 正常：批次回傳只代表受理 | 看主動回報或 `get_order_results` 拿委託書號與結果 |
| `batch_order_lists` 回 `is_success=False`、`查無任何資料` | 當天沒有批次單，不是錯誤（證券各版本、期權 v2.4.0 以前如此；**期權 v2.5.0 起改回 `True`＋空清單**） | 程式判斷沒資料時別只看 `is_success`，也要接受空清單 |
| 期權批次回傳 `seq_no` 是空字串、`user_def` 查回來被截短 | 期權批次回傳不給流水號；期權 `user_def` 查詢回來只剩前 6 字元（2026-10-08 官方測試環境實測，SDK v2.4.0；官方參數表寫最長 10 個字元） | 標記用 ≤6 字元，靠 `user_def` 對應 |
| 期權批次方法丟 `pyo3_runtime.PanicException`、程式整個中斷（`except Exception` 接不住） | 傳了空清單（篩選後沒有符合的單） | 呼叫前先檢查清單非空；證券空清單則回 `is_success=False`，刪單反而回 `True` |
| 複式單 `商品輸入錯誤[8481722]` | 兩腳順序錯了（例：期貨跨月把遠月放腳 1） | 照 `combo-orders.md` 腳序表對調兩腳再送 |
| 選擇權組合 `委託條件錯誤(ORDER-CONDITION)(後檯)[8482027]`、`status=90` | 選擇權組合用了 ROD | 改 IOC 或 FOK |
| `ImportError: cannot import name 'TPSLOrder' from 'fubon_neo.sdk'`（或 `FutOptTPSLOrder`）；`No module named 'fubon_neo.enums'`／`'fubon_neo.order'` | 停損停利物件不在 `fubon_neo.sdk`；也沒有 `enums`／`order` 這兩個模組 | 改從 `fubon_neo.constant` import；期權（含股票期貨）用 `FutOptTPSLOrder`／`FutOptTPSLWrapper`，見 `conditional-orders.md`「import 路徑」 |
| `帳號類別錯誤` | 帳號與功能不符：期權功能（含期權條件單、期貨帳務）傳了證券帳號，或反之 | 依 `account_type` 從本次登入回傳的清單取帳號重送 |
| 期權帳務 `query_single_position`／`close_position_record` 回 `is_success=False`、`查無任何資料` | 沒有部位／區間內沒有平倉，不是錯誤——這是 **v2.4.0 以前**的回傳；**v2.5.0 起改回 `True`＋空清單** | 兩種都當成沒有資料處理：`message` 為「查無任何資料」或 `data` 是空清單；其他訊息才當錯誤 |
| `ConditionOrder(...)`／`FutOptConditionOrder(...)` 帶 `user_def` 丟 `TypeError: ... unexpected keyword argument 'user_def'` | 條件單物件沒有 `user_def` 參數 | 用回傳的 `guid` 自建對照表（`conditional-orders.md`「條件單物件沒有 user_def」） |

### 15. 程式結束時出現 `Segmentation fault (core dumped)`（Linux／WSL）

**症狀**：該印的都印了（帳號清單出來、`logout()` 也回 `True`），在程式**最後結束那一刻**才出現 `Segmentation fault (core dumped)`。這是程式結束時背景執行緒收尾順序造成的崩潰，**不影響已經完成的登入、查詢或委託**。若是在登入當下就崩潰，屬於別的問題，請改查版本與安裝檔是否對應平台。

1. **先升級到官網最新版**並確認實際載入的版本（升級步驟見 `upgrade-guide.md`）。
2. 結束前呼叫 `sdk.logout()`。
3. 升級後仍發生、又暫時無法排除時，才在**主程式最後一行**改用 `os._exit(0)` 強制結束：

```python
import os, sys, logging
try:
    main()                      # 你的程式本體
finally:
    sdk.logout()
    logging.shutdown()          # 有用 logging 的話先寫出
    sys.stdout.flush(); sys.stderr.flush()
os._exit(0)                     # 用 0；os._exit(1) 會讓排程器／systemd 判定為執行失敗
```

⚠️ `os._exit` 會**跳過**所有 `finally`、`with` 區塊收尾、`atexit` 註冊的動作與尚未寫出的緩衝（檔案、log），所以必須放在所有收尾**之後**、而且只在程式真的要結束時用；不要放在還在等委託回報的流程裡。

## 常見 Symptom → Cause 速查

| 用戶描述 | 第一個檢查的 |
|---------|-------------|
| 「我什麼訊息都收不到」 | 先做診斷第 0 步（raw_count）分辨沒來 vs 格式錯，再查 callback 註冊順序 + Speed/Normal mode |
| 「訊息有印出來但取值失敗／畫面沒資料」 | message 是 JSON 字串未解析——先 `json.loads`（CRITICAL #10） |
| 「本來有資料，跑一陣子就沒了，也沒斷線」 | 半死連線或資料停止推送（斷流）——`disconnect` 不會觸發，需 watchdog 偵測（websocket-lifecycle.md「半死連線與斷流偵測」）；要斷線重連並重新訂閱，不要只在同一條連線重送 subscribe |
| 「收到第一筆資料就斷線」 | callback 拋例外又沒註冊 `error` 事件，或在 callback 裡直接更新 GUI（第 3 條） |
| 「disconnect 印出 1001 server maintenance」 | close code `1001` 是 WebSocket 標準的 going away（伺服器端關閉連線，例如維護或重啟）——退避後重連並重新訂閱；連線數滿是另一種訊息 `Maximum number of connections reached`（websocket-lifecycle.md「錯誤與斷線訊息」） |
| 「訂了有 subscribed 但永遠沒資料」 | 代號打錯（不存在的代號也回 subscribed，見 websocket-lifecycle.md）；期貨夜盤沒帶 `afterHours: True`；小台是 `MXF` 不是 `MTX` |
| 「連幾次後就連不上了」 | 重連 loop 沒 backoff |
| 「Python 跑得起來但 C# 同樣 code 不行」 | C# 的 dict vs enum 風格差異 |
| 「我升到新版後舊 code 壞了」 | **Python 行情** API 錯誤處理改 Exception（行情那段改用 `try/except FugleAPIError`）；**交易端（下單／帳務）仍是 is_success**，不要一起改 |
| 「斷線重連時終端機出現 ``called `Result::unwrap()` on an `Err` value``、`Handshake not finished`」 | 重建 `FubonSDK` 時交易連線的握手沒完成就被切斷。會不會結束程式依語言而定：Node.js 直接結束、Go 是 `panic`（用 `recover()` 接）、Python／C#／C++ 是接得住的例外——見 `login-flows.md`「建立連線失敗與逾時」；重試要有間隔與上限 |
| 「盤中突然所有呼叫都回 Not Login Error」 | 交易連線已斷（`on_event` 收到 `"300"`）或 API Key 被異動（`"304"`）——照 `login-flows.md`「斷線後恢復」重建 SDK 並重新登入，恢復後先對帳再送單 |
| 「logout 之後再查詢就出錯」 | 登出後不要沿用舊的帳號物件——重新登入後改用新回傳的帳號 |
| 「專案目錄多了 log 資料夾、可以關掉嗎」 | 沒有關閉參數；位置跟著第一次建立 SDK 物件時的工作目錄——`upgrade-guide.md`「執行時產生的 log 檔」 |
| 「我的 Go 程式想做 X」 | 先對照 `language-version-matrix.md` 語言能力表：證券下單（含批次委託）、證券帳務、證券條件單、圈存 Go 都有；行情與期貨選擇權才需要改用 Python／Node.js／C#，證券交易部分可以留在 Go |
| 「2330 訂得到，0050 訂不到」 | symbol 格式 / 是否盤中零股需加參數 |
| 「我的下單沒反應」 | OnEvent / OnOrder callback 有沒有註冊 |
| 「我發 ping 沒收到 pong」 | connect 還沒完成；或 server 真的有問題（少見） |
| 「query_reserves 回傳的東西不能迭代」 | 它回整戶彙總單一物件 `ReserveCashSummary`，不是清單 |
| 「登入說超過連線限制 ==>[10]」 | 交易 session 佔滿——先 `sdk.logout()` 釋放；**不是**行情連線數（行情連線數另有上限，見 websocket-lifecycle.md「連線上限」）|
| 「跑一跑就跳業務系統流量控管」 | 交易端超速，多半是迴圈輪詢帳務（上限 5 / 秒）——改事件驅動或節流 |
| 「我算 300 檔應該只要 1 條連線，卻被拒絕」 | 官方兩頁對 300 的計算單位寫法不同（「300 訂閱數」與「300 檔」）；保守以 **檔數 × 頻道數** 估算，訂 2 個頻道就翻倍，被拒時把多出來的訂閱移到另一條連線（websocket-lifecycle.md「連線上限」） |
| 「集保／董監查特定日期都回空的」 | 只帶單一參數＝單日（月）語意；集保資料只落在公布基準日（第 12 條） |
| 「ownership 沒有 institutional_trades 這個方法」 | 盤後籌碼三端點是 **v2.4.0 新增**，先確認 SDK 版本 |
| 「期貨歷史 K 線回 403」 | 先確認 SDK 版本：官方記載期貨歷史 K 線自 v2.4.0 起提供，舊版請升 v2.4.0+ |
| 「期貨歷史 K 線回 400，訊息 `product must be a 3-letter product code…`」／「KeyError: 'product'」 | 參數是 `product`＋`contractMonth`，不是 `symbol`；`TXFI6` 這類契約代碼不能當 `product`，要拆成 `TXF`＋`202609`（api-quick-reference.md「期貨歷史 K 線」） |
| 「期貨歷史 K 線回 404」 | 查詢區間沒有資料（回 404 而不是空陣列）：非交易日、日／週／月 K 早於 2010 年或分 K 早於 2017-06、當日資料約 17:30 前還查不到、商品代號或契約月份不存在；夜盤歸屬次一交易日。用 try／except 接住，當成「這段沒資料」處理（api-quick-reference.md「期貨歷史 K 線」） |
| 「每天跑一陣子就登不進去」 | `Login()` 每日上限 1,000 次——行情重連迴圈裡別重登（websocket-lifecycle.md）；交易連線斷線的重登要有上限與間隔（login-flows.md「交易連線生命週期」） |
| 「pip install fubon-neo 裝完功能不對／版本很舊」 | 對照 `fubon_neo.__version__` 與官網下載頁版號；落後先跑 `pip install -U fubon-neo`，仍落後就改用官網下載的 `.whl`（第 13 條／upgrade-guide.md） |
| 「`technical.bbands` 沒有這個方法」 | 布林通道的 SDK 方法名是 `technical.bb`，端點路徑也是 `technical/bb/{symbol}`（只有官方文件的頁名與網址叫 `bbands`） |
| 「npm 裝的 fubon-neo 沒有新功能」 | registry 同名套件不是官方文件列出的安裝方式——`file:` 指向官網 `.tgz`（第 13 條） |
| 「升級後 `__version__` 還是舊的」 | 裝錯環境／舊檔殘留——第 13 條逐項排查 |
| 「改價／改量一直 TypeError」 | 沒先包成改單物件——第 14 條 |
| 「批次下單後找不到委託書號」 | 批次回傳只代表受理——看主動回報或 `get_order_results`（第 14 條） |
| 「價差單／跨式單一直被拒」 | 腳序錯（`8481722`）或選擇權組合用了 ROD（`8482027`）——第 14 條 |

## 不確定就引導到官方資源

skill 知識涵蓋不到的問題，引導：

1. **官方文件**：對外給最接近的 HTML 頁＋章節關鍵字（路徑見 `official-docs-urls.md`；找不到就給快速上手 https://www.fbs.com.tw/TradeAPI/docs/welcome）；AI 自己查內容時用 https://www.fbs.com.tw/TradeAPI/llms-full.txt 搜對應關鍵字
2. **技術支援**：富邦官方技術支援信箱（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`）


### 刪單失敗：「該筆委託已無剩餘量」

- 意義：後台判定這筆委託沒有剩餘量可刪，例如已全部成交或已被刪除；測試環境也出現過查詢仍是 `status` 10、未成交卻回這個訊息的情況（2026-11-12 官方測試環境實測）。
- 常見情境：成交與你的刪單之間的 race；或 `get_order_results` 的快照落後後台狀態（測試環境尤其常見，`status` 可能仍顯示 10 委託成功）。
- 處理：**以主動回報（`set_on_order`／`set_on_filled`）為準**，收到這個錯誤後重新查 `get_order_results` 確認終態，不要 retry 刪單。