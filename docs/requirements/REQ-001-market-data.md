# REQ-001 行情資料
狀態：Approved v0.1（已核准 2026-12-12 Asia/Taipei；得據以實作。未解決之 `[TBD]` 仍拒絕啟動）
通用規則：依 docs/README.md

## 1. 來源
富邦期貨行情 WebSocket：trades、books、candles、aggregates。日盤與夜盤分開訂閱（afterHours）。

## 2. 內部成交事件
| 欄位 | 規則 |
|---|---|
| Instrument | 商品 + 到期月 |
| Price / Size | decimal / int |
| ExchangeTime | 來源 time（範例為 Unix 微秒），存 UTC |
| ReceiveTime | 本機接收時間 |
| Serial | 來源流水號 |
| Session / TradingDate | 日盤或夜盤；夜盤歸次一交易日 |
| IsTrial | 試撮旗標 |

## 3. 規則
- 一則訊息的 trades 是陣列，逐筆處理。
- 試撮（isTrial = true）不得進入 K 線、訊號、撮合、風控參考價。需使用 v1.1 連線、SDK v2.2.9 以上。
- 交易時段取自商品規格（REQ-000），不同商品可不同，也可能無夜盤。交易日由行事曆決定，不以日期加一推算。
- 1 分 K：左閉右開，以起始時間標記；無成交不補 K。
- 成交與回報事件不得丟棄；五檔可只保留最新。
- 斷線重連後重新訂閱，缺口期間標記為不完整，不得靜默接續。
- 行情逾設定之秒數未更新視為過期，通知風控（`staleQuoteSecondsDay` 預設 30、夜盤 `staleQuoteSecondsNight` 預設 60；見 REQ-004 與 `risk.limits.schema.json`）。
- 限制：WebSocket 300 訂閱、7 連線；日內與快照 300 次/分；歷史 60 次/分。

## 4. 資料契約（已定案）
- **serial**：於每 `(商品, 時段, 訂閱)` 範圍內單調遞增；重連後 serial 重置視為 **缺口**，標記不完整、不靜默補洞。去重：`(Instrument, Serial, ExchangeTime)`。
- **total.tradeVolume**：僅輔助一致性檢查（Δvolume 與成交加總不符時告警）；漏筆權威依 **serial + 成交事件必達**。
- **K 線**：策略與回測以 **INTERNAL** 成交聚合為準（左閉右開、分鐘起始時間標記，見 REQ-001 AC-01/02 與 DOMAIN_MODEL §4.4）。富邦官方 `candles` 為 **EXTERNAL**，匯入前須實測時間戳；開盤後第一筆非試撮成交歸當根分 K。

## 5. 驗收標準
| AC | 輸入 | 預期 |
|---|---|---|
| 01 | 09:00:00 價 100 量 1、09:00:59 價 102 量 2 | 09:00 K：O100 H102 L100 C102 V3 |
| 02 | 09:01:00.000 的成交 | 歸 09:01 K |
| 03 | 試撮價 999 | K 線與最新價不變 |
| 04 | 週五夜盤成交（次週一為交易日） | TradingDate = 週一 |
| 05 | 斷線後重連 | 重新訂閱，缺口有標記 |
