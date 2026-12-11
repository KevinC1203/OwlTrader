# REQ-003 部位管理
狀態：**Approved v1.0**（2026-12-11；可據以實作）
核准者：產品負責人（KevinC1203，書面指示核准 REQ-001～004）
通用規則：依 docs/README.md

## 1. 規則
- 鍵值：帳號 + 商品 + 到期月。不同月份不互抵。
- 淨部位：多為正、空為負。僅由成交（REQ-002）與到期結算事件改變。
- 本地損益配對採 **FIFO**。富邦期貨單式部位之損益配對與 FIFO 一致；**正式帳務以券商結算單與 Query 結果為準**，本地為即時參考。
- 契約乘數與幣別取自商品規格（REQ-000）。
- 手續費與期交稅分開記錄，費率由設定檔提供。
- 到期：以公告的最後結算價產生 Settlement 事件，部位歸零。

## 2. 代號對照
- 內部 `InstrumentId`（ProductCode + 到期月）與券商代號對照，一律來自 REQ-000 **`brokerSymbols`**（`docs/config/instruments.taifex.json`）：
  - **下單**：`brokerSymbols.order`（未設定時使用 `productCode` + 到期月規則，由 Adapter 實作 ConvertSymbol）
  - **委託／成交回報**：`brokerSymbols.report`（例：TX → FITX）
  - **行情**：`brokerSymbols.marketData`（例：TX → TXF）
  - **部位查詢**：`brokerSymbols.position`（例：FITX）+ 到期月
- 到期月格式與 `contractCalendar`／回報 `expiryDate` 之轉換由 Adapter 文件化，不得在 Strategy 硬編碼。

## 3. 對帳
- 啟動、重連、收盤後呼叫 QuerySinglePosition。
- 回傳為逐筆部位，需依商品與到期月加總；SDK v2.5.0 起查無資料回空清單。
- 查詢失敗不等於部位為零。
- 不一致：停止新單、告警、人工確認；不得自動覆蓋。
- isSpread = true 的部位：本版不支援，告警。
- 帳務查詢上限每秒 5 次。

### 3.1 成交在途時的對帳
- 存在 **PendingSubmit、PendingCancel、Unknown** 委託，或委託標記 **待對帳**（REQ-002）時：
  - **禁止**以 QuerySinglePosition 結果覆寫本地淨部位。
  - 僅比對「已由成交明細入帳」之累計口數與券商已成交口數（FilledHistory／Query 明細）。
- 當所有委託均為終態且無待對帳標記後，本地淨部位須與券商 QuerySinglePosition 加總一致；否則停止新單並告警。

## 4. 驗收標準（測試商品乘數 200，不含費稅）
| AC | 成交序列 | 部位 | 已實現損益 | 剩餘成本 |
|---|---|---|---|---|
| 01 | 買2@20000、賣1@20010 | +1 | +2,000 | 20000 |
| 02 | 買1@20000、買1@20020、賣1@20030 | +1 | +6,000 | 20020 |
| 03 | 買1@20000、賣3@19990 | -2 | -2,000 | 19990 |
| 04 | AC-03 後市價 19980 | -2 | 未實現 +4,000 | 19990 |
| 05 | 本地 +1、券商 +2 | 本地不變 | 停止新單並告警 | — |
| 06 | Unknown 委託存在時對帳 | 不覆寫本地部位 | — | — |