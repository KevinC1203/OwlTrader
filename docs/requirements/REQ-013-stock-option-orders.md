# REQ-013 證券與選擇權委託
狀態：Proposed（待核准；下列 `[TBD]` 未決前不得實作下單）
通用規則：依 docs/README.md

## 1. 範圍

使用者要求之後擴充證券與選擇權交易。本文件在核准前**不是**實作依據。核准前，圖表與 Application 對 `AssetClass.Stock`／`AssetClass.Option` 委託一律 Denied，並回報規格未核准。

價差單、改價改量仍不在範圍。

## 2. 未決事項（不得填預設）

- `[TBD]` 證券：只做整股，或整股＋盤中零股
- `[TBD]` 證券：現股，或含融資／融券／當沖
- `[TBD]` 證券委託：市價／限價、ROD／IOC／FOK 開放哪些
- `[TBD]` 選擇權：單式履約價與 CALL／PUT 如何進入下單 `InstrumentId`
- `[TBD]` 同一憑證下證券帳與期貨期權帳如何寫進 `accounts.json`
- `[TBD]` 證券張數／金額上限、選擇權口數上限
- `[TBD]` Live 是否要求 overlay／catalog `verified: true`

## 3. 核准前行為

- 行情、列表、回補、圖表可使用 REQ-012。
- 任何證券或選擇權 `OrderRequest` → Denied。
