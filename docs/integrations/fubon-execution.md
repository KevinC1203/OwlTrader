# 富邦期貨交易整合（Fubon Execution）

狀態：**Approved v1.0**（參考實作）  
資料來源：https://www.fbs.com.tw/TradeAPI/llms.txt 及下期貨交易文件（2026-12-10 查閱；索引列 SDK v2.5.0）  
對應專案：`QuantTrading.Adapters.Fubon`（Live：`FubonNeoExecutionClient` + SDK v2.5.0；CI 使用 Fixture）  
核心委託規則： [REQ-002](../requirements/REQ-002-order-management.md)

## 1. 呼叫與回報

| 用途 | API |
|---|---|
| 新單 / 刪單 | `PlaceOrder` / `CancelOrder`（刪單需傳入 `FutOptOrderResult` 物件，須保存） |
| 委託回報 / 異動回報 / 成交回報 | `OnFutoptOrder` / `OnFutoptOrderChanged` / `OnFutoptFilled` |
| 連線事件 | `OnEvent` |
| 對帳 | `GetOrderResults`、`GetOrderResultsDetail`、`FilledHistory`（僅最近兩日） |

Callback 只做轉換並 `Post` ingress，不改核心狀態、不在 callback 內呼叫 API（REQ-011）。

## 2. 欄位對照（送出）

| Domain | 富邦 |
|---|---|
| `ClientOrderId` | `userDef`（英數、≤10 字元；超長事件 400、非法字元事件 401） |
| `MarketType` | `Future` / `FutureNight` |
| `PriceType` | `Limit` / `Market` / `MarketWithProtection` → `Limit` / `Market` / `RangeMarket` |
| `Reference` 價 | 本版不支援 → 送出前 `Denied` |
| 商品代號 | REQ-000 `BrokerSymbols.order`；回報 `symbol` + `expiryDate` 經 `ConvertSymbol` 還原 `InstrumentId` |

市價／範圍市價之 `price` 欄位填值、盤前是否接受：依富邦文件與當日 `PriceLimits`；adapter 在 outbound 組單；核心不下 vendor 預設。

## 3. status 對照

委託狀態以富邦 API 回報為準（REQ-002 §3.0）。下表為**已文件化**映射；**未列 status** → 核心 **Unknown**、告警並對帳。

| status | 意義 | Ingress／核心處理 |
|---|---|---|
| 0 | 預約單 | 告警，不支援 |
| 4、8 | 中間狀態 | 狀態不變；8 不出現在查詢 |
| 9 | 後台連線逾時 | `Unknown`，觸發對帳 |
| 10 | 委託或變更成功 | filledLot=0 → Accepted；>0 → PartiallyFilled；PendingCancel 不回退 |
| 30 | 刪單成功 | `BrokerCancelSucceededIngress` |
| 39 | 刪單失敗 | CancelFailed；依成交量回到 Accepted／PartiallyFilled／Filled |
| 40 | 部分成交、剩餘取消 | Canceled |
| 50 | 完全成交 | 等成交明細後 Filled |
| 90 | 失敗 | 新單：`BrokerOrderRejectedIngress`。刪單中且無法分類 → `Unknown` + 對帳 |
| 19、29 | 改價／改量失敗 | 不應出現，告警 |

`Expired` 不由 status 碼判定；由 `TradingCalendar` 之 `SessionEnded` 驅動（REQ-002）。

## 4. 成交與去重

- 部位與 `FilledQty` **只**由成交明細（`OnFutoptFilled` 或 `FilledHistory`）經 `BrokerFillReceivedIngress` 更新。
- 委託回報 `filledLot` 僅對帳；大於已收明細時查 `FilledHistory`，不得合成成交。
- status 30／40 先於明細：`ClosedQty = lot − filledLot`，缺明細暫留 `LeavesQty`，標記待對帳。
- status 50 先於明細：暫不轉 Filled，待對帳。
- **不得**以 `afterLot` 推算 `LeavesQty`（僅對帳提示）。

**FillId 組成（穩定鍵）**：`date` + `branchNo` + `account` + `orderNo` + `filledNo`。  
不可使用 `seqNo`、`userDef`（僅主動回報帶有）。

## 5. 例外與連線（富邦特定）

| 情境 | 處理 |
|---|---|
| 送單逾時 / 無 API 回應 / status 9 | `Unknown`；以 `userDef` 比對 `GetOrderResults`；禁止自動重送 |
| 未列於 §3 之 status | `Unknown` + 告警 + 對帳 |
| `isSuccess = false` | 見 §6；**僅表內** → `BrokerOrderRejectedIngress`；其餘 → `Unknown` |
| 查無此單 | 依 `execution-reconciliation.json` 重查後升級人工 |
| 事件 300 斷線 | 進行中已送出 → `Unknown`；暫停新單；重連後對帳 |
| 重連 | **勿**在 callback 內 `Login`；獨立流程退避（每日登入上限 1,000） |
| 301 未 pong | 暫停新單並告警 |
| 302、303、304 | 停止交易，不自動重連 |
| 停機超過 FilledHistory 兩日 | 人工對帳 |

## 6. 券商 API 錯誤訊息對照（`isSuccess = false`）

`PlaceOrder`／`CancelOrder` 同步回應或附帶之 `errorMessage` 以**本表為唯一拒絕授權來源**（REQ-002 §3.0、§5）：

- **僅**下表經 paper 實測填入且標為 `Rejected` 之列 → Adapter `Post(BrokerOrderRejectedIngress)`。
- **表外**（含空字串、未觀測過之訊息）→ **Unknown** 並對帳；**不得**轉 Rejected。
- 執行期 `rejectMessages.confirmed[]` 只能鏡射下表已核准列，不得單獨授權 Rejected。

| errorMessage（子字串或完整比對，須附 paper 證據） | Adapter 結果 |
|---|---|

（初版無資料列：所有 `isSuccess=false` → Unknown。paper 實測後僅新增已觀測之拒絕訊息列。）

**預設**：無可對照之券商回應訊息時，狀態為 **Unknown**（不可為 Rejected）。

## 7. 流量限制（本地須先節流）

| 類別 | 限制 |
|---|---|
| 下單 | 50 / 秒 |
| 批次下單 | 10 / 秒 |
| 帳務查詢（含部位、委託查詢、成交歷史） | 5 / 秒 |
| 刪單 | 計入「下單」類 |
| 委託查詢 `GetOrderResults*` | 計入「帳務查詢」類 |
| 連線數 | 10 |

填入 adapter `reportedRateLimits` 供核心 token bucket。

## 8. VALIDATION（上線前檢核）

完成後方可設 `integration.fubon.verified=true`：

- VALIDATION: `filledNo` 在單一帳戶、單一交易日內全局唯一。
- VALIDATION: 夜盤時 `date` 在 `OnFutoptFilled` 與 `FilledHistory` 一致（對齊 REQ-001 交易日）。
- VALIDATION: `orderNo` 不會在跨日／跨盤造成去重鍵碰撞。
- VALIDATION: 部分成交時 `afterLot` 語意已記錄於對帳筆記，且不影響 `LeavesQty` 推算。
- VALIDATION: FOK／IOC 零成交取消時實際 `status` 已記錄於 §3 對照實測附錄。
- VALIDATION: 重連後 callback 註冊方式與斷線期間回報補送行為已確認。
- VALIDATION: `GetOrderResults` 回傳 `userDef` 可供 Unknown 比對。

## 9. 核准附錄（文件維護）

- 官方命名不一致（`filledLot`／`filledLots`、`GetOrderResult`／`GetOrderResults`）以實際 SDK 型別為準。