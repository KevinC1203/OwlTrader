# REQ-004 風險控管

狀態：**Approved v1.0**  
通用規則：依 [`docs/README.md`](../README.md)  
設定範本： [`docs/config/templates/risk.json`](../config/templates/risk.json)、[`runtime.json`](../config/templates/runtime.json)

## 1. 原則

所有委託（含策略與手動）送出前必經風控。不通過即 Denied 並記錄原因。風控無法判斷時拒絕。

## 2. 檢查項目

下列限額與閾值 **皆須**自設定檔載入（啟動時必填，無程式預設值）：

1. 停機開關（Kill Switch）
2. 交易時段、連線與對帳狀態（未完成對帳視同不可交易）
3. 單筆口數（不得高於交易所上限，REQ-000）
4. 最大部位：買方曝險 = 淨部位 + 未結買單 LeavesQty + 本單；賣方對稱。未結賣單不可抵減買方曝險
5. 當日虧損上限（已實現 + 未實現），鍵名見 `risk.json` `maxDailyLoss`
6. 限價偏離參考價、超出當日漲跌停（REQ-000 `PriceLimits`），`limitPriceMaxDeviationPct`
7. 行情過期（`runtime.marketDataMaxStalenessSeconds`）
8. 下單頻率（`maxOrdersPerSecond`）
9. 保證金（`marginCheck.enabled`；`marginSnapshotMaxAgeSeconds`）。若 adapter `supportsMarginQuery=false` 且 enabled=true → **拒絕 Live 啟動**（REQ-011）

## 3. 規則

- Unknown 委託計入曝險。
- 停機開關觸發後禁止新單，允許刪單；`risk.killSwitch.autoFlattenOnTrigger`（必填 bool）：`true` 時觸發減倉流程（實作依 ADR／後續 spec），`false` 時僅停新單與允許刪單。
- 虧損上限觸發後僅允許減倉單。減倉：成交後部位絕對值變小且不反向（含未結平倉單）。
- 解除停機須人工操作；重啟程式不得自動解除。

## 4. 驗收標準（測試值：最大部位 5）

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