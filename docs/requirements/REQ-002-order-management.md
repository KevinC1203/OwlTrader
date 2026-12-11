# REQ-002 委託管理（Order Management）

狀態：**Approved v1.0**（2026-12-11；可據以實作）
券商介面：富邦新一代 API 期貨交易（C#）
資料來源：https://www.fbs.com.tw/TradeAPI/llms.txt 及其下期貨交易文件（2026-12-10 查閱；索引頁列最新 SDK v2.5.0）
範圍：台灣期貨單式委託之新單、刪單、回報處理
不含：改價改量、價差／組合單、選擇權、風控（REQ-004）、部位拆帳（REQ-003）
核准者：產品負責人（KevinC1203，書面指示核准 REQ-001～004）

## 0. 給 AI 的規則
1. 本文件未定義的交易行為，停止實作並提問，不可自行假設。
2. 已核准條款以本文件為準；設定檔缺必填值時拒絕啟動，不得寫死於程式。
3. 不得為了讓測試通過而修改驗收標準或測試預期值。
4. 每個測試名稱包含 AC 編號，例如 `REQ002_AC07_...`。

## 1. 委託欄位
| 欄位 | 說明 |
|---|---|
| ClientOrderId | 本系統產生，永不重複使用；寫入 userDef，限英數字、最長 10 字元 |
| SeqNo / OrderNo | 券商委託流水序號 seqNo／委託書號 orderNo |
| MarketType | Future（日盤）／FutureNight（夜盤） |
| Side | Buy / Sell |
| PriceType | Limit / Market / MarketWithProtection（一定範圍市價） |
| TimeInForce | ROD / IOC / FOK |
| Price | decimal；僅 Limit 由使用者指定 |
| Quantity | 正整數（口） |
| FilledQty / LeavesQty / ClosedQty | 成交／仍有效／取消、拒絕或失效之口數 |
| OpenClose | orderType：New／Close／Auto／FdayTrade |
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
- priceType 對照：Limit→Limit、Market→Market、MarketWithProtection→RangeMarket。Reference（參考價）本版不支援，Denied。
- userDef 超過 10 字元會被截斷後照送（事件 400），含非英數字會被清空後照送（事件 401）。必須在送出前擋下。

### 2.1 市價欄位、盤前與升降／漲跌停
| 主題 | 規則 |
|---|---|
| 市價／範圍市價之 `price` | PlaceOrder 填 **0**；券商忽略；Limit 填使用者限價。 |
| 市價單盤前 | **連續交易時段開始前**不接受 Market／MarketWithProtection（Denied）。IOC／FOK 亦同。Limit 於開盤前若券商無預約單能力（status 0 不支援），同樣 Denied。 |
| Tick | REQ-000 `tickTable`；送出前驗證限價符合升降單位。 |
| 漲跌停 | REQ-000 當日 `priceLimits`（每日由 Adapter 更新）；超出 Denied。 |

## 3. 狀態
- 進行中：Initialized、PendingSubmit、Accepted、PartiallyFilled、PendingCancel、Unknown
- 終態：Denied（本地拒絕）、Rejected（外部拒絕）、Filled、Canceled、Expired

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
| 進行中 | 當盤結束失效 | Expired |

表中未列的轉換：不改狀態，記錄錯誤並告警。

### 3.1 Expired（當盤結束失效）
- **適用**：`TimeInForce = ROD` 且 `LeavesQty > 0`。
- **觸發**（同時滿足）：
  1. `ITradingCalendar` 發出該委託 `MarketType` 之**當盤收盤**事件；且
  2. 收盤後 **GetOrderResults** 不再列出該委託為有效，或列出之有效口數為 0 而本地仍有 LeavesQty。
- **轉換**：`ClosedQty += LeavesQty`，`LeavesQty = 0`，狀態 **Expired**（已成交部分保留，不重開）。
- IOC／FOK 未成交剩餘走 **Canceled**（REQ-002 AC-13、14），不走 Expired。

## 4. 富邦 API 對照

### 4.1 呼叫與回報
| 用途 | API |
|---|---|
| 新單 / 刪單 | PlaceOrder / CancelOrder（刪單需傳入 FutOptOrderResult 物件，須保存） |
| 委託回報 / 異動回報 / 成交回報 | OnFutoptOrder / OnFutoptOrderChanged / OnFutoptFilled |
| 連線事件 | OnEvent |
| 對帳 | GetOrderResults、GetOrderResultsDetail、FilledHistory（僅最近兩日） |

Callback 只做轉換並寫入 Channel，不改狀態、不在其中呼叫 API。

### 4.2 status 對照
| status | 意義 | 本系統處理 |
|---|---|---|
| 0 | 預約單 | 本版不支援，告警 |
| 4、8 | 中間狀態 | 狀態不變；8 不會出現在查詢結果 |
| 9 | 後台連線逾時 | Unknown，查詢 |
| 10 | 委託或變更成功 | filledLot = 0：Accepted；> 0：PartiallyFilled。PendingCancel 時不回退 |
| 30 | 刪單成功 | Canceled |
| 39 | 刪單失敗 | 依成交量回到 Accepted／PartiallyFilled／Filled |
| 40 | 部分成交、剩餘取消 | Canceled |
| 50 | 完全成交 | 等成交明細補齊後為 Filled |
| 90 | 失敗 | 新單：Rejected。刪單：**Unknown**，查詢後依 §5 恢復 |
| 19、29 | 改價／改量失敗 | 本版不應出現，告警 |

### 4.3 成交的唯一來源
- 部位與 FilledQty 只由成交明細（OnFutoptFilled 或 FilledHistory）改變。
- 委託回報的 filledLot 只用於對帳；大於已收明細時查 FilledHistory，不得自行合成成交。
- status 30／40 先於明細到達：ClosedQty = lot − filledLot，缺少的明細口數暫留 LeavesQty，標記待對帳。
- status 50 先於明細到達：狀態暫不變，標記待對帳。
- **afterLot**：券商回報之「剩餘有效口數」**不含**本筆已成交；**LeavesQty 只以成交明細累計為準**，afterLot 僅對帳參考，不得單獨改變 LeavesQty。
- 價格欄位回傳型別為 double，在 Adapter 邊界轉為 decimal。

### 4.4 成交去重
鍵：**date + branchNo + account + orderNo + filledNo**。
不可使用 seqNo、userDef，因為只有主動回報會帶這兩欄。

#### 上線前實測（Adapter 合約測試必須紀錄結果）
| 項目 | 預期／判定 |
|---|---|
| filledNo 唯一範圍 | 同一 account + orderNo + trading date 內唯一 |
| 夜盤 date | 主動回報與 FilledHistory 之 date 皆為**該夜盤所屬交易日**（與 REQ-001 TradingDate 一致） |
| orderNo 跨日 | orderNo 在同一交易日＋帳號內唯一；跨交易日查詢須帶 date |
| 去重鍵碰撞 | 若碰撞，停止自動入帳並告警人工 |

## 5. 例外處理
- **送單逾時或 status 9**：進入 Unknown，以 userDef 比對 GetOrderResults；禁止自動重送。
- **isSuccess = false**：
  - 符合 `docs/config/fubon-reject-errors.json`（`rejectedSubstrings`／`rejectedErrorCodes`）→ **Rejected**（僅 PendingSubmit 可進 Rejected）。
  - 其餘 → **Unknown** 並查詢。
- **查無此單**（Unknown 比對 GetOrderResults 無該 userDef）：
  - **重查 3 次**，間隔 **2 秒**；
  - 仍無且 FilledHistory 無新增成交 → 維持 Unknown、停止該委託自動狀態變更、**告警人工**（不得改 Rejected）。
- **斷線（事件 300）**：進行中且已送出的委託轉 Unknown，暫停新單。重連後先查委託與成交，對帳完成才恢復。
- **重連方式**：不照官方範例在 callback 內直接 Login；改由獨立流程退避重試（每日登入上限 1,000 次）。
- **事件 301（未收到 pong）**：暫停新單並告警。事件 302、303、304：停止交易，不自動重連。
- **晚到成交**：照常入帳；先扣 LeavesQty，不足再扣 ClosedQty；累計補滿改 Filled。
- **超量成交**：保留原始回報，**部位如實累計**；停止該商品送單並告警。
- **停機超過 FilledHistory 範圍**：轉人工對帳，不得自行推定。
- **Unknown 期間**：LeavesQty 仍視為有效曝險。

### 5.1 流量限制
下單每秒 50、批次下單每秒 10、帳務查詢每秒 5、連線數 10。本地端先節流。

| 操作 | 計入 bucket |
|---|---|
| PlaceOrder | 下單 50/s |
| CancelOrder | 下單 50/s |
| GetOrderResults／GetOrderResultsDetail／FilledHistory／QuerySinglePosition／QueryMargin* | 帳務查詢 5/s |

## 6. 不變量
- INV-1：PendingSubmit 之後，Quantity = FilledQty + LeavesQty + ClosedQty。
- INV-2：三者皆 ≥ 0。
- INV-3：部位變動 = Σ買進成交口數 − Σ賣出成交口數，只由成交事件改變（唯一例外：REQ-003 的到期結算事件）。
- INV-4：相同事件序列重播，結果完全相同。

## 7. 驗收標準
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
| 17 | 成交 2 後當盤結束 | Expired | 2/0/3 | +2 |
| 18 | 收到累計超過 5 口的成交 | 告警並停止送單 | 保留原始回報 | **+7** |
| 19 | 送單回 status 9（起點 PendingSubmit） | Unknown，不重送 | 0/5/0 | 0 |
| 20 | status 8 | Accepted 不變 | 0/5/0 | 0 |
| 21 | status 40、filledLot 2，成交明細未到 | Canceled，待對帳 | 0/2/3 | 0 |
| 22 | AC-21 後收到成交 2 | Canceled | 2/0/3 | +2 |
| 23 | 同一成交由 callback 與 FilledHistory 各收一次 | PartiallyFilled | 2/3/0 | +2 |
| 24 | userDef 超長或含特殊字元 | Denied，未呼叫券商 | 0/0/5 | 0 |
| 25 | priceType = Reference | Denied，未呼叫券商 | 0/0/5 | 0 |
| 26 | 事件 300 | Unknown，暫停新單 | 0/5/0 | 0 |
| 27 | 刪單回 status 90 | Unknown → 查詢恢復 | 依查詢 | 依成交 |

## 8. 整合備註（非阻塞，實測後更新文件版本）
- FOK、IOC 零成交取消時實際回傳的 status（預期 40 或 30 系）以 Adapter 合約測試紀錄為準。
- 重連後 callback 是否需重新註冊、斷線期間回報是否補送：依 SDK 實測寫入 Adapter README。
- GetOrderResults 必須回傳 userDef（Unknown 比對依賴）；若無則改以 orderNo + 下單時間對照並列 ADR。
- 下單商品代號與回報 symbol + expiryDate 的轉換（ConvertSymbol）見 REQ-003 §2。
- 官方文件命名不一致（filledLot／filledLots 等）以實際 SDK 型別為準。