# ADR-002 單一 Trading Core Thread 與 Channel
狀態：Accepted（已接受，2026-12-12 Asia/Taipei）

## 背景
SDK callback 來自其他執行緒，委託與部位狀態不可競爭。

## 決定
核心狀態僅由單一消費者修改。外部事件寫入 System.Threading.Channels。核心內不做阻塞 I/O；API 呼叫由外部工作者執行，結果以事件送回。回報不得丟棄，監控佇列深度。

## 未採用方案
多執行緒加鎖：順序不可重現。直接在 callback 處理：重入與阻塞風險。

## 代價與重新檢討條件
策略運算過久會延遲回報。營運 SLA：ingress 處理延遲逾 **500ms** 告警、逾 **2000ms** 停新單並檢討（見 `CoreIngressSla`）。
