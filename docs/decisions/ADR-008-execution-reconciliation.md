# ADR-008 執行對帳
狀態：Accepted（已接受）  
核准：專案負責人 · 2025-12-12

## 背景
外部券商為訂單／成交的運行時真相來源，但查詢窗口有限、回報可能遺失或亂序。Nautilus **execution reconciliation** 要求在啟動與運行期將內部狀態與 venue 對齊，且避免盲目重送。

## 決定
- **Startup reconciliation**（Live／重啟 replay 之後）：在策略或新委託送出前，將核心內訂單、部位與券商查詢結果在 **bounded window** 內比對；不一致 → **fail-closed**（禁止新單，直至人工或自動修復流程完成）。門檻與輪詢間隔由執行對帳設定提供（`docs/config/templates/execution-reconciliation.json`，啟動必填）。
- **Runtime**：訂單狀態 `Unknown`、斷線恢復、刪單回覆不明等 → 進入查詢／對帳迴圈；不得以同一 `ClientOrderId` **盲重送**。
- **FilledHistory** 超出可查天數（REQ-002）之成交：標記需人工處理，不得假設與 journal 一致而自動送單。
- **Fill 冪等**：成交 dedup key（vendor `FillId` 或文件化公式）見 integration 對照表；重複 fill ingress 不得重複計入部位。
- 與 ADR-006 分工：**journal** 為權威事件序與意圖記錄；**venue 查詢**為外部真相校驗。兩者衝突時 fail-closed，並記錄稽核事件。

## 未採用方案
僅信 journal 不查券商。不一致時自動以 journal 為準送單。無界查詢全歷史訂單。

## 代價與重新檢討條件
啟動變慢、API 配額壓力。多帳號或多 venue 時須擴充對帳 scope（另立 ADR 或 REQ 修訂）。

## 關聯
- 相關 ADR：[ADR-006](ADR-006-persistence-recovery.md)、[ADR-007](ADR-007-broker-adapter-boundary.md)
- 相關 REQ：[REQ-002](../requirements/REQ-002-order-management.md) §4、§對帳
- Nautilus 對照：[reconciliation](https://github.com/nautechsystems/nautilus_trader/blob/develop/docs/concepts/execution/reconciliation.md)