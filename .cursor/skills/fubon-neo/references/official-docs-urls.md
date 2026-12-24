# 官方文件連結與 URL 模式

> 本檔是 SKILL.md「官方文件連結規則」的完整版：對外要給連結、AI 要抓內容時查這裡。主機只有 `https://www.fbs.com.tw/TradeAPI/`。

## URL 格式：AI 抓取用 `.txt`，對外回覆用 HTML

富邦文件每個頁面都有兩個版本：

- **`.txt` 結尾** → LLM-friendly 純 markdown（AI 用網頁讀取工具抓取、塞進 context）
- **不帶副檔名** → 完整 HTML 網頁（用戶在瀏覽器點開的版本，有 nav/UI/可導覽）

→ **AI 自己要抓內容**：用 `.txt`
→ **對外回覆的官方文件連結**：去掉 `.txt`，給 HTML 版

範例：
- ✅ AI 抓取用：`https://www.fbs.com.tw/TradeAPI/docs/key.txt`
- ✅ 對外連結：`https://www.fbs.com.tw/TradeAPI/docs/key`
- ❌ 對外連結：`https://www.fbs.com.tw/TradeAPI/docs/key.txt`（純文字版較不適合瀏覽器閱讀）

唯一例外：`llms-full.txt` / `llms.txt` 本身就是給 LLM 用的索引檔，不需要另找 HTML 版。

## 官方資源（已驗證可用）

下表 path 後面**加 `.txt` 是 AI 抓取用的版本，去掉 `.txt` 是對外 HTML 版**（見上節）。

| 主題 | path（base = `https://www.fbs.com.tw/TradeAPI`） |
|------|------|
| llms-full.txt（最完整 LLM 友善版，**只給 AI**） | `/llms-full.txt` |
| llms.txt（索引版，**只給 AI**） | `/llms.txt` |
| SDK 下載 | `/docs/download/download-sdk` |
| 歡迎頁 / 快速上手 | `/docs/welcome` |
| 測試環境說明包下載（`test_environment.zip`，免申請；快速上手頁的「測試環境」段，HTML 錨點 `#測試環境`） | `/docs/welcome` |
| 以 AI 輔助開發 | `/docs/welcome/build-with-llm` |
| 安裝與版本相容性 | `/docs/install-compatibility` |
| API Key 申請 | `/docs/key` |
| API Key 說明 | `/docs/trading/api-key-apply` |
| 交易事前準備（含 API 使用風險暨聲明書「線上簽署」SOP、「連線測試」小幫手下載，HTML 錨點 `#線上簽署`、`#連線測試`） | `/docs/trading/prepare` |
| 期貨交易事前準備（期貨選擇權聲明書另簽） | `/docs/trading-future/prepare` |
| 交易快速開始 | `/docs/trading/quickstart` |
| 圈存（教學指南） | `/docs/trading/guide/reserve-transfer` |

**技術支援**：被 ban / 帳號問題請來信富邦官方技術支援信箱（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`）

## 官方文件 URL 模式（不要自行編造路徑）

官方文件都在 **`www.fbs.com.tw/TradeAPI/`** 底下；不要自行改用其他主機名稱（例如 `docs.fbs.com.tw`、`api.fbs.com.tw`）。

文件分支結構：

| 主題 | URL 模式 |
|------|---------|
| 證券交易 | `/docs/trading/library/{lang}/...` |
| 證券交易進階 | `/docs/trading/guide/advance/...` |
| 圈存（v2.2.9+） | `/docs/trading/library/{lang}/reserveTransfer/...` |
| 期貨交易 | `/docs/trading-future/library/{lang}/...` |
| 證券條件單 | `/docs/smart-condition/library/{lang}/...` |
| 期貨條件單 | `/docs/smart-condition-future/library/{lang}/...` |
| 證券行情 REST | `/docs/market-data/http-api/{intraday\|historical\|snapshot\|technical\|corporate-actions\|ownership}/...` |
| 證券行情 WebSocket | `/docs/market-data/websocket-api/...` |
| 期貨行情 REST | `/docs/market-data-future/http-api/{intraday\|historical}/...`（`historical/candles` 為 v2.4.0+、`historical/daily` 為 v2.5.0+） |
| 期貨行情 WebSocket | `/docs/market-data-future/websocket-api/...` |

`{lang}` 可用的值依分支而異（官方索引 `llms.txt` 實際存在的組合），不要把五種語言套到每個分支：

| 分支 | `{lang}` 可用值 |
|------|----------------|
| `/docs/trading/`（含 `reserveTransfer`） | `python`／`nodejs`／`csharp`／`cpp`／`go` |
| `/docs/smart-condition/` | `python`／`nodejs`／`csharp`／`cpp`（沒有 `go`） |
| `/docs/trading-future/`、`/docs/smart-condition-future/` | `python`／`nodejs`／`csharp`（沒有 `cpp`、`go`） |

行情路徑（`/docs/market-data/`、`/docs/market-data-future/`）不帶 `{lang}`。有某語言的文件頁不代表支援，**支援範圍仍以 CRITICAL #1 矩陣為準**——Go/C++ 僅支援證券交易帳務及條件單。

具體頁面命名（從 llms-full.txt 抽取的實例；`{lang}` 依上表各分支可用的值）：

- 列舉常數對照：`/docs/{trading|trading-future|smart-condition|smart-condition-future}/library/{lang}/EnumMatrix.txt`
- 取得委託結果：`/docs/{trading|trading-future}/library/{lang}/trade/GetOrderResults.txt`
- 委託狀態變化／歷史委託／歷史成交：`/docs/{trading|trading-future}/library/{lang}/trade/{GetOrderResultsDetail|OrderHistory|FilledHistory}.txt`
- 證券庫存／交割款：`/docs/trading/library/{lang}/accountManagement/{Inventories|QuerySettlement}.txt`（期貨分支沒有這兩頁；期貨帳務頁為 `/docs/trading-future/library/{lang}/accountManagement/{QueryEquity|SinglePosition|HybridPosition|ClosePositionRecord}.txt`）
- 商品漲跌幅報表（單筆，`query_symbol_quote`，v2.2.5+）：`/docs/trading/library/{python|nodejs|csharp|go|cpp}/trade/QuerySymbolQuote.txt`（2026-10-15 確認回 200）
- 批次委託 6 頁：`/docs/{trading|trading-future}/library/{lang}/trade/batchOrder/{BatchPlaceOrder|BatchOrderList|BatchOrderDetail|BatchModifyPrice|BatchModifyQuantity|BatchCancelOrder}.txt`（證券 5 語言；期權 `/docs/trading-future/` 只有 python／nodejs／csharp，期權改量頁檔名仍是 `BatchModifyQuantity`、方法是 lot 系列）
- 批次回報與 ACK 說明（證券）：`/docs/trading/guide/advance/callback/callback_example_standard.txt`
- 期權建立委託單（含複式單範例）：`/docs/trading-future/library/{python|nodejs|csharp}/trade/PlaceOrder.txt`
- 交易速率限制：`/docs/trading/trade-rate-limit.txt`、`/docs/trading-future/trade-rate-limit.txt`
- 行情頻道：`/docs/market-data/websocket-api/market-data-channels/{trades|books|indices|aggregates|candles}.txt`
- 持股結構（ownership）四頁：`/docs/market-data/http-api/ownership/{etf-holdings|institutional-trades|tdcc-distribution|director-holdings}.txt`（⚠️ `ownership` 只是側欄分類、**沒有分類索引頁**，要給就給到具體頁面這一層）
- 圈存 API Reference：`/docs/trading/library/{lang}/reserveTransfer/{ReserveCash|QueryReserves|ReserveStock|QueryReservedStocks}.txt`
- 升級指引：`/docs/market-data/websocket-api/upgrade-guide.txt`、`/docs/trading/library/csharp/upgrade-guide.txt`

→ **如果不確定具體 URL**，對外給上方「官方資源」表裡最接近的 HTML 頁（找不到就給歡迎頁 `/docs/welcome`）＋章節關鍵字，也不要編一個 path；`llms-full.txt` 只供 AI 自己搜尋內容。

---

