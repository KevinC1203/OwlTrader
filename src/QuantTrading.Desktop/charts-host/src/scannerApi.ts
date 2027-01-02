import { apiBase, getJson, sendJson } from './settingsApi';

export interface ScannerUniverseFilterDto {
  productPrefixes: string[];
  explicitSymbols: string[];
  minNearExpiry?: string | null;
  maxFarExpiry?: string | null;
  spreadsOnly: boolean;
}

export interface ScannerRiskLimitsDto {
  maxWorkingOrders: number;
  maxTotalOpenLots: number;
  maxOrdersPerSecond: number;
  maxDailyLossTwd: number;
}

export interface ScannerStrategyEntry {
  id: string;
  displayName?: string | null;
  strategyId: string;
  strategyKind: string;
  executionMode: string;
  accountId?: string | null;
  enabled: boolean;
  universeSource: string;
  universeFilter: ScannerUniverseFilterDto;
  subscribeBooks: boolean;
  subscribeTrades: boolean;
  timerIntervalMs: number;
  pointValueTwd: number;
  feePerLotTwd: number;
  strategyParameters: Record<string, string>;
  riskLimits: ScannerRiskLimitsDto;
  customState?: Record<string, string>;
}

export interface ScannerColumnDto {
  key: string;
  label: string;
  align?: 'left' | 'center' | 'right' | string;
}

export interface ScannerKpiSummaryDto {
  monitoredSymbols: number;
  activeSignals: number;
  workingOrders: number;
  openPositions: number;
  totalOpenLots: number;
  faultedSymbols: number;
  realizedPnL: number;
  unrealizedPnL: number;
  totalPnL: number;
  totalQuotesProcessed: number;
  totalTradesProcessed: number;
  avgCallbackMicros: number;
}

export interface ScannerRowSnapshotDto {
  symbol: string;
  nearLeg?: string | null;
  farLeg?: string | null;
  bid1?: number | null;
  bid1Qty?: number | null;
  ask1?: number | null;
  ask1Qty?: number | null;
  lastPrice?: number | null;
  lastQty?: number | null;
  spreadWidth?: number | null;
  signalState: string;
  signalReason: string;
  positionQty: number;
  avgEntryPrice?: number;
  workingOrderCount: number;
  realizedPnL?: number;
  unrealizedPnL: number;
  customColumns?: Record<string, string>;
  updatedAtMs: number;
}

export interface ScannerOrderBookLevelDto {
  price: number;
  size: number;
}

export interface ScannerSymbolPositionDto {
  netQuantity: number;
  avgEntryPrice: number;
  realizedPnL: number;
  unrealizedPnL: number;
}

export interface ScannerOrderSnapshotDto {
  clientOrderId: string;
  orderId: string;
  symbol: string;
  side: string;
  limitPrice?: number | null;
  quantity: number;
  filledQuantity: number;
  timeInForce: string;
  status: string;
  isSpreadOrder: boolean;
  secondLegSymbol?: string | null;
  secondLegSide?: string | null;
  reason?: string | null;
  updatedAtMs: number;
}

export interface ScannerFillSnapshotDto {
  fillId: string;
  orderId: string;
  clientOrderId: string;
  symbol: string;
  side: string;
  price: number;
  quantity: number;
  commission: number;
  timestampMs: number;
}

export interface ScannerLogEntryDto {
  timestampMs: number;
  level: string;
  symbol?: string | null;
  message: string;
}

export interface ScannerSymbolDetailDto {
  symbol: string;
  nearLeg?: string | null;
  farLeg?: string | null;
  bids: ScannerOrderBookLevelDto[];
  asks: ScannerOrderBookLevelDto[];
  lastPrice?: number | null;
  lastQty?: number | null;
  position: ScannerSymbolPositionDto;
  workingOrders: ScannerOrderSnapshotDto[];
  recentFills: ScannerFillSnapshotDto[];
  events: ScannerLogEntryDto[];
  updatedAtMs: number;
}

export interface ScannerRunnerSnapshotDto {
  entryId: string;
  strategyId: string;
  executionMode: string;
  state: string;
  lastError?: string | null;
  kpi: ScannerKpiSummaryDto;
  columns: ScannerColumnDto[];
  rows: ScannerRowSnapshotDto[];
  recentLogs: ScannerLogEntryDto[];
  capturedAtMs: number;
}

export interface ScannerStreamPatchDto {
  entryId: string;
  state: string;
  lastError?: string | null;
  kpi: ScannerKpiSummaryDto;
  updatedRows: ScannerRowSnapshotDto[];
  logs: ScannerLogEntryDto[];
  timestampMs: number;
}

export interface ScannerWsShardHealthDto {
  shardIndex: number;
  state: string;
  subscriptionCount: number;
  maxSubscriptions: number;
  lastMessageUtc?: string | null;
  reconnectCount: number;
}

export interface ScannerWsPoolHealthDto {
  activeShards: number;
  maxShards: number;
  totalSubscriptions: number;
  capacitySubscriptions: number;
  shards: ScannerWsShardHealthDto[];
}

export interface ScannerUniverseSpec {
  universeSource?: string;
  universeFilter?: Partial<ScannerUniverseFilterDto>;
  subscribeBooks?: boolean;
  subscribeTrades?: boolean;
  excludeEntryId?: string | null;
  symbolCount?: number | null;
}

export interface ScannerSubscriptionBudgetDto {
  symbolCount: number;
  channelsPerSymbol: number;
  totalSubscriptions: number;
  requiredShards: number;
  maxShards: number;
  maxSubscriptionsPerShard: number;
  maxTotalSubscriptions: number;
  currentActiveSubscriptions: number;
  combinedTotalSubscriptions: number;
  combinedRequiredShards: number;
  withinLimit: boolean;
  warning?: string | null;
}

export interface ScannerStrategyParameterDto {
  name: string;
  displayName: string;
  kind: string;
  defaultValue: string;
  min?: number | null;
  max?: number | null;
  step?: number | null;
}

export interface ScannerRegisteredStrategyDto {
  id: string;
  displayName: string;
  description: string;
  isScript: boolean;
  sourceFile?: string | null;
  kind: string;
  parameters: ScannerStrategyParameterDto[];
  columns: ScannerColumnDto[];
}

export interface ScannerEntrySummaryDto {
  entry: ScannerStrategyEntry;
  state: string;
  lastError?: string | null;
  monitoredSymbols: number;
  openPositions: number;
  workingOrders: number;
  realizedPnL: number;
  unrealizedPnL: number;
  totalPnL: number;
}

export interface ScannerBootstrapDto {
  selectedEntryId?: string | null;
  entries: ScannerStrategyEntry[];
  entrySummaries: ScannerEntrySummaryDto[];
  registeredStrategies: ScannerRegisteredStrategyDto[];
  poolHealth: ScannerWsPoolHealthDto;
  liveCalendarSpreadOrdersEnabled: boolean;
}

export interface ScannerDeleteResult {
  deleted: boolean;
  id: string;
}

export type ScannerStreamStatus = 'connecting' | 'streaming' | 'polling' | 'closed';

export interface ScannerStreamCallbacks {
  onPatch: (patch: ScannerStreamPatchDto) => void;
  onSnapshot?: (snapshot: ScannerRunnerSnapshotDto) => void;
  onStatusChange?: (status: ScannerStreamStatus) => void;
  onError?: (error: unknown) => void;
}

export interface ScannerStreamOptions {
  /** Snapshot polling interval in milliseconds during SSE fallback. Default: 1000. */
  pollIntervalMs?: number;
  /** Consecutive EventSource errors before switching to snapshot polling. Default: 3. */
  maxSseErrors?: number;
  /** Milliseconds before retrying SSE after entering polling fallback (0 disables retry). Default: 10000. */
  sseRetryIntervalMs?: number;
}

export interface ScannerStreamHandle {
  close(): void;
}

export async function fetchScannerBootstrap(): Promise<ScannerBootstrapDto> {
  return getJson<ScannerBootstrapDto>('/api/scanner/bootstrap');
}

export async function estimateScannerBudget(spec: ScannerUniverseSpec): Promise<ScannerSubscriptionBudgetDto> {
  return sendJson<ScannerSubscriptionBudgetDto>('/api/scanner/budget', 'POST', spec);
}

export async function createScannerEntry(entry: Partial<ScannerStrategyEntry>): Promise<ScannerStrategyEntry> {
  return sendJson<ScannerStrategyEntry>('/api/scanner/entries', 'POST', entry);
}

export async function updateScannerEntry(
  id: string,
  entry: Partial<ScannerStrategyEntry>,
): Promise<ScannerStrategyEntry> {
  return sendJson<ScannerStrategyEntry>(`/api/scanner/entries/${encodeURIComponent(id)}`, 'PUT', entry);
}

export async function deleteScannerEntry(id: string): Promise<ScannerDeleteResult> {
  return sendJson<ScannerDeleteResult>(`/api/scanner/entries/${encodeURIComponent(id)}`, 'DELETE');
}

export async function startScannerEntry(id: string): Promise<ScannerRunnerSnapshotDto> {
  return sendJson<ScannerRunnerSnapshotDto>(`/api/scanner/entries/${encodeURIComponent(id)}/start`, 'POST');
}

export async function stopScannerEntry(id: string): Promise<ScannerRunnerSnapshotDto> {
  return sendJson<ScannerRunnerSnapshotDto>(`/api/scanner/entries/${encodeURIComponent(id)}/stop`, 'POST');
}

export async function flattenScannerEntry(id: string): Promise<ScannerRunnerSnapshotDto> {
  return sendJson<ScannerRunnerSnapshotDto>(`/api/scanner/entries/${encodeURIComponent(id)}/flatten`, 'POST');
}

export async function fetchScannerSnapshot(id: string): Promise<ScannerRunnerSnapshotDto> {
  return getJson<ScannerRunnerSnapshotDto>(`/api/scanner/entries/${encodeURIComponent(id)}/snapshot`);
}

export async function fetchScannerSymbolDetail(id: string, symbol: string): Promise<ScannerSymbolDetailDto> {
  return getJson<ScannerSymbolDetailDto>(
    `/api/scanner/entries/${encodeURIComponent(id)}/symbols/${encodeURIComponent(symbol)}/detail`,
  );
}

export function openScannerStream(
  entryId: string,
  callbacksOrOnPatch: ScannerStreamCallbacks | ((patch: ScannerStreamPatchDto) => void),
  options: ScannerStreamOptions = {},
): ScannerStreamHandle {
  const callbacks: ScannerStreamCallbacks =
    typeof callbacksOrOnPatch === 'function' ? { onPatch: callbacksOrOnPatch } : callbacksOrOnPatch;

  const pollIntervalMs = Math.max(250, options.pollIntervalMs ?? 1000);
  const maxSseErrors = Math.max(1, options.maxSseErrors ?? 3);
  const sseRetryIntervalMs = Math.max(0, options.sseRetryIntervalMs ?? 10_000);

  let closed = false;
  let source: EventSource | null = null;
  let pollTimer: ReturnType<typeof setInterval> | null = null;
  let retryTimer: ReturnType<typeof setTimeout> | null = null;
  let consecutiveSseErrors = 0;
  let pollInFlight = false;
  let lastStatus: ScannerStreamStatus | null = null;

  function emitStatus(status: ScannerStreamStatus): void {
    if (lastStatus === status) return;
    lastStatus = status;
    callbacks.onStatusChange?.(status);
  }

  function closeEventSource(): void {
    if (!source) return;
    source.onopen = null;
    source.onmessage = null;
    source.onerror = null;
    source.close();
    source = null;
  }

  function stopPolling(): void {
    if (pollTimer !== null) {
      clearInterval(pollTimer);
      pollTimer = null;
    }
    if (retryTimer !== null) {
      clearTimeout(retryTimer);
      retryTimer = null;
    }
  }

  async function pollOnce(): Promise<void> {
    if (closed || pollInFlight) return;
    pollInFlight = true;
    try {
      const snapshot = await fetchScannerSnapshot(entryId);
      if (closed) return;
      callbacks.onSnapshot?.(snapshot);
      callbacks.onPatch({
        entryId: snapshot.entryId,
        state: snapshot.state,
        lastError: snapshot.lastError ?? null,
        kpi: snapshot.kpi,
        updatedRows: snapshot.rows ?? [],
        logs: snapshot.recentLogs ?? [],
        timestampMs: snapshot.capturedAtMs,
      });
    } catch (error) {
      if (!closed) {
        callbacks.onError?.(error);
      }
    } finally {
      pollInFlight = false;
    }
  }

  function startPollingFallback(): void {
    if (closed || pollTimer !== null) return;
    closeEventSource();
    emitStatus('polling');
    void pollOnce();
    pollTimer = setInterval(() => {
      void pollOnce();
    }, pollIntervalMs);

    if (sseRetryIntervalMs > 0 && typeof EventSource !== 'undefined') {
      retryTimer = setTimeout(() => {
        retryTimer = null;
        if (!closed) {
          stopPolling();
          connectSse();
        }
      }, sseRetryIntervalMs);
    }
  }

  function connectSse(): void {
    if (closed) return;
    if (typeof EventSource === 'undefined') {
      startPollingFallback();
      return;
    }

    closeEventSource();
    emitStatus('connecting');
    const url = `${apiBase()}/api/scanner/entries/${encodeURIComponent(entryId)}/stream`;
    let es: EventSource;
    try {
      es = new EventSource(url);
    } catch (error) {
      callbacks.onError?.(error);
      startPollingFallback();
      return;
    }

    source = es;
    es.onopen = () => {
      if (closed || source !== es) return;
      consecutiveSseErrors = 0;
      emitStatus('streaming');
    };

    es.onmessage = (event: MessageEvent<string>) => {
      if (closed || source !== es) return;
      consecutiveSseErrors = 0;
      try {
        const patch = JSON.parse(event.data) as ScannerStreamPatchDto;
        if (patch && typeof patch === 'object') {
          callbacks.onPatch(patch);
        }
      } catch (error) {
        callbacks.onError?.(error);
      }
    };

    es.onerror = (event: Event) => {
      if (closed || source !== es) return;
      consecutiveSseErrors += 1;
      callbacks.onError?.(event);
      if (consecutiveSseErrors >= maxSseErrors || es.readyState === EventSource.CLOSED) {
        startPollingFallback();
      }
    };
  }

  connectSse();

  return {
    close(): void {
      if (closed) return;
      closed = true;
      closeEventSource();
      stopPolling();
      emitStatus('closed');
    },
  };
}
