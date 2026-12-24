# 券商整合文件（Integrations）

狀態索引與 **VALIDATION** 政策。核心需求見 [`docs/requirements/`](../requirements/)；adapter 契約見 [REQ-011](../requirements/REQ-011-broker-adapters.md)。

## 索引

| 整合 | 文件 | 狀態 | SDK／備註 |
|---|---|---|---|
| 富邦行情 | [fubon-market-data.md](fubon-market-data.md) | Approved v1.0 | 富邦期貨 WebSocket；試撮需 v1.1 / SDK ≥ 2.2.9 |
| 富邦證券行情 | [fubon-stock-market-data.md](fubon-stock-market-data.md) | Approved v0.1 | 證券列表、歷史 K、當日逐筆與 Stock WebSocket；不含下單 |
| 富邦交易 | [fubon-execution.md](fubon-execution.md) | Approved v1.0 | 富邦新一代期貨 API（C#）；索引 https://www.fbs.com.tw/TradeAPI/llms.txt |
| OpenAlgo Charts | [openalgo-charts.md](openalgo-charts.md) | Desktop embed | npm `openalgo-charts@2.7.5`；自訂 DataFeed/OrderFeed + loopback API |

### AI 輔助開發（官方工具包）

- 下載：[AI 輔助工具包（fubon-neo-plugin.zip）](https://www.fbs.com.tw/TradeAPI_SDK/sample_code/fubon-neo-plugin.zip)（說明頁：[build-with-llm](https://www.fbs.com.tw/TradeAPI/docs/welcome/build-with-llm)）
- **Cursor**：本 repo 已安裝專案 Skill `.cursor/skills/fubon-neo/`（知識庫 1.0.0，SDK 基準 v2.5.0）；見該目錄 `TOOLKIT-SOURCE.md`
- **Claude Code / Codex**：依工具包內 `README.md` 安裝 Plugin 或複製 skill 至使用者目錄
- 文件索引（給 Agent）：`https://www.fbs.com.tw/TradeAPI/llms.txt`；單頁在官網 URL 後加 `.txt`
- AI 工具包 **不能取代** Neo SDK（本專案 NuGet 見 `packages/nuget/README.md`）

未列於上表之券商：須新增 `fubon-*.md` 同等結構之 integration、新 `QuantTrading.Adapters.*` 專案，並更新本索引。

## 多上手設定（ADR-007）

Live 若要同時註冊多個 `clientId`（例如富邦 Neo + `QuantTrading.Adapters.Example` 測試上手），請準備：

1. [`docs/config/templates/brokers.json`](../config/templates/brokers.json) — 各 broker 的 `clientId`、`adapter`（`fubon-neo` / `example`）、REQ-011 capability 欄位。
2. [`docs/config/templates/accounts.json`](../config/templates/accounts.json) — 每個 `accountId` 綁定 `executionClientId` 與 `dataClientId`。
3. 範例（可本地跑雙帳 demo）：[`docs/config/samples/multi-broker/`](../config/samples/multi-broker/)。

組裝入口：`MultiBrokerLiveBootstrap.Create`（`QuantTrading.Live`）。Application 提供：

- `StartMultiBrokerDemoAsync` — example 上手 demo
- `StartFubonNeoLiveAsync` — 讀取 `docs/config/samples/fubon-neo/` + 環境變數登入、連線行情／交易、持倉對帳後啟用交易
- `StartMultiBrokerAsync` — 自訂路徑（可設 `LoadFubonNeoCredentialsFromEnvironment`）
- `SubscribeMarketDataAsync` — 依帳訂閱 `Trade` / `Quote`（五檔）
- `GetBrokerMarginSnapshotAsync` / `ReconcileBrokerPositionsAsync` — 期貨帳務查詢與對帳

環境變數與樣本設定見 [`docs/config/samples/fubon-neo/README.md`](../config/samples/fubon-neo/README.md)。桌面 UI 仍以 example demo 為預設；富邦實連請呼叫 Application API 或擴充 UI。

## 與核心 REQ 的分工

| 層級 | 內容 |
|---|---|
| REQ-000～006、008～010 | 領域行為、驗收、不變量；**不含** vendor API 名稱 |
| REQ-011 | Port、ingress、capability、執行緒規則 |
| REQ-002 §3.0 | 委託狀態以券商 API 為準；無可對照回應 → Unknown |
| Integration | REST/WebSocket、**status／errorMessage 映射**、速率限制、symbol 轉換、去重鍵實作 |
| Config templates | 必填閾值與限額鍵名 |

## VALIDATION（上線前檢核）

部分行為無法僅憑文件定案，各 integration 文末列 **VALIDATION** 清單。  
規則：

1. 檢核項使用 `VALIDATION:` 前綴，**不使用** `[TBD]`。
2. 未完成檢核前，`integration.fubon.verified`（或未來同等鍵）須為 `false`；Application 拒絕 **Live** 實盤送單。
3. 完成後由負責人改為 `verified=true` 並留存證據（日誌片段、對帳截圖、測試帳號紀錄）。

## 版本政策

- 記錄查閱日期與 SDK 版本於各 integration 文首。
- vendor 升級 SDK 時：先跑 integration 內對照表與 VALIDATION，再升 `verified`。