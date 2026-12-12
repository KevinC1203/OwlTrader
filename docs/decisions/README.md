# 架構決策紀錄（ADR）

## 目的

記錄 QuantTrading / OwlTrader 的架構決策，供人類核准與 AI 實作時依循。ADR **不取代** `docs/ARCHITECTURE.md`；架構總覽仍以架構規格為準，ADR 記錄**為何**採用某項決定。

Nautilus Trader 概念對照（kernel、adapters、reconciliation、persistence）見各 ADR「關聯」小節。

## 狀態生命週期

| 狀態 | 意義 |
| --- | --- |
| Proposed（待核准） | 草案；**不得**視為已接受的架構約束（見 `AGENTS.md`）。 |
| Accepted（已接受） | 經使用者核准；實作與審查必須遵守。 |
| Superseded（已被取代） | 仍保留於版控；請改循較新 ADR。 |
| Rejected（已否決） | 不採用；僅供歷史參考。 |

**變更規則：** 不得直接改寫 Accepted ADR 的「決定」內文；若決策變更，新增 ADR 並將舊 ADR 標為 Superseded，於新 ADR 中連結舊編號。

## 索引

| 編號 | 標題 | 狀態 | 檔案 |
| --- | --- | --- | --- |
| ADR-001 | 單一 Process | Accepted | [ADR-001-single-process.md](ADR-001-single-process.md) |
| ADR-002 | 單一 Trading Core Thread 與 Channel | Accepted | [ADR-002-event-loop.md](ADR-002-event-loop.md) |
| ADR-003 | 金融計算使用 decimal | Accepted | [ADR-003-decimal-arithmetic.md](ADR-003-decimal-arithmetic.md) |
| ADR-004 | 連續月未 back-adjust | Accepted | [ADR-004-unadjusted-continuous.md](ADR-004-unadjusted-continuous.md) |
| ADR-005 | 時間與事件順序 | Accepted | [ADR-005-time-and-ordering.md](ADR-005-time-and-ordering.md) |
| ADR-006 | 狀態保存與復原 | Accepted | [ADR-006-persistence-recovery.md](ADR-006-persistence-recovery.md) |
| ADR-007 | Broker adapter 與核心邊界 | Accepted | [ADR-007-broker-adapter-boundary.md](ADR-007-broker-adapter-boundary.md) |
| ADR-008 | 執行對帳 | Accepted | [ADR-008-execution-reconciliation.md](ADR-008-execution-reconciliation.md) |
| ADR-009 | 權威交易日曆與 SessionEnded | Accepted | [ADR-009-trading-calendar.md](ADR-009-trading-calendar.md) |
| ADR-010 | 資料完整性與 Crash 政策 | Accepted | [ADR-010-data-integrity-crash-policy.md](ADR-010-data-integrity-crash-policy.md) |

## 新增 ADR

1. 複製 [ADR-TEMPLATE.md](ADR-TEMPLATE.md)。
2. 檔名：`ADR-NNN-簡短英文主題.md`（NNN 為三位數遞增）。
3. 更新本 README 索引。
4. 在 PR 中標明狀態為 Proposed，並請使用者核准後改為 Accepted。

## 驗收標準（REQ-007）

| AC | 情境 | 預期 |
| --- | --- | --- |
| 01 | 檢視 `docs/decisions/README.md` | 含狀態定義、變更規則、完整索引 |
| 02 | 檢視 ADR-001～006 | 皆含：狀態、背景、決定、未採用方案、代價與重新檢討條件 |
| 03 | 新增決策 | 使用 `ADR-TEMPLATE.md`，且索引已更新 |
| 04 | 嘗試修改 Accepted ADR 的「決定」章節而不新增 ADR | 流程違規；應被拒絕或要求改為 Superseded + 新 ADR |
| 05 | AI 實作前讀 ADR | Proposed 僅作設計參考；Accepted 為強制約束（見 `AGENTS.md`） |

**REQ-007 自檢（2025-12-12）：** AC-01～05 滿足；ADR-001～010 皆 Accepted，含「關聯」小節（001～006 於核准時補齊）。

需求全文：[REQ-007-adr-process.md](../requirements/REQ-007-adr-process.md)

## Accept 後實作追蹤

工程 Epic（非 ADR 本體）：[../implementation/EPIC-post-adr-accept.md](../implementation/EPIC-post-adr-accept.md)