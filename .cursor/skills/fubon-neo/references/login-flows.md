# 登入方式對照

## 目錄

- [3 種登入方式快速比較](#3-種方式快速比較)
- [1. 傳統憑證登入（pfx）](#1-傳統憑證登入pfx)
- [2. API Key 登入（v2.2.7+）](#2-api-key-登入v227)
- [3. 網頁憑證匯出登入（v2.2.8+，預設推薦）](#3-網頁憑證匯出登入v228預設推薦)
- [交易連線生命週期（連線、事件代碼、斷線重登、登出）](#交易連線生命週期連線事件斷線重登登出)
- [登入後驗證 + 多帳號處理](#登入後驗證)
- [常見登入錯誤](#常見登入錯誤)

## 3 種方式快速比較

fubon-neo 支援 3 種登入方式，**版本門檻不同**。

| 方式 | 最低版本 | 適用情境 | 登入時要帶 |
|------|---------|---------|--------|
| 網頁憑證匯出（**預設推薦**） | **v2.2.8+** | 新用戶預設：在 docs/key 網頁申請＋匯出憑證（.p12），免裝憑證工具、免 Windows | 登入 ID＋登入密碼＋憑證與憑證密碼 |
| 傳統憑證（pfx，TCEM） | 全部版本 | SDK < v2.2.8，或已有憑證 e 總管（Windows 程式）申請的憑證 | 登入 ID＋登入密碼＋憑證與憑證密碼 |
| API Key | **v2.2.7+**（C++ **v2.5.0+**） | 取代登入密碼（登入 ID 仍要帶）；仍需憑證 | 登入 ID＋API Key＋憑證與憑證密碼（官方：API Key 提供更高的安全性與靈活性，選擇性啟用） |

→ **憑證來源預設引導 https://www.fbs.com.tw/TradeAPI/docs/key（網頁申請＋匯出），不要預設引導憑證 e 總管（TCEM）**；TCEM 僅在 SDK < v2.2.8 無法升級時作為 fallback。

> ⚠️ **憑證的真正作用 = 對送出的請求（含下單）做簽章**。憑證在登入時掛上，行情與下單本身不各自要憑證。實際有**兩條登入路徑**：
>
> | method | 參數 | 憑證 | 行情 | 下單 |
> |---|---|---|---|---|
> | `login` | id + 密碼 + cert | **必填** | ✅ | ✅ 簽章 |
> | `apikey_login` | id + api_key + cert | **必填**（登入時與 `login` 一樣驗證憑證） | ✅ | ✅ 簽章 |
>
> 重點：
> - **API Key ≠ 取代憑證**。`apikey_login` 的 api_key 取代的是登入密碼，並帶有權限範圍（scope）；下單一樣靠憑證簽章。「只想拿行情」也得交憑證。
> - 兩種登入方式（`login` / `apikey_login`）下單都需備妥憑證。

## 1. 傳統憑證登入（pfx）

### 事前準備
1. 富邦帳戶（證券或期貨）
2. 簽署 API 使用風險暨聲明書
3. 申請憑證並取得憑證檔——**預設走網頁申請＋匯出（.p12，見第 3 節，v2.2.8+）**；SDK < v2.2.8 才用憑證 e 總管（TCEM，Windows 程式，產出 .pfx、存於 `C:\CAFubon\登入ID\`）

### 程式碼

```python
from fubon_neo.sdk import FubonSDK

sdk = FubonSDK()
accounts = sdk.login(
    "Your ID",              # 登入 ID
    "Your password",        # 登入密碼
    "Your cert path",       # 憑證檔路徑（網頁匯出 .p12 / TCEM .pfx 皆可）
    "Your cert password"    # 憑證密碼（v1.3.2+ 可省略，使用預設密碼）
)
```

```javascript
const { FubonSDK } = require('fubon-neo');
const sdk = new FubonSDK();
const accounts = sdk.login("Your ID", "Your Password", "Your Cert Path", "Your Cert Password");
```

```csharp
using FubonNeo.Sdk;
var sdk = new FubonSDK();
var result = sdk.Login("Your ID", "Your Password", "Your Cert Path", "Your Cert Password");
```

### 注意事項
- 憑證檔（.p12/.pfx）絕不可上 git，加 `.gitignore`
- 憑證會過期（過期後登入回 `Cert Expired`），到期要重新申請；到期日可看網頁匯出的檔名，或用下方「憑證到期提醒」的方法從憑證檔讀出
- 憑證 CN 必須對應到登入 ID

#### 憑證到期提醒（SDK 沒有查詢效期的方法）
- SDK 沒有提供查詢憑證到期日的方法；憑證過期時登入直接失敗，回傳訊息為 `Cert Expired`。
- 網頁匯出的 `.p12` 檔名就帶到期日（`身分證字號_YYYYMMDD.p12`）。
- 也可以在程式裡自己讀憑證檔的到期時間做提醒（只讀本機檔案，不連線）：

```python
# pip install cryptography
import os
from datetime import datetime, timezone
from cryptography.hazmat.primitives.serialization import pkcs12

p12_pass = os.environ["FUBON_CERT_PWD"]               # 憑證密碼放環境變數，不要寫死在程式碼裡
with open("/path/to/cert.p12", "rb") as f:
    _, cert, _ = pkcs12.load_key_and_certificates(f.read(), p12_pass.encode())
expires = cert.not_valid_after_utc        # 較新版的 cryptography 才有；沒有這個屬性時改用 not_valid_after
days_left = (expires - datetime.now(timezone.utc)).days
if days_left <= 30:
    print(f"憑證將於 {expires.astimezone():%Y-%m-%d} 到期（剩 {days_left} 天），請至金鑰申請及管理頁重新申請")
```

- 命令列（憑證密碼放在環境變數 `P12_PASS`）：`openssl pkcs12 -in cert.p12 -nokeys -passin env:P12_PASS | openssl x509 -noout -enddate`（OpenSSL 3 若回報不支援憑證檔的加密演算法，加上 `-legacy` 再試）。
- 憑證密碼改用環境變數或系統金鑰圈保存。

## 2. API Key 登入（v2.2.7+）

### 事前準備
1. 申請 API Key：https://www.fbs.com.tw/TradeAPI/docs/key
2. API Key 是以自己的登入 ID 登入金鑰頁後申請，`apikey_login` 時要連同該登入 ID 一起帶；可設 scope（限制能呼叫的 API）

### 程式碼

✅ 參數的順序與意義五語言相同，方法名的大小寫依語言而異（見下方「語言慣例」；**C++ 的 `apikey_login` 自 v2.5.0 起才有**，C++ 用舊版請先升級）。Python 的 API Key 登入用 `apikey_login`（仍需憑證做簽章）：

```python
from fubon_neo.sdk import FubonSDK

sdk = FubonSDK()

# API Key + 憑證（一般交易用，仍需憑證做簽章）
accounts = sdk.apikey_login(
    "Your ID",            # 登入 ID
    "Your API Key",       # 金鑰頁申請的 API Key
    "Your cert path",     # 憑證檔路徑（.p12/.pfx）
    "Your cert password"  # 憑證密碼（optional）
)
```

對照（同一個 SDK 物件可用的登入 method）：

| method | 參數 | 說明 |
|--------|------|------|
| `login` | `(personal_id, password, cert_path, cert_pass?)` | 傳統憑證 |
| `apikey_login` | `(personal_id, api_key, cert_path, cert_pass?)` | API Key + 憑證 |

→ 語言慣例（官方文件各語言頁）：API Key 登入在 Python 與 C++ 是 `apikey_login`，Node.js 是 `apikeyLogin`，C# 與 Go 是 `ApikeyLogin`。語意一致，其他方法的確切大小寫查 `library/{lang}/` 對應頁。
→ 仍建議用戶優先看官方下載頁提供的範例程式，並對照自己安裝的版本：https://www.fbs.com.tw/TradeAPI/docs/download/download-sdk

### 適用情境
- ✅ 想用 scope 限制權限（api_key 帶 scope，如只給行情、不給下單）
  - ⚠️ 委託與成交查詢（`get_order_results`、`order_history`、`filled_history`）屬於「下單」權限；只開「帳務」查不到委託與成交，目前無法開「只查不下」的 Key（見 `inventory-reconcile.md` 第 5 節）
- ⚠️ `apikey_login`：仍需備妥憑證——api_key 取代帳密、**不取代憑證**；行情與下單都要憑證
- method 名以 SDK 實際 binding 為準（Python／C++ `apikey_login`、Node.js `apikeyLogin`、C#／Go `ApikeyLogin`）

### 修改或停用 API Key 之後
- 正在使用**該把** Key 的連線會收到 `on_event` 代碼 `304`（內容標示是修改或停用），並被強制登出；其他 Key 的連線不受影響（v2.2.8 起；v2.2.7 是任一 Key 異動全部登出）。
- 收到 `304` 後的處理同斷線：`logout()` → 重建 `FubonSDK` → 重新登入（Key 已停用就要換新 Key），見下方「交易連線生命週期」。
- 修改 IP 限制等設定後，是否每一種修改都會立即觸發 `304`，官方未載明；**改完設定建議主動重新登入一次**，讓新設定確實套用，再確認新 IP 登入正常。
- 想用程式確認這把 Key 實際有哪些權限（例如確認證券下單權限是關的），見 `inventory-reconcile.md` 第 5 節「用程式確認目前這把 Key 的權限」。

## 3. 網頁憑證匯出登入（v2.2.8+，預設推薦）

**新用戶申請憑證的預設路徑**：直接在富邦網頁申請＋匯出憑證檔，不需安裝憑證 e 總管（TCEM），匯出後可用於 API 登入。

### 流程（https://www.fbs.com.tw/TradeAPI/docs/key ）
1. 升級 SDK 到 v2.2.8+（官方：「2.2.8 版起，可於本頁登入後匯出憑證，以支援跨平台使用。」）
2. 在網頁輸入身分證字號與電子平台密碼，收取 OTP 驗證後申請網頁版憑證
3. 申請完成後在同一頁匯出憑證（也可順帶新增 API Key）
4. 系統提示輸入憑證密碼時，輸入登入 ID（官方預設）

### 匯出檔說明
- 匯出下載的憑證檔為 **`.p12`**（檔名格式：`身分證字號_憑證到期日.p12`）（實際匯出檔，2026-07-29；官方文字說明未載明副檔名）；與 TCEM 產出的 `.pfx` 同為 PKCS#12 格式，SDK 的憑證路徑參數兩者皆可用，不挑副檔名
- 全程在瀏覽器完成——**macOS / Linux 用戶不需 Windows 環境**（TCEM 是 Windows 程式），這是預設推薦此路徑的主因之一
- 匯出檔名含憑證到期日；也可以用第 1 節「憑證到期提醒」的方法從憑證檔讀出

### 程式碼
（同傳統憑證登入，只是憑證來源改為網頁匯出版，路徑指向 `.p12` 檔）

## 交易連線生命週期（連線、事件、斷線重登、登出）

> 這一節講的是**交易連線**（登入、下單、帳務、委託回報走的那條）。行情 WebSocket 是另一條連線，斷線處理方式不同，見 `websocket-lifecycle.md`「斷線重連」；兩者不要混用。

| | 交易連線 | 行情 WebSocket |
|---|---|---|
| 何時建立 | `FubonSDK()` 建立物件時 | `ws.connect()` 時 |
| 斷線通知 | `on_event` 收到代碼 `"300"` | 行情 client 的 `disconnect` 事件 |
| 斷線後恢復 | `logout()` → 重建 `FubonSDK` → 重新註冊 callback → **重新登入** | 退避後 `disconnect()` 再 `connect()` → 重新訂閱，**不需要重新登入** |
| 心跳 | `FubonSDK(間隔秒數, 容許次數)`，預設 30 秒／2 次 | SDK 每 30 秒自動 ping；Python／Node.js 另有內建健康檢查 |
| 會不會用掉每日登入次數 | 會（每次重登都算 `Login()` 每日 1,000 次） | 不會 |

### A. 連線何時建立、連到哪裡

- 交易連線在**建立 `FubonSDK()` 物件時就連上**，不是登入時才連。正式環境為 `wss://neoapi.fbs.com.tw/TASP/XCPXWS`（網址未另指定埠號，即 `wss://` 的標準埠 443），測試環境為 `wss://neoapitest.fbs.com.tw/TASP/XCPXWS`；登入、帳務、下單、委託回報與心跳都走這一條。
- 憑證在本機讀取與檢查，不另外連線。
- 啟用行情時，`init_realtime()` 會向行情服務取得授權，`ws.connect()` 再建立行情 WebSocket——這兩步連的是行情服務，主機清單官方文件未列出。公司防火牆需要完整白名單時，請洽富邦官方技術支援管道。

### B. 心跳參數：`FubonSDK(30, 2)` 是什麼意思

- 第一個數字＝每幾秒送一次心跳（ping），第二個＝連續幾次沒回應就判定斷線；不帶參數即為 30／2（v2.2.1 起可自訂）。
- 從最後一次正常通訊到判定斷線，大約要「間隔 × 次數」（預設約 1 分鐘）；這段期間每漏一次先收到一次 `301`，達到次數才收到 `300`。
- 官方建議**不要小於預設值**，以免網路壅塞時誤判斷線。
- 各語言寫法：

| 語言 | 預設 | 自訂 |
|---|---|---|
| Python | `FubonSDK()` | `FubonSDK(300, 3)`；關鍵字為 `pong_inteval`、`missed_count`、`url`（拼字照 SDK） |
| Node.js | `new FubonSDK()` | `new FubonSDK(300, 3)` |
| C# | `new FubonSDK()` | `new FubonSDK(300, 3, "wss://neoapi.fbs.com.tw/TASP/XCPXWS")`（官方 C# 範例自訂時三個參數都帶，建議照做） |

### C. 事件代碼（`set_on_event`）

- callback 收兩個參數：**代碼（字串）** 與說明文字。⚠️ 代碼是字串 `"300"`，用整數 `300` 比對永遠不成立。
- 官方範例是登入成功後才註冊 callback；想在 log 留下登入過程中的事件（例如 `200`），可以在**建立物件後、登入之前**就註冊 `set_on_event`（2026-11-12 官方測試環境實測：Python、Node.js、C#、Go 以這個順序註冊都收到 `200`）。

| 代碼 | 說明文字（`100`、`200`、`300`、`302` 為 2026-11-13 官方測試環境實測） | 意義 | 程式該怎麼做 |
|---|---|---|---|
| `100` | connected | 連線建立 | 發生在建立物件當下，早於 callback 註冊；2026-11-12 官方測試環境實測，Python、C#、Go 仍會收到，Node.js 沒有收到。收不到不影響後續使用 |
| `200` | logged in | 登入成功 | — |
| `201` | 警示內容 | 登入警示（例如密碼久未變更） | 記錄即可；登入照常成功（見「常見登入錯誤」） |
| `300` | disconnect | 交易連線中斷（網路中斷、伺服器關閉、心跳逾時都是這個） | 走下方「D. 斷線後恢復」 |
| `301` | pong missed | 一次心跳沒回應 | 只記錄；連續達容許次數才會接著收到 `300` |
| `302` | manual disconnect | 自己呼叫 `logout()` 造成的斷線 | **不要**觸發重登 |
| `303` | 登入失敗並斷線 | 登入被拒後連線中斷（官方代碼表所列） | **不要**自動重試登入；先看 `login()` 回傳的 `message` 排除帳密／憑證／Key 問題 |
| `304` | 標示修改或停用 | 使用中的 API Key 被修改或停用，已強制登出 | 停止送單，確認 Key 狀態後重新登入 |
| `400`／`401` | user_def 提醒 | 委託單 `user_def` 超長被截斷／含無效字元被清空（委託仍會送出） | 修正 `user_def` |
| `500` | error | 錯誤 | 記錄 |

**斷線歸因**：交易端只提供上表的代碼與文字，**不提供底層的 close code／原因**。實務上可用「`300` 之前有沒有先收到 `301`」判斷：有 → 心跳逾時（偏網路品質）；沒有、直接 `300` → 伺服器端關閉或連線瞬間中斷。建議 log 至少記：時間（毫秒）、哪一條連線（交易／行情、哪個帳號）、事件代碼與文字原文、`300` 前最後一次收到回報或心跳的時間、重新登入第幾次與回傳訊息原文。

### D. 斷線後恢復（收到 `300`）

SDK **不會**自動重連、也不會自動重新登入（公開介面沒有 `reconnect` 方法）；斷線後所有交易呼叫都會回 `Not Login Error`。步驟如下（依官方「斷線重連」範例整理；官方範例是登入成功後才重新註冊 callback，下方步驟與範例程式改在登入前註冊，兩種順序擇一即可）：

1. 舊物件 `logout()`（關掉舊連線）
2. 建立**新的** `FubonSDK()`
3. **重新註冊所有 callback**（新物件不會沿用舊的註冊；註冊時機見上方「C. 事件代碼」）
4. 重新登入
5. 有用行情的話：行情連線也要跟著重建——建議舊物件底下的行情連線先 `disconnect()`，再在新物件上 `init_realtime()` → `connect()` → 重新訂閱（官方交易重連範例只在這一步留了行情重連的位置，沒有寫細節）
6. 恢復送單前先用 `get_order_results` 對帳（斷線期間的委託／成交回報，重新連線後**不會補送**——依富邦官方技術支援的說明，如有異動以富邦公告為準）

```python
import threading, time
from fubon_neo.sdk import FubonSDK

MAX_RETRY = 5
relogin_needed = threading.Event()
sdk, accounts = None, None

def on_event(code, content):
    print('[event]', code, content)          # 代碼是字串
    if code == "300":                         # 交易連線中斷
        relogin_needed.set()                  # 只通知，重登交給另一條執行緒
    elif code == "304":                       # API Key 被修改或停用
        print('API Key 異動已被強制登出：請確認 Key 狀態後再重新登入')

class LoginRejected(Exception):
    pass

def build_and_login():
    global sdk, accounts
    new_sdk = FubonSDK()                       # 建立時就連線；連線失敗會丟例外
    new_sdk.set_on_event(on_event)             # 新物件要重新註冊所有 callback（這裡放在登入前；官方範例是登入成功後才註冊）
    new_sdk.set_on_order(on_order)
    new_sdk.set_on_order_changed(on_order_changed)
    new_sdk.set_on_filled(on_filled)
    res = new_sdk.apikey_login(USER_ID, API_KEY, CERT_PATH, CERT_PASS)
    if not res.is_success:
        new_sdk.logout()                       # 登入失敗時也先關掉這條連線
        raise LoginRejected(res.message)
    sdk, accounts = new_sdk, res

def relogin_worker():
    while relogin_needed.wait():
        relogin_needed.clear()
        try:
            sdk.logout()                       # 舊物件先登出（重複呼叫無害）
        except Exception as e:
            print('logout 例外：', e)
        for i in range(1, MAX_RETRY + 1):
            try:
                build_and_login()
                print('重新登入成功：先對帳（get_order_results）再恢復送單')
                break
            except LoginRejected as e:
                print(f'登入被拒：{e}——不自動重試（帳密、憑證或 Key 有誤時重試也不會成功，連續輸錯密碼還可能導致帳號被鎖），通知人工處理')
                return
            except Exception as e:             # 建立連線失敗等暫時性錯誤才重試
                print(f'重新登入第 {i} 次失敗：{e}')
                time.sleep(min(60, 5 * 2 ** (i - 1)))   # 5、10、20、40、60 秒
        else:
            print('重新登入失敗達上限：停止自動恢復並通知人工處理')
            return

build_and_login()
threading.Thread(target=relogin_worker, daemon=True).start()
```

- 重試**要有上限與間隔**：每次重登都計入 `Login()` 每日 1,000 次；**登入被拒（帳密、憑證、Key 錯）不要自動重試**（重試也不會成功，連續輸錯密碼還可能導致帳號被鎖；鎖定規則以富邦官方技術支援的答覆為準），只對建立連線失敗這類暫時性錯誤重試。
- `301` 只是警告，不要一收到就重登；`302` 是自己登出，也不要重登。
- 這裡的「斷線要重新登入」只針對交易連線；**行情 WebSocket 斷線照 `websocket-lifecycle.md` 只重連不重登**。

### E. 建立連線失敗與逾時

- **建立 `FubonSDK` 時就可能失敗**（還沒登入）：錯誤訊息會帶出原因，例如 `HTTP error: 500 Internal Server Error`、`WebSocket protocol error: Handshake not finished`（連線握手還沒完成就被切斷）。此時**還沒送出帳號資料**，不是帳號被封鎖、也不是密碼錯，多半是伺服器端暫時性錯誤或網路問題；`404` 則照 `error-troubleshooting.md`「連線錯誤 404」處理。
- 各語言失敗時的行為不同：

| 語言 | 建立 `FubonSDK` 失敗時 |
|---|---|
| Python | 丟 `ValueError`（訊息含原因），可 `try/except` |
| C# | 丟 `FubonNeo.Sdk.PanicException`，可 `try/catch` |
| Go | 觸發 Go 的 `panic`——在呼叫處用 `defer` 加 `recover()` 接；沒接會結束整個程式 |
| C++ | 丟 `std::exception` 系列的例外，可 `try/catch` |
| Node.js | **直接結束整個行程**（訊息含 `panicked`、`aborting`），`try/catch` 與 `process.on('uncaughtException')` 都接不住——常駐程式請交給 pm2、systemd 等行程管理工具在結束後**間隔一段時間**再重啟，不要設成立即無限重啟 |

- C#、Go、C++、Node.js 失敗時，終端機會先出現一行 ``called `Result::unwrap()` on an `Err` value: …``，後面接原因（例如 `WebSocket protocol error: Handshake not finished`）。這行就是上表那次失敗的訊息，不是另一個錯誤；會不會結束程式，照上表各語言的行為判斷。例如斷線後重建 `FubonSDK` 的那一步。（上表為官網 v2.5.0 實測）
- 重試原則：SDK 不會自動重試。要重試請**間隔遞增、設上限**（例如 5、10、20、40、60 秒，最多 5 次），不要寫成立即無限重試。
- **沒有逾時**：伺服器維護或無回應時，`FubonSDK()` 與登入可能**一直等下去**；目前無法用 SDK 事先得知是否在維護，維護資訊請留意富邦官方公告。
- 需要逾時保護時：⚠️ **Python 不能用執行緒加 `join(timeout)`**——這兩個呼叫等待期間，同一個 Python 行程的其他執行緒也會一起停住。請把交易程式放在**子行程**裡，由主行程（或 systemd、排程器）監看是否在時限內完成登入：

```python
import multiprocessing as mp

def trading_main(ready):
    from fubon_neo.sdk import FubonSDK
    sdk = FubonSDK()
    res = sdk.apikey_login(USER_ID, API_KEY, CERT_PATH, CERT_PASS)
    if not res.is_success:
        sdk.logout()
        return
    ready.set()
    ...                                    # 之後的交易程式

if __name__ == '__main__':
    ready = mp.Event()
    p = mp.Process(target=trading_main, args=(ready,))
    p.start()
    if not ready.wait(60):                 # 60 秒內沒完成登入
        p.terminate(); p.join()            # 視為服務暫停或連線異常：間隔一段時間再重試
```

### F. 登出 `logout()`

- 會關閉交易連線並清除本機的登入狀態與帳號資訊；回傳 `True`（C# 回 `bool`）。**可以重複呼叫**，每次都回 `True`、不會丟例外（2026-12-04 官方測試環境實測，Python）。
- 建立物件時連線就已經開了，所以**登入失敗或逾時也建議呼叫 `logout()`** 關閉這條連線，避免留下沒用到的連線（官方連線數上限為 10，超過時登入回 `超過本應用程式連線限制==>[10]`）。
- 登出後舊的帳號物件不能再用：再拿它呼叫查詢會回 `帳號類別錯誤`（2026-12-04 官方測試環境實測）；重新登入後請改用新回傳的帳號。
- 錯誤訊息對照：`Not Login Error`＝連線已斷（`300`）或 Key 被異動（`304`）後還在呼叫；`帳號類別錯誤`＝登出後沿用舊帳號物件（或帳號類型用錯，例如證券帳號呼叫期權功能）。
- Node.js：登出後已註冊的 callback 不再拖住事件迴圈，程式可自然結束。

## 登入後驗證

### 確認登入成功

```python
accounts = sdk.apikey_login(...)
if accounts.is_success:
    print("登入成功，帳號列表：", accounts.data)
else:
    print("登入失敗：", accounts.message)
```

> 登入（`login()`／`apikey_login()`）跟下單、帳務一樣，官方文件寫的是回結果物件：失敗時 `is_success=False`＋`message`，不丟例外（會丟例外的是建立 `FubonSDK` 失敗，見上方「E. 建立連線失敗與逾時」）。改用例外處理的只有行情 API（官方：2.2.4 版起 Python 行情 Web API 改用 Exception 回報；2.2.6 版起 `FugleAPIError` 可直接 `from fubon_neo.sdk import FugleAPIError` 匯入；見 SKILL.md CRITICAL #4）。

### 多帳號處理
一個登入 ID 可能有多個帳號。`login()`／`apikey_login()` 回傳的清單只有國內證券（`account_type == "stock"`）與期貨選擇權（`"futopt"`）帳號，範圍說明見下方「帳號清單的範圍」；後續下單要指定 `account` 物件。

⚠️ **官方文件沒有保證帳號清單的順序，不要假設 index**——直接取 `accounts.data[0]` 當證券帳號，萬一第一個是期貨選擇權帳號，委託會下錯帳戶。一律依 `account_type` 過濾：

```python
# 依 account_type 過濾出正確帳號（'stock' = 證券、'futopt' = 期貨期權）
stock_account  = next(a for a in accounts.data if a.account_type == 'stock')
futopt_account = next((a for a in accounts.data if a.account_type == 'futopt'), None)

# 下單時傳對應 account
sdk.stock.place_order(stock_account, order)
if futopt_account:  # 沒有期貨帳戶時為 None
    sdk.futopt.place_order(futopt_account, futopt_order)
```

清單裡同一種類型有不只一個帳號時（例如不同分公司），`next(...)` 只會取到第一個；要指定帳號時，用 `branch_no` 加 `account` 比對。帳號類型給錯（例如期權條件單傳證券帳號）會回 `帳號類別錯誤`，不會送出。

#### 帳號清單的範圍
- 清單在登入時隨登入回應一次取得，登入後 SDK 不會再向伺服器重查；帳戶狀態有異動（例如剛完成簽署）要重新登入才會反映。
- 只包含國內證券（`stock`）與期貨選擇權（`futopt`）帳號；**官方文件沒有複委託（海外股票）的帳務查詢與下單 API**。融資融券用證券帳號下單（`order_type` 選 `Margin`／`Short`），不是另一個帳號。
- 尚未完成「API 使用風險暨聲明書」簽署（或簽署還沒生效）時，清單裡不會有可用的帳號；名下完全沒有可用帳號時，登入回 `身分驗證成功。若您已簽署API風險聲明書，權限將於隔日自動開通。…`（見下方「常見登入錯誤」）。證券與期貨選擇權的聲明書分開簽（見 `prepare.md`「簽署 API 使用風險暨聲明書」）；只簽一邊時清單是否只出現那一邊的帳號，官方未載明，請以實際回傳的清單為準。
- 伺服器是否另外依 API Key 的設定篩選帳號，官方未載明；請以實際回傳的清單為準。

#### 跨 session 辨識同一個帳戶
- `Account` 有 `name`、`branch_no`（分公司代碼）、`account`（帳號）、`account_type`（`stock`／`futopt`）四個欄位，**全部是字串**。`branch_no` 是富邦自己的分公司代號（實測為 5 碼），和交易所公布的 4 碼券商分點代號不是同一套編碼，不要拿來直接對照；官方文件沒有提供兩者的對照表。
- 要在資料庫或設定檔裡識別同一個帳戶，用 **`branch_no`＋`account`＋`account_type`** 三個欄位的組合；一律以字串保存，不要轉成數字（避免前導 0 之類的格式被改掉）。
- 這三個值是帳戶本身的資料（官方欄位定義為分公司代號、帳號、帳號類型），不是由 API Key 或憑證產生的。
- 不要用 `name` 或清單順序當識別。
- 分公司異動等帳戶變更後欄位會不會改變，官方未載明。長期保存的對應關係，建議每次登入後比對一次；對不上時由人確認，不要自動挑一個帳號下單。

## 常見登入錯誤

### Error: 憑證讀取失敗
- 路徑錯誤（訊息 `The cert file location my be wrong …`）→ 改用絕對路徑試
- 憑證密碼錯誤 → 憑證密碼跟登入密碼不同，注意分清楚（網頁匯出憑證的預設密碼＝登入 ID）；這種情況的錯誤訊息是 `certificate key error`（2026-12-04 官方測試環境實測，Python）
- 憑證過期（訊息 `Cert Expired`）→ 至金鑰申請及管理頁重新申請；可先用上方「憑證到期提醒」的方法自行預警

### 登入成功，但主控台多印一行密碼久未變更的提示
- 這是**登入警示，不是登入失敗**：登入照常成功、可以正常交易。提示文字會直接印在主控台，同時 `on_event` 收到代碼 `201`（內容就是提示文字）。
- 提示**無法用參數關閉**；變更登入密碼後就不會再出現。API **沒有改密碼的功能**，請透過富邦證券的官方管道變更（方式以富邦官方說明為準）。
- 想在程式裡記錄這類警示，可以在**呼叫登入之前**就註冊 `set_on_event`（官方範例是登入成功後才註冊；註冊時機見上方「C. 事件代碼」）。

### Error: 登入 ID / 密碼錯誤
- 登入密碼就是你現有的**交易帳號密碼**（官方：「您仍可使用現有的交易帳號密碼及憑證登入並使用 API」）；不是憑證密碼（網頁匯出憑證的憑證密碼預設是登入 ID）
- ⚠️ **連續輸錯密碼可能導致帳號被鎖**（鎖定與解鎖規則以富邦官方技術支援的答覆為準）——程式端**不要對登入寫 retry loop**（密碼錯誤時重試不會成功，還可能把帳號鎖住），先到富邦網頁端確認密碼再跑程式

### Error: 連線失敗 / 404
- 被認定為惡意連線（短時間內大量連線）
- → 來信富邦官方技術支援信箱申請解封（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`）

### Error: 無此帳號 / 未開通 API
- 登入回 `身分驗證成功。若您已簽署API風險聲明書，權限將於隔日自動開通。…` → 身分驗證已通過，但名下沒有可用的證券／期貨選擇權帳號：還沒簽聲明書就先簽；已經簽了，確認簽署後有沒有用 `login()`（身分證字號＋登入密碼＋憑證）連正式環境登入過一次（連線測試，見 `prepare.md` 第 6 節），只用 `apikey_login()` 登入過的先改用 `login()` 登入一次，完成後隔一個交易日再登入。這句在 `login()` 與 `apikey_login()` 都會出現，本身不代表連線測試已完成
- API Key 登入若回的錯誤訊息表示帳號尚未完成 API 使用風險暨聲明書簽署，意思同上，帳號尚未開通：還沒簽就先簽；簽了就照上一點用 `login()` 完成連線測試，隔一個交易日再登入；用 `login()` 測過、超過一個交易日仍是同一訊息，請洽富邦官方技術支援管道或營業員確認簽署狀態
- 其他可能原因：沒簽 API 使用風險暨聲明書、帳號未開通 API 服務 → 簽署與開通狀態請來信富邦官方技術支援信箱確認（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`），或洽所屬營業員
