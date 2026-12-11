# REQ-004 風險控管
狀態：**Approved v1.0**（2026-12-11；可據以實作）
核准者：產品負責人（KevinC1203，書面指示核准 REQ-001～004）
通用規則：依 docs/README.md

## 1. 原則
所有委託（含策略與手動）送出前必經風控。不通過即 Denied 並記錄原因。風控無法判斷時拒絕。

## 2. 檢查項目
限額數值由設定檔提供；缺必填限額時**拒絕啟動**（不得靜默套用程式內建值）。預設欄位形狀見 `docs/config/risk.defaults.json`。

| # | 項目 | 設定鍵（範例） |
|---|---|---|
| 1 | 停機開關（Kill Switch） | `killSwitch` |
| 2 | 交易時段、連線與對帳狀態 | 執行期狀態（非 JSON） |
| 3 | 單筆口數 | `maxOrderQuantityLots`、REQ-000 `maxOrderQty` |
| 4 | 最大淨曝險 | `maxNetPositionLots`；買方曝險 = 淨部位 + 未結買單 LeavesQty + 本單；賣方對稱 |
| 5 | 當日虧損上限 | `dailyLossLimitTwd`（null = 不啟用此項） |
| 6 | 限價偏離與漲跌停 | `limitPriceMaxDeviationPct`、REQ-000 當日 `priceLimits` |
| 7 | 行情過期 | `staleMarketDataSeconds`（與 REQ-001 一致） |
| 8 | 下單頻率 | `maxNewOrdersPerSecond`、`maxBatchOrdersPerSecond` |
| 9 | 保證金 | 見 §2.1 |

### 2.1 保證金
- **QueryMarginEquity**（權益）：實盤連線期間每 **30 秒**輪詢（`margin.equityPollIntervalSeconds`）；查詢失敗時禁止新單直至成功或人工解除。
- **QueryEstimateMargin**（預估）：每筆新單送出前必查；預估占用 + `margin.minAvailableEquityBufferTwd` 不得大於可用權益，否則 Denied。
- 夜盤／日盤切換後第一筆新單前須強制刷新權益。

## 3. 規則
- Unknown 委託計入曝險。
- 停機開關觸發後禁止新單，允許刪單；**不自動平倉**（`killSwitch.autoFlattenOnTrigger` = false）。
- 虧損上限觸發後僅允許減倉單。減倉：成交後部位絕對值變小且不反向（含未結平倉單）。
- 解除停機須人工操作；重啟程式不得自動解除。

## 4. 驗收標準（測試設定：maxNetPositionLots = 5）
| AC | 現況 | 新委託 | 結果 |
|---|---|---|---|
| 01 | 部位 +3、未結買 2 | 買 1 | Denied |
| 02 | 部位 +3 | 買 2 | 通過 |
| 03 | 部位 +3、Unknown 買 2 | 買 1 | Denied |
| 04 | 部位 +5 | 賣 1 | 通過 |
| 05 | 停機中 | 任何新單 | Denied |
| 06 | 停機中 | 刪單 | 通過 |
| 07 | 虧損超限、部位 +2 | 賣 3 | Denied |
| 08 | 停機後重啟 | 買 1 | Denied |
| 09 | 行情過期 | 買 1 | Denied |
| 10 | 保證金預估不足 | 買 1 | Denied |