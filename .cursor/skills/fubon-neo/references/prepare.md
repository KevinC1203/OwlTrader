# 前置準備（從開戶到正式下單）

從「零」到「能正式下單」的完整前置流程。對齊富邦官方「交易事前準備」頁，照富邦實況寫。

> 事實來源：富邦官方 `docs/trading/prepare`、`docs/install-compatibility`、`docs/key`（2026-07-08 再查證，含網頁憑證申請＋匯出流程）、`test_environment.zip` 測試環境手冊（2026-07-03 查證）+ `references/login-flows.md`。

---

## ⚠️ 測試環境：有，但不是正式帳戶 paper-trading

富邦官方提供新一代 API 測試環境，免申請：到官方「快速上手」頁的「測試環境」段下載「測試環境說明包」（https://www.fbs.com.tw/TradeAPI/docs/welcome#測試環境 ，下載檔為 `test_environment.zip`），內含測試憑證與「新一代API測試環境手冊」。這個環境可以用來做開發驗證與功能展示，但要清楚標出限制：

- SDK URL：`wss://neoapitest.fbs.com.tw/TASP/XCPXWS`
- v2.2.1+：`FubonSDK(30, 2, url="wss://neoapitest.fbs.com.tw/TASP/XCPXWS")`
- 測試帳號為測試憑證上的 ID；**登入密碼與憑證密碼以官方「新一代API測試環境手冊」所載為準**（隨 `test_environment.zip` 一併提供），本文不轉載。說明包提供的是帳號、登入密碼與憑證，測試環境請用 `login()` 登入（範例見第 7 節）；`scripts/` 的起手腳本不設 `FUBON_API_KEY`、改設 `FUBON_PWD` 就會用 `login()`（`inventory_pnl.py` 在測試環境也登入得了，但測試環境的帳務數字不可信，庫存損益請在正式環境驗證）
- 登入後可做即時行情與下單測試
- 可用兩張反向單測成交（官方測試環境手冊）。建議先用 Reference 單探得參考價（官方手冊：以 reference price 下單就能知道測試環境的參考價），另一邊以**同價 Limit 單**送出
- 探參考價的 Reference 技巧出自官方手冊對證券帳號的說明；期貨選擇權在測試環境建議直接用 Limit 單測試
- 既有庫存每日重設：`2002` 融券 500 張、`2330` 融資 500 張、`2881` 現貨 500 張、`0050` 現貨 500 張
- 測試環境開盤時間：`09:30-19:00`
- 帳務通常不是正確的；共用帳號請善用 `user_def`
- 共用帳號查詢：`get_order_results` 會看到**其他測試者的委託**，你的反向單也可能先與其他測試者的委託成交——用 `user_def` 過濾自己的單（期貨建議 ≤6 字元，見 `api-quick-reference.md`）
- `get_order_results` 只回**當日**委託；前一交易日的委託要用 `order_history` 查（2026-12-04 官方測試環境實測：當日查詢只回當天日期，前一交易日用 `order_history` 查得到）
- 已實現／未實現損益等部分帳務查詢會回錯誤——屬測試環境未開放該功能，**不是程式錯誤**；帳務類驗證請在正式環境進行
- 行情會收到即時報價，但測試環境記錄的商品參考價格不即時更新，會與實際行情有落差；下單價格上下限也依這個參考價控管（參考價何時更新官方未載明，建議每次測試前先確認）
- **盤中零股不適合在測試環境驗證**：`query_symbol_quote(..., MarketType.IntradayOdd)` 在測試環境回「查無任何資料」（2026-10-15 實測，`Fixing` 也一樣），整股的參考價又是未更新的舊值，盤中零股委託會被價格檢核擋下（2026-11-12 官方測試環境實測：2881 以整股可接受的同一價格送盤中零股，回「單價輸入錯誤」），這不是參數寫錯。委託、回報、刪單的流程請先用整股（2881、0050）驗證；盤中零股的價格以正式環境 `query_symbol_quote(..., MarketType.IntradayOdd)` 的參考價與漲跌停為準（正式環境送出即真實委託）。測試環境的狀態可能調整，以實際查詢結果為準。
- 測試環境的開放時段（`09:30-19:00`，官方測試環境手冊）與真實市場不同——**盤別／時段邏輯在測試環境通過，不代表正式環境會過**
- **期貨選擇權**：官方測試環境說明包提供**證券與期貨測試帳號**（官方「測試環境」說明，2026-11-11 查核），可以用來走一遍期權下單、回報、刪單的流程；期權部位、保證金等帳務數字在測試環境不可信（官方測試環境手冊：測試帳號的帳務通常不是正確的）。官方文件沒有提到以正式帳戶進行的模擬交易。

→ 正確說法是：**富邦有測試環境，可測行情、下單、反向單成交；但帳務/庫存/參考價有測試限制，正式帳戶下單仍是真實委託。**

---

## 步驟總覽（ordered）

官方「交易事前準備」列為必要的是開戶、申請憑證、簽署 API 使用風險暨聲明書＋連線測試（下列第 1、2、3、6 步）；第 4、5、7 步是開始寫程式前一併要做的準備：

1. **開立富邦證券帳戶**
2. **申請憑證**（預設走網頁申請＋匯出：https://www.fbs.com.tw/TradeAPI/docs/key ；SDK < v2.2.8 才需 TCEM）
3. **簽署 API 使用風險暨聲明書**（線上）
4. **申請 API Key**（僅 apikey 登入需要；憑證登入可跳過；官方測試環境手冊提供的是登入密碼，測試環境用 `login()`）
5. **下載並安裝 SDK**（依語言）
6. **API 連線測試**（連線測試小幫手（Windows）或直接用 SDK 登入正式環境，二擇一；用 SDK 時建議用 `login()`（身分證字號＋登入密碼＋憑證），理由見第 6 節）。**做完不會馬上開通**：簽署後第一次用自己的帳號登入，回「…權限將於隔日自動開通」是預期結果；隔一個交易日再登入，回傳清單出現自己的帳號才算開通（見第 6 節）
7. **測試環境驗證**（測試帳號登入、行情、下單、反向單成交）——測試環境免申請、用的是官方共用測試帳號，不必等自己的帳號開通，裝好 SDK 就可以先做

各種登入方式的參數與程式碼見 `login-flows.md`。

少了 #2 / #3 任一步，`login()` 會失敗（見 `error-troubleshooting.md` 與 login-flows.md「常見登入錯誤」）。

---

## 1. 開立富邦證券帳戶

- 線上或臨櫃開立富邦證券帳戶（證券／期貨依需求）。
- 登入回傳的帳號清單只包含國內證券（`account_type == "stock"`）與期貨選擇權（`"futopt"`）帳號；**官方文件沒有複委託（海外股票）的帳務查詢與下單 API**。融資融券用證券帳號下單（`order_type` 選 `Margin`／`Short`），不是另一個帳號。後續下單要指定 `account` 物件（見 login-flows.md「多帳號處理」）。

## 2. 申請憑證（預設：網頁申請＋匯出）

- **預設引導用戶到：https://www.fbs.com.tw/TradeAPI/docs/key** —— 在網頁輸入身分證字號與電子平台密碼、OTP 驗證後申請憑證，申請完即可在同一頁匯出憑證（也可順帶新增 API Key）。
- 匯出的憑證可直接用於 API 登入，需 **SDK v2.2.8+**（官方：「2.2.8 版起，可於本頁登入後匯出憑證，以支援跨平台使用。」）。匯出檔為 **`.p12`**（檔名：`身分證字號_憑證到期日.p12`）（實際匯出檔，2026-07-29；官方文字說明未載明副檔名）；全程瀏覽器完成，**macOS / Linux 免 Windows**。
- 系統提示輸入憑證密碼時，輸入登入 ID（官方預設）。
- 網頁匯出憑證失敗時，請洽富邦官方技術支援管道。
- 憑證的作用 = **對送出的請求（含下單）做簽章**；登入時掛上即可，行情與下單本身不各自要憑證（細節見 login-flows.md）。
- 憑證會過期（過期後登入回 `Cert Expired`），到期要重新申請；網頁匯出的檔名含到期日。憑證 CN 必須對應登入 ID。
- **Fallback（僅 SDK < v2.2.8）**：舊版 SDK 無法用網頁匯出的憑證登入，這時才引導「富邦證券憑證 e 總管（TCEM.exe，Windows）」，憑證存 `C:\CAFubon\[登入ID]`（.pfx，檔名含登入 ID）。網頁匯出的 .p12 與 TCEM 的 .pfx 同為 PKCS#12，SDK 不挑副檔名。能升級 SDK 就優先建議升級，不要預設引導 TCEM。

## 3. 簽署 API 使用風險暨聲明書

- 名稱：本文依官方事前準備頁的章節標題稱 **API 使用風險暨聲明書**；登入訊息裡的「API風險聲明書」指的也是這一份。證券帳戶的簽署步驟見官方「交易事前準備」頁「線上簽署」段所附的「線上簽署SOP說明書」（https://www.fbs.com.tw/TradeAPI/docs/trading/prepare#線上簽署 ）。
- **沒簽 → 帳號未開通 API → 登入回「身分驗證成功。若您已簽署API風險聲明書，權限將於隔日自動開通。…」**（同一則訊息後段寫「請先簽署後再重新連線測試，完成後次日開通」：簽署與連線測試都完成後，依訊息於次日開通；超過一個交易日仍未開通的處理見本頁第 6 節與 login-flows.md 常見登入錯誤）。
- **證券與期貨選擇權要分別簽**：期貨選擇權帳戶的聲明書另外簽（官方期貨「事前準備」頁：用手機「富邦e點通」或電腦版「E+」線上簽署）。只簽了證券時，清單會不會只有 `stock` 帳號，官方未載明，請以實際回傳的清單為準；補簽生效後要重新登入，清單才會更新（帳號清單只在登入時取得）。

## 4. 申請 API Key（選用）

- 只有要用 **API Key 登入（v2.2.7+；C++ 需 v2.5.0+）** 才需要；傳統憑證登入（`login`）不需要。
- 可設 scope 限制權限（如只給行情、不給下單）。委託與成交查詢屬於「下單」權限，見 `inventory-reconcile.md` 第 5 節。
- 申請頁：https://www.fbs.com.tw/TradeAPI/docs/key
- ⚠️ `apikey_login` **仍需憑證**——API Key 取代帳密、不取代憑證；行情與下單都要憑證做簽章（見 login-flows.md）。

## 5. 下載並安裝 SDK（依語言）

下載頁：https://www.fbs.com.tw/TradeAPI/docs/download/download-sdk

| 語言 | 最低版本 | 支援 OS | 安裝方式 |
|------|---------|---------|----------|
| Python | 3.8 ~ 3.13（官網下載頁所列；v2.0.1 起停支援 3.7） | Windows（x86-64）／macOS（Arm64、x86-64）／Linux（Arm64、x86-64） | `pip install fubon-neo`（PyPI）；PyPI 版本落後或離線時，用官網下載的 `fubon_neo-<ver>-cp37-abi3-...whl` |
| Node.js | 16+ | Windows（x86-64）／macOS（Arm64、x86-64）／Linux（Arm64、x86-64） | package.json 加 `"fubon-neo": "file://<path>/fubon-neo-<ver>.tgz"` → `npm install` |
| C# | .NET Standard 2.0（建議 .NET Core 3.1+／.NET Framework 4.7.2+） | Windows（x86、x86-64）／macOS（Arm64、x86-64）／Linux（Arm64、x86-64） | `.nupkg` 以 NuGet 安裝 |
| C++ | C++20+ | Windows（x86-64）／macOS（Arm64、x86-64）／Linux（x86-64） | 下載 SDK＋範例，設定 include/lib 路徑 |
| Go | 1.21+ | Windows（x86-64）／macOS（Arm64、x86-64）／Linux（Arm64、x86-64） | 下載 SDK＋範例，設定 `go.mod` 本地模組路徑 |

→ **語言能力差異**：行情訂閱僅 Python / Node.js / C#（Go / C++ 無）。Go / C++ 官方支援範圍為「僅支援證券交易帳務及條件單」（安裝與版本相容性頁），期貨期權請改用 Python / Node.js / C#。完整矩陣見 `language-version-matrix.md`。

## 6. API 連線測試

- 官方必要開通步驟之一（「交易事前準備」把它與聲明書同列必須完成項目），完成方式**二擇一**（官方原文：「直接使用新一代 API 完成一次登入即可（Windows／macOS／Linux 皆可）；Windows 使用者也可下載連線測試小幫手。」）：
  - **連線測試小幫手**（Windows-only，下載為 ZIP）——免寫程式的連線驗證工具。下載處：官方「交易事前準備」頁「連線測試」段（https://www.fbs.com.tw/TradeAPI/docs/trading/prepare#連線測試 ；SDK 下載頁的「連線測試」段也有）。
  - **直接用 SDK 連線登入**——任何平台皆可；macOS / Linux 用戶不需要為此準備 Windows 機器。請用 `login()`（身分證字號＋登入密碼＋憑證）登入：官方簽署 SOP 示範的連線測試就是 `login()`；用 `apikey_login()` 登入算不算完成連線測試，官方沒有寫明。
- **「連線測試」要用你自己的帳號連正式環境**（連線測試小幫手，或 `FubonSDK()` 不帶測試環境網址直接登入）。官方測試環境用的是共用測試帳號，在測試環境登入、下單成功都**不算**開通。簽署後第一次用自己帳號以 `login()` 登入，收到「…權限將於隔日自動開通」這類訊息是預期結果（官方 SOP：第一次登入出現這句，表示已做完連線測試）；隔一個交易日再登入，回傳清單出現自己的帳號才算開通。
- 這句訊息只表示「目前沒有可用的帳號」，`login()` 與 `apikey_login()` 都會出現；只用 `apikey_login()` 登入看到這句，不能當成連線測試已完成。
- 超過一個交易日仍未開通：先確認當初是不是用 `login()` 測試；不是的話，用 `login()` 再登入一次，隔一個交易日再確認。用 `login()` 測過仍未開通，請洽富邦官方技術支援管道（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`）。
- 對應排錯：login-flows.md 常見登入錯誤「無此帳號／未開通 API」。

## 7. 測試環境驗證

Python v2.2.1+ 範例：

```python
from fubon_neo.sdk import FubonSDK

sdk = FubonSDK(30, 2, url="wss://neoapitest.fbs.com.tw/TASP/XCPXWS")
accounts = sdk.login(
    "測試憑證上的 ID",
    "<測試環境手冊所載的登入密碼>",
    "/path/to/test.pfx",
    "<測試環境手冊所載的憑證密碼>",
)
```

測試環境適合驗證的項目：

- 登入成功並列出帳號
- 訂閱即時行情
- 送出委託並收到回報
- 用兩張反向單測成交
- 展示 `user_def` 用來區分共用帳號中的委託

測試環境用 `PriceType.Reference` 下單時，`Order.price` 傳 `None`；傳空字串會被 SDK 擋並回 `Price should be empty`。

不適合拿來證明的項目：

- 真實帳務正確性
- 隔日庫存延續
- 與正式環境完全一致的商品參考價

## 登入方式與程式碼

→ 三種登入方式（憑證 `login` / API Key `apikey_login` / 網頁憑證匯出）的完整參數與程式碼見 **`references/login-flows.md`**，此處不重複。

登入成功後即可下單／訂行情（依語言能力）。

---

## 正式帳戶怎麼安全驗證？

正式帳戶送出的委託會真實進市場。測試環境驗證完成後，正式帳戶仍請用**低風險**方式，並清楚知道**這些都是真實委託**：

- 用極端遠離市價的限價單（幾乎不會成交）觀察委託回報與 callback，測完立即刪單。
- 盤後／非交易時段測連線、登入、查詢類 API（帳務、行情查詢不會成交）。
- 下單前務必設好 `set_on_order` / `set_on_filled` callback，確認回報流程再放量。
- 連線測試小幫手是選用工具、不是必經關卡：非 Windows 用戶直接用 SDK 的 `login()` 登入即可完成連線測試。登入失敗先確認聲明書／憑證就緒，再排查程式。

⚠️ 不要在正式帳戶用市價單或貼近市價的限價單「試一下」——會真的成交。

---

## 上線檢查清單

- [ ] 富邦證券帳戶已開立
- [ ] 憑證已申請（預設：docs/key 網頁申請＋匯出；SDK < v2.2.8 走 TCEM，存 `C:\CAFubon\[登入ID]`）
- [ ] **API 使用風險暨聲明書已簽署**
- [ ] API Key 已申請（僅 apikey 登入需要）
- [ ] SDK 已安裝且語言版本符合（見上表）
- [ ] **API 連線測試完成（小幫手或 SDK `login()` 登入正式環境，二擇一）**
- [ ] 測試環境已驗證登入、行情、委託回報
- [ ] 已知悉：正式帳戶下單即真實成交
- [ ] 下單程式已註冊 order / filled callback

---

## 官方資源（HTML 版）

| 主題 | 連結 |
|------|------|
| 交易事前準備 | https://www.fbs.com.tw/TradeAPI/docs/trading/prepare |
| 期貨交易事前準備 | https://www.fbs.com.tw/TradeAPI/docs/trading-future/prepare |
| 安裝與版本相容性 | https://www.fbs.com.tw/TradeAPI/docs/install-compatibility |
| API Key 申請 | https://www.fbs.com.tw/TradeAPI/docs/key |
| SDK 下載 | https://www.fbs.com.tw/TradeAPI/docs/download/download-sdk |
| 快速上手 | https://www.fbs.com.tw/TradeAPI/docs/welcome |
| 測試環境說明包下載（免申請） | https://www.fbs.com.tw/TradeAPI/docs/welcome#測試環境 |
| API 使用風險暨聲明書線上簽署 SOP | https://www.fbs.com.tw/TradeAPI/docs/trading/prepare#線上簽署 |
| 連線測試小幫手下載（Windows） | https://www.fbs.com.tw/TradeAPI/docs/trading/prepare#連線測試 |

**技術支援**（帳號未開通／被 ban 等）：請來信富邦官方技術支援信箱（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`）。
