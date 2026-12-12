# REQ-002 委託管理（Order Management）

狀態：**Approved v1.0**  
範圍：台灣期貨單式委託之新單、刪單、回報處理（券商可替換，見 REQ-011）  
不含：改價改量、價差／組合單、選擇權、風控（REQ-004）、部位拆帳（REQ-003）  
參考整合： [fubon-execution.md](../integrations/fubon-execution.md)

## 0. 給 AI 的規則

1. 本文件未定義的交易行為，停止實作並提問，不可自行假設。
2. 必填設定鍵須在啟動時提供，不得寫入程式預設值（見 `docs/config/templates/`）。
3. 不得為了讓測試通過而修改驗收標準或測試預期值。
4. 每個測試名稱包含 AC 編號，例如 `REQ002_AC07_...`。

## 1. 委託欄位

| 欄位 | 說明 |
|---|---|
| ClientOrderId | 本系統產生，永不重複；寫入券商關聯欄位（富邦為 userDef，規則見 integration） |
| BrokerOrderId | 券商委託書號／流水（富邦 seqNo／orderNo） |
| MarketType | Future（日盤）／FutureNight（夜盤） |
| Side | Buy / Sell |
| PriceType | Limit / Market / MarketWithProtection（一定範圍市價） |
| TimeInForce | ROD / IOC / FOK |
| Price | decimal；僅 Limit 由使用者指定 |
| Quantity | 正整數（口） |
| FilledQty / LeavesQty / ClosedQty | 成交／仍有效／取消、拒絕或失效之口數 |
| OpenClose | New／Close／Auto／FdayTrade |
| TradingDate | 交易日，不等於系統日期 |

## 2. 送出前檢查（不通過即 Denied，不送券商）

| PriceType | ROD | IOC | FOK |
|---|---|---|---|
| Limit | 可 | 可 | 可 |
| Market | 不可 | 可 | 可 |
| MarketWithProtection | 不可 | 可 | 可 |

- 一定範圍市價盤前不接受；轉換後的限價以回報為準，本系統不自行推算。
- 單筆口數上限依商品、價格類型、時段取自商品規格（REQ-000）。
- 商品不在規格檔、價格不符升降單位、時段不支援：Denied。
- Reference（參考價）本版不支援，Denied。
- Tick 與漲跌停：REQ-000 `TickTable`、`PriceLimits`（每日更新）；Risk 送出前驗證。
- 市價／範圍市價之 vendor `price` 欄位與盤前規則：由 integration 組單，核心僅傳 Domain 委託。
- ClientOrderId 長度／字元限制：送出前驗證；富邦細則見 integration。

## 3. 狀態

- 進行中：Initialized、PendingSubmit、Accepted、PartiallyFilled、PendingCancel、Unknown
- 終態：Denied、Rejected、Filled、Canceled、Expired

| 目前狀態 | 事件 | 下一狀態 |
|---|---|---|
| Initialized | 檢查失敗 | Denied |
| Initialized | 送出 | PendingSubmit |
| PendingSubmit | 接受 / 拒絕 | Accepted / Rejected |
| PendingSubmit、Accepted、PartiallyFilled | 部分成交 | PartiallyFilled |
| 任何非 Denied、Rejected | 累計成交 = Quantity | Filled |
| Accepted、PartiallyFilled | 要求刪單 | PendingCancel |
| PendingCancel | 部分成交 | PendingCancel |
| PendingCancel | 刪單成功 | Canceled |
| PendingCancel | 刪單失敗 | Accepted（無成交）或 PartiallyFilled |
| PendingSubmit、PendingCancel | 逾時／斷線 | Unknown |
| Accepted、PartiallyFilled | 斷線 | Unknown |
| Unknown | 查詢結果 | 依查詢結果 |
| 進行中 | IOC／FOK 未成交部分取消 | Canceled |
| 進行中 | 當盤結束（SessionEnded） | Expired |

表中未列的轉換：不改狀態，記錄錯誤並告警。

**Expired**：`TradingCalendar` 發佈 `SessionEnded`（盤別 + 交易日）後，凡非終態且 `LeavesQty > 0` 的委託轉 `Expired`；不依賴券商 status 碼。

## 4. 執行對帳與 Unknown

（Broker-neutral；參考 Nautilus execution reconciliation 精神。）

1. Adapter I/O callback 僅轉換並 `Post` `IExecutionIngressEvent`（REQ-011）。
2. 送單逾時或傳輸未知 → `Unknown`；**禁止**自動重送同一 `ClientOrderId`。
3. 對帳使用 `IExecutionClient.QueryOpenOrdersAsync` 與成交查詢，在 `filledHistoryMaxDays` 與 `execution-reconciliation.json` 所限次數、間隔內完成。
4. 達 `escalateToManualAfterAttempts` → 停新單並人工介入。
5. 對帳完成前不得恢復新單（斷線、事件 300 等情境亦然）。
6. **成交去重**：`FillId` 由 adapter 依 integration 宣告之穩定鍵產生；重播相同 `FillId` 不重複改變部位。
7. 委託回報上的累計成交量僅供對帳，**不得**在無成交明細時合成 fill。
8. 晚到成交：照常入帳；先扣 `LeavesQty`，不足再扣 `ClosedQty`；累計補滿改 Filled。
9. 超量成交（累計超過 `Quantity`）：保留原始 fill 事件；該商品停止新單並告警；曝險計算以 `min(Σ成交, Quantity)` 為有效成交口數上限（AC-18）。
10. Unknown 期間：`LeavesQty` 仍計入曝險。
11. 本地 token bucket 依 adapter `reportedRateLimits` 節流（vendor 細類見 integration）。

設定鍵：`docs/config/templates/execution-reconciliation.json`。

## 5. 不變量

- INV-1：PendingSubmit 之後，Quantity = FilledQty + LeavesQty + ClosedQty。
- INV-2：三者皆 ≥ 0。
- INV-3：部位變動 = Σ買進成交口數 − Σ賣出成交口數，只由成交事件改變（唯一例外：REQ-003 到期結算）。
- INV-4：相同事件序列重播，結果完全相同。

## 6. 驗收標準

前提：期初部位 0；除另註明，皆為 Buy 5 口 Limit ROD，且已 Accepted。

| AC | 情境 | 狀態 | 成交／剩餘／結束 | 部位 |
|---|---|---|---|---|
| 01 | 尚無成交 | Accepted | 0/5/0 | 0 |
| 02 | 成交 2 | PartiallyFilled | 2/3/0 | +2 |
| 03 | 成交 2、再成交 3 | Filled | 5/0/0 | +5 |
| 04 | 成交 2 的回報收到兩次 | PartiallyFilled | 2/3/0 | +2 |
| 05 | 刪單成功 | Canceled | 0/0/5 | 0 |
| 06 | 刪單途中成交 2，後刪單成功 | Canceled | 2/0/3 | +2 |
| 07 | 刪單途中成交 5，後刪單失敗 | Filled | 5/0/0 | +5 |
| 08 | 刪單失敗、無成交 | Accepted | 0/5/0 | 0 |
| 09 | 先收成交 2，後收接受回報 | PartiallyFilled | 2/3/0 | +2 |
| 10 | 送單逾時 | Unknown，且只送出一次 | 0/5/0 | 0 |
| 11 | AC-10 後查詢得知成交 5（含成交明細） | Filled | 5/0/0 | +5 |
| 12 | 已 Canceled 後晚到成交 2 | Canceled | 2/0/3 | +2 |
| 13 | Market IOC，成交 3、餘量取消 | Canceled | 3/0/2 | +3 |
| 14 | Limit FOK 無法全部成交 | Canceled | 0/0/5 | 0 |
| 15 | Market ROD | Denied，未呼叫券商 | 0/0/5 | 0 |
| 16 | 券商拒絕（起點 PendingSubmit） | Rejected | 0/0/5 | 0 |
| 17 | 成交 2 後 SessionEnded | Expired | 2/0/3 | +2 |
| 18 | 收到累計超過 5 口的成交 | 告警並停止送單 | 保留原始回報；有效曝險以 5 口為上限 | +5（計入上限） |
| 19 | 後台連線逾時（起點 PendingSubmit） | Unknown，不重送 | 0/5/0 | 0 |
| 20 | 中間狀態不回退 | Accepted 不變 | 0/5/0 | 0 |
| 21 | 部分成交餘量取消、成交明細未到 | Canceled，待對帳 | 0/2/3 | 0 |
| 22 | AC-21 後收到成交 2 | Canceled | 2/0/3 | +2 |
| 23 | 同一 FillId 兩次 | PartiallyFilled | 2/3/0 | +2 |
| 24 | ClientOrderId 不合法 | Denied，未呼叫券商 | 0/0/5 | 0 |
| 25 | priceType = Reference | Denied，未呼叫券商 | 0/0/5 | 0 |
| 26 | 斷線 | Unknown，暫停新單 | 0/5/0 | 0 |

## 7. 券商特定對照

富邦 API、status、連線事件、錯誤訊息與 VALIDATION：**僅**見 [fubon-execution.md](../integrations/fubon-execution.md)。