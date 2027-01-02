// @vitest-environment happy-dom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type {
  ScannerBootstrapDto,
  ScannerRunnerSnapshotDto,
  ScannerStrategyEntry,
  ScannerSubscriptionBudgetDto,
  ScannerSymbolDetailDto,
} from './scannerApi';
import { renderScannerHub, resolveWsShardStatusLabel, teardownScannerHub } from './scannerHubPage';
import { openScannerUniverseModal } from './scannerUniverseModal';
import { mountStrategyScriptModal } from './strategyScriptModal';

class MockEventSource {
  static instances: MockEventSource[] = [];
  static readonly CONNECTING = 0;
  static readonly OPEN = 1;
  static readonly CLOSED = 2;

  readonly url: string;
  readyState = MockEventSource.OPEN;
  closed = false;
  onopen: ((ev: Event) => void) | null = null;
  onmessage: ((ev: MessageEvent<string>) => void) | null = null;
  onerror: ((ev: Event) => void) | null = null;

  constructor(url: string) {
    this.url = url;
    MockEventSource.instances.push(this);
  }

  close(): void {
    this.closed = true;
    this.readyState = MockEventSource.CLOSED;
  }
}

function makeEntry(overrides: Partial<ScannerStrategyEntry> = {}): ScannerStrategyEntry {
  return {
    id: 'spread-sim',
    displayName: '跨月價差掃描',
    strategyId: 'calendar-spread-scanner',
    strategyKind: 'MultiSymbolScanner',
    executionMode: 'sim',
    accountId: 'FUBON-01',
    enabled: true,
    universeSource: 'taifex-all-calendar-spreads',
    universeFilter: {
      productPrefixes: ['TX', 'MX'],
      explicitSymbols: [],
      minNearExpiry: null,
      maxFarExpiry: null,
      spreadsOnly: true,
    },
    subscribeBooks: true,
    subscribeTrades: true,
    timerIntervalMs: 1000,
    pointValueTwd: 200,
    feePerLotTwd: 40,
    strategyParameters: {
      EntryAskThreshold: '-10',
      OrderLots: '1',
    },
    riskLimits: {
      maxWorkingOrders: 20,
      maxTotalOpenLots: 10,
      maxOrdersPerSecond: 5,
      maxDailyLossTwd: 50000,
    },
    ...overrides,
  };
}

function makeBootstrap(entries: ScannerStrategyEntry[]): ScannerBootstrapDto {
  return {
    selectedEntryId: entries[0]?.id ?? null,
    entries,
    entrySummaries: entries.map((entry, idx) => ({
      entry,
      state: idx === 0 ? 'Running' : 'Stopped',
      lastError: null,
      monitoredSymbols: idx === 0 ? 380 : 120,
      openPositions: idx === 0 ? 3 : 0,
      workingOrders: idx === 0 ? 2 : 0,
      realizedPnL: idx === 0 ? 3000 : 0,
      unrealizedPnL: idx === 0 ? 1200 : 0,
      totalPnL: idx === 0 ? 4200 : 0,
    })),
    registeredStrategies: [
      {
        id: 'calendar-spread-scanner',
        displayName: '跨月價差掃描策略',
        description: 'TAIFEX 跨月價差盤口掃描',
        isScript: true,
        sourceFile: 'CalendarSpreadScannerStrategy.cs',
        kind: 'MultiSymbolScanner',
        parameters: [
          {
            name: 'EntryAskThreshold',
            displayName: '進場賣一門檻',
            kind: 'decimal',
            defaultValue: '-10',
            min: -1000,
            max: 1000,
            step: 0.5,
          },
          {
            name: 'OrderLots',
            displayName: '每筆口數',
            kind: 'int',
            defaultValue: '1',
            min: 1,
            max: 50,
            step: 1,
          },
        ],
        columns: [{ key: 'spreadWidth', label: '點差', align: 'right' }],
      },
    ],
    poolHealth: {
      activeShards: 3,
      maxShards: 7,
      totalSubscriptions: 760,
      capacitySubscriptions: 900,
      shards: [
        { shardIndex: 0, state: 'Connected', subscriptionCount: 300, maxSubscriptions: 300, reconnectCount: 0 },
        { shardIndex: 1, state: 'Connected', subscriptionCount: 300, maxSubscriptions: 300, reconnectCount: 0 },
        { shardIndex: 2, state: 'Connected', subscriptionCount: 160, maxSubscriptions: 300, reconnectCount: 0 },
      ],
    },
    liveCalendarSpreadOrdersEnabled: false,
  };
}

function makeSnapshot(entryId: string, executionMode: string, state: string): ScannerRunnerSnapshotDto {
  const rows = Array.from({ length: 120 }, (_, i) => ({
    symbol: i === 0 ? 'TX202701/202702' : `MX${String(i).padStart(3, '0')}/02`,
    nearLeg: i === 0 ? 'TX202701' : `MX${String(i).padStart(3, '0')}`,
    farLeg: i === 0 ? 'TX202702' : 'MX202702',
    bid1: -12,
    bid1Qty: 5,
    ask1: -11,
    ask1Qty: 8,
    lastPrice: -12,
    lastQty: 1,
    spreadWidth: 1,
    signalState: i === 0 ? 'Triggered' : 'Watching',
    signalReason: i === 0 ? 'Ask <= -10' : '',
    positionQty: i === 0 ? 1 : 0,
    workingOrderCount: i === 0 ? 1 : 0,
    unrealizedPnL: i === 0 ? 400 : 0,
    customColumns: { spreadWidth: '1.0' },
    updatedAtMs: 1_700_000_000_000,
  }));

  return {
    entryId,
    strategyId: 'calendar-spread-scanner',
    executionMode,
    state,
    lastError: null,
    kpi: {
      monitoredSymbols: 380,
      activeSignals: 4,
      workingOrders: 2,
      openPositions: 3,
      totalOpenLots: 5,
      faultedSymbols: 0,
      realizedPnL: 3000,
      unrealizedPnL: 1200,
      totalPnL: 4200,
      totalQuotesProcessed: 5000,
      totalTradesProcessed: 120,
      avgCallbackMicros: 42,
    },
    columns: [{ key: 'spreadWidth', label: '點差', align: 'right' }],
    rows,
    recentLogs: [
      {
        timestampMs: 1_700_000_000_000,
        level: 'Information',
        symbol: 'TX202701/202702',
        message: 'Ask 觸發進場門檻',
      },
    ],
    capturedAtMs: 1_700_000_000_000,
  };
}

function makeSymbolDetail(): ScannerSymbolDetailDto {
  return {
    symbol: 'TX202701/202702',
    nearLeg: 'TX202701',
    farLeg: 'TX202702',
    bids: [
      { price: -12, size: 5 },
      { price: -13, size: 12 },
      { price: -14, size: 20 },
      { price: -15, size: 8 },
      { price: -16, size: 4 },
    ],
    asks: [
      { price: -11, size: 8 },
      { price: -10, size: 15 },
      { price: -9, size: 10 },
      { price: -8, size: 6 },
      { price: -7, size: 3 },
    ],
    lastPrice: -12,
    lastQty: 1,
    position: {
      netQuantity: 1,
      avgEntryPrice: -12,
      realizedPnL: 200,
      unrealizedPnL: 400,
    },
    workingOrders: [
      {
        clientOrderId: 'CL-001',
        orderId: 'ORD-001',
        symbol: 'TX202701',
        side: 'Buy',
        limitPrice: -12,
        quantity: 1,
        filledQuantity: 0,
        timeInForce: 'IOC',
        status: 'Working',
        isSpreadOrder: true,
        secondLegSymbol: 'TX202702',
        secondLegSide: 'Sell',
        reason: null,
        updatedAtMs: 1_700_000_000_000,
      },
    ],
    recentFills: [
      {
        fillId: 'FILL-001',
        orderId: 'ORD-000',
        clientOrderId: 'CL-000',
        symbol: 'TX202701/202702',
        side: 'Buy',
        price: -12,
        quantity: 1,
        commission: 40,
        timestampMs: 1_700_000_000_000,
      },
    ],
    events: [
      {
        timestampMs: 1_700_000_000_000,
        level: 'Information',
        symbol: 'TX202701/202702',
        message: '觸發跨月價差買進委託 CL-001',
      },
    ],
    updatedAtMs: 1_700_000_000_000,
  };
}

function jsonResponse(payload: unknown, status = 200): Response {
  return new Response(JSON.stringify(payload), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

async function flushUi(): Promise<void> {
  await Promise.resolve();
  await new Promise((resolve) => setTimeout(resolve, 0));
}

beforeEach(() => {
  MockEventSource.instances = [];
  (globalThis as { __OWL_CHART_API__?: string }).__OWL_CHART_API__ = 'http://127.0.0.1:5000';
  vi.stubGlobal('EventSource', MockEventSource);
});

afterEach(() => {
  teardownScannerHub();
  document.body.innerHTML = '';
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  delete (globalThis as { __OWL_CHART_API__?: string }).__OWL_CHART_API__;
});

describe('REQ014_AC08 scannerHubPage workspace', () => {
  it('renders sidebar, KPI bar with WS shard health 3/7, virtualized table, opens 5-level depth + orders/logs drawer on row click, and closes SSE streams on switch/teardown', async () => {
    const simEntry = makeEntry({ id: 'spread-sim', displayName: '跨月價差掃描', executionMode: 'sim' });
    const liveEntry = makeEntry({ id: 'spread-live', displayName: '實盤價差策略', executionMode: 'live' });
    const bootstrap = makeBootstrap([simEntry, liveEntry]);

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.endsWith('/api/scanner/bootstrap')) {
        return jsonResponse(bootstrap);
      }
      if (url.endsWith('/api/scanner/entries/spread-sim/snapshot')) {
        return jsonResponse(makeSnapshot('spread-sim', 'sim', 'Running'));
      }
      if (url.endsWith('/api/scanner/entries/spread-live/snapshot')) {
        return jsonResponse(makeSnapshot('spread-live', 'live', 'Stopped'));
      }
      if (url.includes('/api/scanner/entries/spread-sim/symbols/TX202701%2F202702/detail')) {
        return jsonResponse(makeSymbolDetail());
      }
      return jsonResponse({ detail: `Unexpected URL: ${url}` }, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    const root = document.createElement('section');
    document.body.append(root);

    await renderScannerHub(root, {
      getAccountId: () => 'FUBON-01',
      setStatus: vi.fn(),
    });
    await flushUi();

    // Sidebar list shows both entries with SIM / LIVE badges
    const sidebarItems = root.querySelectorAll('.owl-scanner-list__item');
    expect(sidebarItems).toHaveLength(2);
    expect(root.querySelector('.owl-scanner-sidebar')?.textContent).toContain('跨月價差掃描');
    expect(root.querySelector('.owl-scanner-sidebar')?.textContent).toContain('SIM');
    expect(root.querySelector('.owl-scanner-sidebar')?.textContent).toContain('LIVE');

    // KPI bar shows WS shard health 3/7 and subscription count 760/900
    const kpiText = root.querySelector('.owl-scanner-kpi')?.textContent ?? '';
    expect(kpiText).toContain('3/7');
    expect(kpiText).toContain('760/900');
    expect(kpiText).toContain('380');

    // Virtualized table renders bounded rows and custom column
    const rows = root.querySelectorAll('.owl-scanner-row');
    expect(rows.length).toBeGreaterThan(0);
    expect(rows.length).toBeLessThan(45);
    expect(root.querySelector('.owl-scanner-table-host')?.textContent).toContain('點差');
    expect(root.querySelector('.owl-scanner-table-host')?.textContent).toContain('TX202701/202702');

    // SSE stream opened for spread-sim
    expect(MockEventSource.instances).toHaveLength(1);
    expect(MockEventSource.instances[0].url).toContain('/api/scanner/entries/spread-sim/stream');
    expect(MockEventSource.instances[0].closed).toBe(false);

    // Click row to open 5-level depth + orders/logs drawer
    const firstRow = root.querySelector<HTMLElement>('.owl-scanner-row[data-symbol="TX202701/202702"]');
    expect(firstRow).not.toBeNull();
    firstRow!.click();
    await flushUi();

    const drawer = root.querySelector<HTMLElement>('.owl-scanner-drawer');
    expect(drawer).not.toBeNull();
    expect(drawer!.hidden).toBe(false);
    const drawerText = drawer!.textContent ?? '';
    expect(drawerText).toContain('TX202701/202702');
    // 5-level depth bids & asks
    expect(drawerText).toContain('-16');
    expect(drawerText).toContain('-7');
    // Working order & fill & log
    expect(drawerText).toContain('CL-001');
    expect(drawerText).toContain('FILL-001');
    expect(drawerText).toContain('觸發跨月價差買進委託 CL-001');

    // Switching sidebar entry closes previous SSE stream and opens new one
    const secondItem = root.querySelector<HTMLElement>('.owl-scanner-list__item[data-entry-id="spread-live"]');
    expect(secondItem).not.toBeNull();
    secondItem!.click();
    await flushUi();

    expect(MockEventSource.instances[0].closed).toBe(true);
    expect(MockEventSource.instances).toHaveLength(2);
    expect(MockEventSource.instances[1].url).toContain('/api/scanner/entries/spread-live/stream');

    // Teardown closes active SSE stream
    teardownScannerHub();
    expect(MockEventSource.instances[1].closed).toBe(true);
  });
});

describe('REQ014_AC09 scannerHubPage live execution confirmation & rejection banner', () => {
  it('prompts explicit confirm before starting LIVE mode and renders backend rejection cleanly in banner', async () => {
    const liveEntry = makeEntry({ id: 'spread-live', displayName: '實盤跨月掃描', executionMode: 'live' });
    const bootstrap = makeBootstrap([liveEntry]);
    bootstrap.entrySummaries[0].state = 'Stopped';

    const startCalls: string[] = [];
    const rejectionMessage =
      'Live calendar spread orders are disabled. Enable EnableLiveCalendarSpreadOrders after ADR-009/REQ-014 approval.';

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith('/api/scanner/bootstrap')) {
        return jsonResponse(bootstrap);
      }
      if (url.endsWith('/api/scanner/entries/spread-live/snapshot')) {
        return jsonResponse(makeSnapshot('spread-live', 'live', 'Stopped'));
      }
      if (url.endsWith('/api/scanner/entries/spread-live/start') && init?.method === 'POST') {
        startCalls.push(url);
        return jsonResponse({ title: 'Conflict', detail: rejectionMessage }, 409);
      }
      return jsonResponse({ detail: `Unexpected URL: ${url}` }, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    const confirmMock = vi.fn().mockReturnValueOnce(false).mockReturnValueOnce(true);
    vi.stubGlobal('confirm', confirmMock);

    const root = document.createElement('section');
    document.body.append(root);

    await renderScannerHub(root, {
      getAccountId: () => 'FUBON-01',
      setStatus: vi.fn(),
    });
    await flushUi();

    expect(root.querySelector('.owl-scanner-mode-badge--live')?.textContent).toContain('LIVE');

    // First click: user cancels confirm -> start must NOT be called
    const startBtn = root.querySelector<HTMLButtonElement>('[data-action="toggle-run"]');
    expect(startBtn).not.toBeNull();
    startBtn!.click();
    await flushUi();

    expect(confirmMock).toHaveBeenCalledTimes(1);
    expect(startCalls).toHaveLength(0);

    // Second click: user confirms -> server rejects with 409 -> banner displays rejection cleanly
    startBtn!.click();
    await flushUi();

    expect(confirmMock).toHaveBeenCalledTimes(2);
    expect(startCalls).toHaveLength(1);

    const banner = root.querySelector<HTMLElement>('.owl-scanner-banner');
    expect(banner).not.toBeNull();
    expect(banner!.hidden).toBe(false);
    expect(banner!.textContent).toContain('EnableLiveCalendarSpreadOrders');
  });
});

describe('REQ014_AC10 scannerUniverseModal subscription budget & over-limit block', () => {
  it('displays live shard budget and blocks saving when symbols × channels > 2,100', async () => {
    const entry = makeEntry();
    const budgetOk: ScannerSubscriptionBudgetDto = {
      symbolCount: 380,
      channelsPerSymbol: 2,
      totalSubscriptions: 760,
      requiredShards: 3,
      maxShards: 7,
      maxSubscriptionsPerShard: 300,
      maxTotalSubscriptions: 2100,
      currentActiveSubscriptions: 0,
      combinedTotalSubscriptions: 760,
      combinedRequiredShards: 3,
      withinLimit: true,
      warning: null,
    };
    const budgetOver: ScannerSubscriptionBudgetDto = {
      symbolCount: 1100,
      channelsPerSymbol: 2,
      totalSubscriptions: 2200,
      requiredShards: 8,
      maxShards: 7,
      maxSubscriptionsPerShard: 300,
      maxTotalSubscriptions: 2100,
      currentActiveSubscriptions: 0,
      combinedTotalSubscriptions: 2200,
      combinedRequiredShards: 8,
      withinLimit: false,
      warning: '訂閱數 2200 超過上限 2,100（7 條 WS 連線）',
    };

    let budgetCallCount = 0;
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith('/api/scanner/budget') && init?.method === 'POST') {
        budgetCallCount += 1;
        const body = JSON.parse(String(init.body)) as { universeSource?: string; universeFilter?: { productPrefixes?: string[] } };
        if (body.universeFilter?.productPrefixes?.includes('ALL_OVER')) {
          return jsonResponse(budgetOver);
        }
        return jsonResponse(budgetOk);
      }
      return jsonResponse({ detail: `Unexpected URL: ${url}` }, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    const modalPromise = openScannerUniverseModal(entry);
    await flushUi();

    const dialog = document.querySelector<HTMLElement>('.owl-scanner-universe-dialog');
    expect(dialog).not.toBeNull();
    expect(dialog!.textContent).toContain('380');
    expect(dialog!.textContent).toContain('760');
    expect(dialog!.textContent).toContain('3/7');

    const saveBtn = dialog!.querySelector<HTMLButtonElement>('[data-save]');
    expect(saveBtn).not.toBeNull();
    expect(saveBtn!.disabled).toBe(false);

    // Trigger over-limit budget (> 2,100)
    const prefixesInput = dialog!.querySelector<HTMLInputElement>('[data-field="productPrefixes"]');
    expect(prefixesInput).not.toBeNull();
    prefixesInput!.value = 'ALL_OVER';
    prefixesInput!.dispatchEvent(new Event('input', { bubbles: true }));
    await flushUi();

    expect(budgetCallCount).toBeGreaterThanOrEqual(2);
    expect(saveBtn!.disabled).toBe(true);
    expect(dialog!.querySelector('.owl-scanner-budget-warning')?.textContent).toContain('2,100');

    // Return within limit and save
    prefixesInput!.value = 'TX,MX';
    prefixesInput!.dispatchEvent(new Event('input', { bubbles: true }));
    await flushUi();

    expect(saveBtn!.disabled).toBe(false);
    saveBtn!.click();

    const result = await modalPromise;
    expect(result).not.toBeNull();
    expect(result!.universeFilter.productPrefixes).toEqual(['TX', 'MX']);
    expect(result!.subscribeBooks).toBe(true);
    expect(result!.subscribeTrades).toBe(true);
  });
});

describe('REQ014_AC08 strategyScriptModal script kind template picker', () => {
  it('offers ChartBar vs MultiSymbolScanner kind selector and loads scanner template from backend API', async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.endsWith('/api/chart/strategies/scripts')) {
        return jsonResponse({ scripts: [] });
      }
      if (url.includes('/api/chart/strategy-scripts/template?kind=multiSymbolScanner')) {
        return jsonResponse({
          kind: 'multiSymbolScanner',
          suggestedFileName: 'CustomSpreadScannerStrategy.cs',
          label: '多標的即時掃描策略 (ScannerStrategyBase)',
          source: 'public sealed class CustomSpreadScannerStrategy : ScannerStrategyBase {}',
        });
      }
      return jsonResponse({ detail: `Unexpected URL: ${url}` }, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    const host = document.createElement('div');
    document.body.append(host);
    const modal = mountStrategyScriptModal(host, {
      onCatalogRefresh: async () => {},
    });

    modal.open();
    await flushUi();

    const kindSelect = host.querySelector<HTMLSelectElement>('[data-script-kind]');
    expect(kindSelect).not.toBeNull();
    const optionTexts = Array.from(kindSelect!.options).map((o) => o.textContent ?? '');
    expect(optionTexts.some((t) => t.includes('StrategyBase'))).toBe(true);
    expect(optionTexts.some((t) => t.includes('ScannerStrategyBase'))).toBe(true);

    kindSelect!.value = 'multiSymbolScanner';
    kindSelect!.dispatchEvent(new Event('change', { bubbles: true }));
    await flushUi();

    const fileInput = host.querySelector<HTMLInputElement>('[data-filename]');
    const sourceArea = host.querySelector<HTMLTextAreaElement>('[data-source]');
    expect(fileInput?.value).toBe('CustomSpreadScannerStrategy.cs');
    expect(sourceArea?.value).toContain('ScannerStrategyBase');

    modal.destroy();
  });

  it('falls back cleanly to embedded ScannerStrategyBase template if backend template endpoint fails', async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.endsWith('/api/chart/strategies/scripts')) {
        return jsonResponse({ scripts: [] });
      }
      if (url.includes('/api/chart/strategy-scripts/template')) {
        return jsonResponse({ detail: 'Server error' }, 500);
      }
      return jsonResponse({ detail: `Unexpected URL: ${url}` }, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    const host = document.createElement('div');
    document.body.append(host);
    const modal = mountStrategyScriptModal(host, {
      onCatalogRefresh: async () => {},
    });

    modal.open({ kind: 'multiSymbolScanner', createNew: true });
    await flushUi();

    const fileInput = host.querySelector<HTMLInputElement>('[data-filename]');
    const sourceArea = host.querySelector<HTMLTextAreaElement>('[data-source]');
    expect(fileInput?.value).toBe('CustomSpreadScannerStrategy.cs');
    expect(sourceArea?.value).toContain('ScannerStrategyBase');

    modal.destroy();
  });

  it('blocks saving in universe modal when both books and trades channels are unchecked and supports custom-list symbols', async () => {
    const entry = makeEntry();
    const budgetCustom: ScannerSubscriptionBudgetDto = {
      symbolCount: 2,
      channelsPerSymbol: 2,
      totalSubscriptions: 4,
      requiredShards: 1,
      maxShards: 7,
      maxSubscriptionsPerShard: 300,
      maxTotalSubscriptions: 2100,
      currentActiveSubscriptions: 0,
      combinedTotalSubscriptions: 4,
      combinedRequiredShards: 1,
      withinLimit: true,
      warning: null,
    };

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith('/api/scanner/budget') && init?.method === 'POST') {
        return jsonResponse(budgetCustom);
      }
      return jsonResponse({ detail: `Unexpected URL: ${url}` }, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    const modalPromise = openScannerUniverseModal(entry);
    await flushUi();

    const dialog = document.querySelector<HTMLElement>('.owl-scanner-universe-dialog')!;
    const sourceSelect = dialog.querySelector<HTMLSelectElement>('[data-field="universeSource"]')!;
    const explicitArea = dialog.querySelector<HTMLTextAreaElement>('[data-field="explicitSymbols"]')!;
    const booksCheck = dialog.querySelector<HTMLInputElement>('[data-field="subscribeBooks"]')!;
    const tradesCheck = dialog.querySelector<HTMLInputElement>('[data-field="subscribeTrades"]')!;
    const saveBtn = dialog.querySelector<HTMLButtonElement>('[data-save]')!;

    sourceSelect.value = 'custom-list';
    sourceSelect.dispatchEvent(new Event('change', { bubbles: true }));
    explicitArea.value = 'TX202701/202702\nMX202701/202702';
    explicitArea.dispatchEvent(new Event('input', { bubbles: true }));
    await flushUi();

    booksCheck.checked = false;
    booksCheck.dispatchEvent(new Event('change', { bubbles: true }));
    tradesCheck.checked = false;
    tradesCheck.dispatchEvent(new Event('change', { bubbles: true }));
    await flushUi();

    expect(saveBtn.disabled).toBe(true);

    booksCheck.checked = true;
    booksCheck.dispatchEvent(new Event('change', { bubbles: true }));
    await flushUi();

    expect(saveBtn.disabled).toBe(false);
    saveBtn.click();

    const result = await modalPromise;
    expect(result).not.toBeNull();
    expect(result!.universeSource).toBe('custom-list');
    expect(result!.universeFilter.explicitSymbols).toEqual(['TX202701/202702', 'MX202701/202702']);
    expect(result!.subscribeBooks).toBe(true);
    expect(result!.subscribeTrades).toBe(false);
  });

  it('applies incoming SSE patches to KPI bar and virtualized rows', async () => {
    const simEntry = makeEntry({ id: 'spread-sim', executionMode: 'sim' });
    const bootstrap = makeBootstrap([simEntry]);

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.endsWith('/api/scanner/bootstrap')) return jsonResponse(bootstrap);
      if (url.endsWith('/api/scanner/entries/spread-sim/snapshot')) {
        return jsonResponse(makeSnapshot('spread-sim', 'sim', 'Running'));
      }
      return jsonResponse({ detail: `Unexpected URL: ${url}` }, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    const root = document.createElement('section');
    document.body.append(root);
    await renderScannerHub(root, { getAccountId: () => 'FUBON-01', setStatus: vi.fn() });
    await flushUi();

    const es = MockEventSource.instances[0];
    expect(es).toBeDefined();
    es.onmessage?.(
      new MessageEvent('message', {
        data: JSON.stringify({
          entryId: 'spread-sim',
          state: 'Running',
          lastError: null,
          kpi: {
            monitoredSymbols: 380,
            activeSignals: 9,
            workingOrders: 4,
            openPositions: 5,
            totalOpenLots: 8,
            faultedSymbols: 0,
            realizedPnL: 5500,
            unrealizedPnL: 1800,
            totalPnL: 7300,
            totalQuotesProcessed: 9000,
            totalTradesProcessed: 200,
            avgCallbackMicros: 38,
          },
          updatedRows: [
            {
              symbol: 'TX202701/202702',
              bid1: -15,
              bid1Qty: 9,
              ask1: -14,
              ask1Qty: 6,
              lastPrice: -15,
              lastQty: 2,
              signalState: 'Triggered',
              signalReason: 'Updated patch',
              positionQty: 2,
              workingOrderCount: 1,
              unrealizedPnL: 900,
              customColumns: { spreadWidth: '1.0' },
              updatedAtMs: 1_700_000_005_000,
            },
          ],
          logs: [],
          timestampMs: 1_700_000_005_000,
        }),
      }),
    );

    expect(root.querySelector('.owl-scanner-kpi')?.textContent).toContain('+5,500');
    expect(root.querySelector('.owl-scanner-table-host')?.textContent).toContain('-15 (9)');
  });

  it('clears previous symbol detail while loading a newly clicked symbol and avoids flashing loading when refreshing the same symbol', async () => {
    const simEntry = makeEntry({ id: 'spread-sim', executionMode: 'sim' });
    const bootstrap = makeBootstrap([simEntry]);

    let resolveSecondDetail: ((res: Response) => void) | null = null;
    let resolveSameSymbolRefresh: ((res: Response) => void) | null = null;
    let secondSymbolCalls = 0;

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.endsWith('/api/scanner/bootstrap')) return jsonResponse(bootstrap);
      if (url.endsWith('/api/scanner/entries/spread-sim/snapshot')) {
        return jsonResponse(makeSnapshot('spread-sim', 'sim', 'Running'));
      }
      if (url.includes('/symbols/TX202701%2F202702/detail')) {
        return jsonResponse(makeSymbolDetail());
      }
      if (url.includes('/symbols/MX001%2F02/detail')) {
        secondSymbolCalls += 1;
        if (secondSymbolCalls === 1) {
          return new Promise<Response>((resolve) => {
            resolveSecondDetail = resolve;
          });
        }
        return new Promise<Response>((resolve) => {
          resolveSameSymbolRefresh = resolve;
        });
      }
      return jsonResponse({ detail: `Unexpected URL: ${url}` }, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    const root = document.createElement('section');
    document.body.append(root);
    await renderScannerHub(root, { getAccountId: () => 'FUBON-01', setStatus: vi.fn() });
    await flushUi();

    // Open first symbol drawer and verify its detail renders
    const firstRow = root.querySelector<HTMLElement>('.owl-scanner-row[data-symbol="TX202701/202702"]')!;
    firstRow.click();
    await flushUi();

    const drawer = root.querySelector<HTMLElement>('.owl-scanner-drawer')!;
    expect(drawer.textContent).toContain('CL-001');
    expect(drawer.textContent).toContain('-16');

    // Click second symbol while its fetch is still pending
    const secondRow = root.querySelector<HTMLElement>('.owl-scanner-row[data-symbol="MX001/02"]')!;
    secondRow.click();
    await Promise.resolve();

    // Must show new symbol header + loading state and NEVER bleed old symbol's depth/orders/fills/logs
    expect(drawer.hidden).toBe(false);
    expect(drawer.textContent).toContain('MX001/02');
    expect(drawer.textContent).toContain('載入五檔盤口與委託詳情');
    expect(drawer.textContent).not.toContain('CL-001');
    expect(drawer.textContent).not.toContain('FILL-001');
    expect(drawer.textContent).not.toContain('-16');
    expect(drawer.textContent).not.toContain('TX202701');

    // Resolve second symbol detail
    resolveSecondDetail!(
      jsonResponse({
        symbol: 'MX001/02',
        nearLeg: 'MX001',
        farLeg: 'MX202702',
        bids: [{ price: -25, size: 7 }],
        asks: [{ price: -24, size: 9 }],
        lastPrice: -25,
        lastQty: 2,
        position: { netQuantity: -2, avgEntryPrice: -24, realizedPnL: 0, unrealizedPnL: 300 },
        workingOrders: [],
        recentFills: [],
        events: [{ timestampMs: 1_700_000_000_000, level: 'Information', symbol: 'MX001/02', message: 'MX001 詳情完成' }],
        updatedAtMs: 1_700_000_000_000,
      } satisfies ScannerSymbolDetailDto),
    );
    await flushUi();

    expect(drawer.textContent).toContain('MX001 詳情完成');
    expect(drawer.textContent).toContain('-25');

    // Same-symbol SSE patch refresh must keep existing detail visible without flashing loading state
    const es = MockEventSource.instances[0];
    es.onmessage?.(
      new MessageEvent('message', {
        data: JSON.stringify({
          entryId: 'spread-sim',
          state: 'Running',
          lastError: null,
          kpi: makeSnapshot('spread-sim', 'sim', 'Running').kpi,
          updatedRows: [
            {
              symbol: 'MX001/02',
              bid1: -26,
              bid1Qty: 11,
              ask1: -25,
              ask1Qty: 4,
              lastPrice: -26,
              lastQty: 1,
              signalState: 'Watching',
              signalReason: '',
              positionQty: -2,
              workingOrderCount: 0,
              unrealizedPnL: 350,
              customColumns: { spreadWidth: '1.0' },
              updatedAtMs: 1_700_000_010_000,
            },
          ],
          logs: [],
          timestampMs: 1_700_000_010_000,
        }),
      }),
    );
    await Promise.resolve();

    expect(secondSymbolCalls).toBe(2);
    expect(drawer.textContent).toContain('MX001 詳情完成');
    expect(drawer.textContent).not.toContain('載入五檔盤口與委託詳情');

    resolveSameSymbolRefresh!(
      jsonResponse({
        symbol: 'MX001/02',
        nearLeg: 'MX001',
        farLeg: 'MX202702',
        bids: [{ price: -26, size: 11 }],
        asks: [{ price: -25, size: 4 }],
        lastPrice: -26,
        lastQty: 1,
        position: { netQuantity: -2, avgEntryPrice: -24, realizedPnL: 0, unrealizedPnL: 350 },
        workingOrders: [],
        recentFills: [],
        events: [{ timestampMs: 1_700_000_010_000, level: 'Information', symbol: 'MX001/02', message: 'MX001 已更新' }],
        updatedAtMs: 1_700_000_010_000,
      } satisfies ScannerSymbolDetailDto),
    );
    await flushUi();
    expect(drawer.textContent).toContain('MX001 已更新');
  });

  it('preserves user column-header sort and viewport scrollTop across repeated snapshot updates and polling fallback', async () => {
    const simEntry = makeEntry({ id: 'spread-sim', executionMode: 'sim' });
    const bootstrap = makeBootstrap([simEntry]);

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith('/api/scanner/bootstrap')) return jsonResponse(bootstrap);
      if (url.endsWith('/api/scanner/entries/spread-sim/snapshot')) {
        return jsonResponse(makeSnapshot('spread-sim', 'sim', 'Running'));
      }
      if (url.endsWith('/api/scanner/entries/spread-sim/stop') && init?.method === 'POST') {
        return jsonResponse(makeSnapshot('spread-sim', 'sim', 'Stopped'));
      }
      return jsonResponse({ detail: `Unexpected URL: ${url}` }, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    const root = document.createElement('section');
    document.body.append(root);
    await renderScannerHub(root, { getAccountId: () => 'FUBON-01', setStatus: vi.fn() });
    await flushUi();

    // User sorts by symbol descending via column header click
    const getSymbolSortBtn = () =>
      root.querySelector<HTMLButtonElement>('.owl-scanner-sort-btn[data-sort-key="symbol"]')!;
    getSymbolSortBtn().click(); // asc
    getSymbolSortBtn().click(); // desc

    const symbolHeaderCell = getSymbolSortBtn().closest('[role="columnheader"]')!;
    expect(symbolHeaderCell.getAttribute('aria-sort')).toBe('descending');

    // User scrolls table viewport down
    const viewport = root.querySelector<HTMLElement>('.owl-scanner-vtable__viewport')!;
    viewport.scrollTop = 560;
    viewport.dispatchEvent(new Event('scroll'));
    expect(viewport.scrollTop).toBe(560);

    // Trigger a snapshot update via Stop button (calls applySnapshot)
    const toggleBtn = root.querySelector<HTMLButtonElement>('[data-action="toggle-run"]')!;
    toggleBtn.click();
    await flushUi();

    expect(viewport.scrollTop).toBe(560);
    expect(
      root.querySelector('.owl-scanner-sort-btn[data-sort-key="symbol"]')?.closest('[role="columnheader"]')?.getAttribute('aria-sort'),
    ).toBe('descending');

    // Trigger SSE error -> polling fallback tick (fetches /snapshot and applies update once)
    const es = MockEventSource.instances[0];
    es.readyState = MockEventSource.CLOSED;
    es.onerror?.(new Event('error'));
    await flushUi();

    expect(viewport.scrollTop).toBe(560);
    expect(
      root.querySelector('.owl-scanner-sort-btn[data-sort-key="symbol"]')?.closest('[role="columnheader"]')?.getAttribute('aria-sort'),
    ).toBe('descending');
  });

  it('derives KPI WS shard status label accurately from pool.shards states and defaults create-modal feePerLotTwd to 50', async () => {
    expect(
      resolveWsShardStatusLabel({
        activeShards: 0,
        maxShards: 7,
        totalSubscriptions: 0,
        capacitySubscriptions: 2100,
        shards: [],
      }),
    ).toBe('待機');

    expect(
      resolveWsShardStatusLabel({
        activeShards: 2,
        maxShards: 7,
        totalSubscriptions: 400,
        capacitySubscriptions: 2100,
        shards: [
          { shardIndex: 0, state: 'Simulated', subscriptionCount: 300, maxSubscriptions: 300, reconnectCount: 0 },
          { shardIndex: 1, state: 'Simulated', subscriptionCount: 100, maxSubscriptions: 300, reconnectCount: 0 },
        ],
      }),
    ).toBe('模擬');

    expect(
      resolveWsShardStatusLabel({
        activeShards: 2,
        maxShards: 7,
        totalSubscriptions: 400,
        capacitySubscriptions: 2100,
        shards: [
          { shardIndex: 0, state: 'Connected', subscriptionCount: 300, maxSubscriptions: 300, reconnectCount: 0 },
          { shardIndex: 1, state: 'Connected', subscriptionCount: 100, maxSubscriptions: 300, reconnectCount: 0 },
        ],
      }),
    ).toBe('正常');

    expect(
      resolveWsShardStatusLabel({
        activeShards: 2,
        maxShards: 7,
        totalSubscriptions: 400,
        capacitySubscriptions: 2100,
        shards: [
          { shardIndex: 0, state: 'Connected', subscriptionCount: 300, maxSubscriptions: 300, reconnectCount: 0 },
          { shardIndex: 1, state: 'Reconnecting', subscriptionCount: 100, maxSubscriptions: 300, reconnectCount: 1 },
        ],
      }),
    ).toBe('降級');

    expect(
      resolveWsShardStatusLabel({
        activeShards: 2,
        maxShards: 7,
        totalSubscriptions: 400,
        capacitySubscriptions: 2100,
        shards: [
          { shardIndex: 0, state: 'Connected', subscriptionCount: 300, maxSubscriptions: 300, reconnectCount: 0 },
          { shardIndex: 1, state: 'Faulted', subscriptionCount: 100, maxSubscriptions: 300, reconnectCount: 5 },
        ],
      }),
    ).toBe('異常');

    // Verify KPI displays '模擬' for simulated shards and create modal submits feePerLotTwd: 50
    const simEntry = makeEntry({ id: 'spread-sim', executionMode: 'sim' });
    const bootstrap = makeBootstrap([simEntry]);
    bootstrap.poolHealth = {
      activeShards: 1,
      maxShards: 7,
      totalSubscriptions: 120,
      capacitySubscriptions: 2100,
      shards: [
        { shardIndex: 0, state: 'Simulated', subscriptionCount: 120, maxSubscriptions: 300, reconnectCount: 0 },
      ],
    };

    let createdPayload: Partial<ScannerStrategyEntry> | null = null;
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith('/api/scanner/bootstrap')) return jsonResponse(bootstrap);
      if (url.endsWith('/api/scanner/entries/spread-sim/snapshot')) {
        return jsonResponse(makeSnapshot('spread-sim', 'sim', 'Running'));
      }
      if (url.endsWith('/api/scanner/entries') && init?.method === 'POST') {
        createdPayload = JSON.parse(String(init.body)) as Partial<ScannerStrategyEntry>;
        return jsonResponse(makeEntry({ id: 'created-50', ...createdPayload }));
      }
      if (url.endsWith('/api/scanner/entries/created-50/snapshot')) {
        return jsonResponse(makeSnapshot('created-50', 'sim', 'Stopped'));
      }
      return jsonResponse({ detail: `Unexpected URL: ${url}` }, 404);
    });
    vi.stubGlobal('fetch', fetchMock);

    const root = document.createElement('section');
    document.body.append(root);
    await renderScannerHub(root, { getAccountId: () => 'FUBON-01', setStatus: vi.fn() });
    await flushUi();

    expect(root.querySelector('[data-role="kpi"]')?.textContent).toContain('1/7 模擬 (120/2100)');

    root.querySelector<HTMLButtonElement>('[data-action="add-strategy"]')?.click();
    await flushUi();
    document.querySelector<HTMLButtonElement>('.owl-scanner-create-modal [data-create]')?.click();
    await flushUi();

    expect(createdPayload).not.toBeNull();
    expect(createdPayload!.feePerLotTwd).toBe(50);
  });
});
