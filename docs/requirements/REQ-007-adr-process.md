# REQ-007 架構決策紀錄（ADR）制度

狀態：**Approved v1.0**（不得據以改寫既有 Accepted ADR 之決定內文；REQ 核准不自動將 Proposed ADR 升為 Accepted）

## 1. 範圍

建立並維護 `docs/decisions/` 下的 ADR：索引、範本、狀態生命週期，以及與 `AGENTS.md`、架構規格的分工。

## 2. 需求

- 所有架構級決策須有可追溯 ADR 或明確引用既有 ADR。
- ADR-001～006 為初版決策集；核准前狀態為 Proposed。
- 新增決策須使用範本並更新索引（`docs/decisions/README.md`）。

## 3. 驗收標準

見 `docs/decisions/README.md` 一節 **驗收標準（REQ-007）** AC-01～AC-05。

## 4. 實作產物（文件，非程式）

| 產物 | 路徑 |
| --- | --- |
| ADR 索引與流程 | `docs/decisions/README.md` |
| ADR 範本 | `docs/decisions/ADR-TEMPLATE.md` |
| ADR 本文 | `docs/decisions/ADR-*.md` |