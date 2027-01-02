// @vitest-environment happy-dom
import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  createScannerEntry,
  deleteScannerEntry,
  estimateScannerBudget,
  fetchScannerBootstrap,
  fetchScannerSnapshot,
  fetchScannerSymbolDetail,
  flattenScannerEntry,
  openScannerStream,
  startScannerEntry,
  stopScannerEntry,
  updateScannerEntry,
  type ScannerRowSnapshotDto,
  type ScannerStreamPatchDto,
} from './scannerApi';
import { mountScannerVirtualTable } from './scannerVirtualTable';

function makeRow(index: number, overrides: Partial<ScannerRowSnapshotDto> = {}): ScannerRowSnapshotDto {
  return {
    symbol: `SP${String(index).padStart(4, '0')}`,
    bid1: -12,
    bid1Qty: 5,
    ask1: -11,
    ask1Qty: 8,
    lastPrice: -12,
    lastQty: 1,
    signalState: 'Watching',
    signalReason: '',
    positionQty: 0,
    workingOrderCount: 0,
    unrealizedPnL: 0,
    customColumns: { spreadWidth: '1.0' },
    updatedAtMs: 1000,
    ...overrides,
  };
}

afterEach(() => {
  document.body.innerHTML = '';
  vi.restoreAllMocks();
  vi.useRealTimers();
  delete (globalThis as { __OWL_CHART_API__?: string }).__OWL_CHART_API__;
});

describe('REQ014_AC08 scannerVirtualTable', () => {
  it('renders only a bounded viewport window for 600 spread rows and displays dynamic strategy columns', () => {
    const host = document.createElement('div');
    document.body.append(host);
    const onSelect = vi.fn();
    const table = mountScannerVirtualTable(host, {
      viewportHeightPx: 420,
      rowHeightPx: 28,
      overscan: 5,
      onSelectSymbol: onSelect,
    });

    table.setColumns([{ key: 'spreadWidth', label: '點差', align: 'right' }]);
    const rows = Array.from({ length: 600 }, (_, i) => ({
      symbol: `SP${String(i).padStart(4, '0')}`,
      bid1: -12,
      bid1Qty: 5,
      ask1: -11,
      ask1Qty: 8,
      lastPrice: -12,
      lastQty: 1,
      signalState: i === 5 ? 'Triggered' : 'Watching',
      signalReason: i === 5 ? 'Bid<=Threshold' : '',
      positionQty: i === 5 ? 1 : 0,
      workingOrderCount: 0,
      unrealizedPnL: i === 5 ? 400 : 0,
      customColumns: { spreadWidth: '1.0' },
      updatedAtMs: 1000,
    }));
    table.setRows(rows);

    const rendered = host.querySelectorAll('.owl-scanner-row');
    expect(rendered.length).toBeLessThan(40);
    expect(host.textContent).toContain('點差');
    expect(host.textContent).toContain('-12');

    table.setFilter('triggered');
    expect(host.querySelectorAll('.owl-scanner-row')).toHaveLength(1);
    expect(host.querySelector('.owl-scanner-row')?.textContent).toContain('SP0005');

    (host.querySelector('.owl-scanner-row') as HTMLElement).click();
    expect(onSelect).toHaveBeenCalledWith('SP0005');
    table.destroy();
  });

  it('keeps DOM bounded under 45 rows across 1000 rows while scrolling to middle and end', () => {
    const host = document.createElement('div');
    document.body.append(host);
    const table = mountScannerVirtualTable(host, {
      viewportHeightPx: 420,
      rowHeightPx: 28,
      overscan: 5,
    });

    const rows = Array.from({ length: 1000 }, (_, i) => makeRow(i));
    table.setSort('symbol', 'asc');
    table.setRows(rows);

    const viewport = host.querySelector('.owl-scanner-vtable__viewport') as HTMLElement;
    expect(viewport).not.toBeNull();
    expect(host.querySelectorAll('.owl-scanner-row').length).toBeLessThan(45);
    expect(host.textContent).toContain('SP0000');

    // Scroll to row 500 (500 * 28 = 14000)
    viewport.scrollTop = 500 * 28;
    viewport.dispatchEvent(new Event('scroll'));

    const midRows = host.querySelectorAll('.owl-scanner-row');
    expect(midRows.length).toBeGreaterThan(0);
    expect(midRows.length).toBeLessThan(45);
    expect(host.textContent).toContain('SP0500');
    expect(host.textContent).not.toContain('SP0000');

    // Scroll to end (999 * 28)
    viewport.scrollTop = 999 * 28;
    viewport.dispatchEvent(new Event('scroll'));

    const endRows = host.querySelectorAll('.owl-scanner-row');
    expect(endRows.length).toBeGreaterThan(0);
    expect(endRows.length).toBeLessThan(45);
    expect(host.textContent).toContain('SP0999');

    table.destroy();
  });

  it('preserves negative and zero spread prices with tabular-nums and never renders blank for zero', () => {
    const host = document.createElement('div');
    document.body.append(host);
    const table = mountScannerVirtualTable(host, {
      viewportHeightPx: 300,
      rowHeightPx: 28,
      overscan: 2,
    });

    table.setSort('symbol', 'asc');
    table.setRows([
      makeRow(1, {
        symbol: 'TXF202607/202608',
        bid1: -12.5,
        bid1Qty: 3,
        ask1: 0,
        ask1Qty: 7,
        lastPrice: -0,
        lastQty: 2,
        positionQty: -2,
        workingOrderCount: 0,
        unrealizedPnL: 0,
      }),
      makeRow(2, {
        symbol: 'MXF202607/202608',
        bid1: null,
        bid1Qty: null,
        ask1: 0,
        ask1Qty: 1,
        lastPrice: 0,
        lastQty: 0,
        unrealizedPnL: -1250,
      }),
    ]);

    const rows = host.querySelectorAll('.owl-scanner-row');
    expect(rows).toHaveLength(2);

    const txfRow = Array.from(rows).find((el) => el.textContent?.includes('TXF202607/202608')) as HTMLElement;
    expect(txfRow).toBeDefined();
    expect(txfRow.textContent).toContain('-12.5 (3)');
    expect(txfRow.textContent).toContain('0 (7)');
    expect(txfRow.textContent).toContain('0 (2)');
    expect(txfRow.textContent).not.toContain('-0');

    const mxfRow = Array.from(rows).find((el) => el.textContent?.includes('MXF202607/202608')) as HTMLElement;
    expect(mxfRow).toBeDefined();
    expect(mxfRow.textContent).toContain('—');
    expect(mxfRow.textContent).toContain('0 (1)');
    expect(mxfRow.textContent).toContain('-1250');

    const numCells = host.querySelectorAll('.owl-scanner-num');
    expect(numCells.length).toBeGreaterThan(0);
    expect((numCells[0] as HTMLElement).style.fontVariantNumeric).toBe('tabular-nums');

    table.destroy();
  });

  it('supports all filter modes, substring search, priority/column sorting, and incremental applyPatch', () => {
    const host = document.createElement('div');
    document.body.append(host);
    const table = mountScannerVirtualTable(host, {
      viewportHeightPx: 420,
      rowHeightPx: 28,
      overscan: 5,
    });

    table.setColumns([{ key: 'zScore', label: 'Z值', align: 'right' }]);
    table.setRows([
      makeRow(1, { symbol: 'AAA/202608', signalState: 'Watching', bid1: -5, customColumns: { zScore: '1.2' } }),
      makeRow(2, { symbol: 'BBB/202608', signalState: 'Faulted', signalReason: 'ScriptError', bid1: -20, customColumns: { zScore: '-3.5' } }),
      makeRow(3, { symbol: 'CCC/202608', signalState: 'Working', workingOrderCount: 2, bid1: -10, customColumns: { zScore: '2.4' } }),
      makeRow(4, { symbol: 'DDD/202608', signalState: 'InPosition', positionQty: -3, unrealizedPnL: -600, bid1: -2, customColumns: { zScore: '0.5' } }),
      makeRow(5, { symbol: 'EEE/202608', signalState: 'Triggered', signalReason: 'SpreadCheap', bid1: -15, customColumns: { zScore: '10.1' } }),
    ]);

    // Default priority order: Faulted -> Triggered -> Working -> InPosition -> Watching
    const getSymbols = () =>
      Array.from(host.querySelectorAll('.owl-scanner-row')).map((el) => el.getAttribute('data-symbol'));

    expect(getSymbols()).toEqual(['BBB/202608', 'EEE/202608', 'CCC/202608', 'DDD/202608', 'AAA/202608']);

    // Filter modes
    table.setFilter('faulted');
    expect(getSymbols()).toEqual(['BBB/202608']);

    table.setFilter('working');
    expect(getSymbols()).toEqual(['CCC/202608']);

    table.setFilter('position');
    expect(getSymbols()).toEqual(['DDD/202608']);

    table.setFilter('triggered');
    expect(getSymbols()).toEqual(['EEE/202608']);

    table.setFilter('all');
    expect(getSymbols()).toHaveLength(5);

    // Search (case-insensitive substring across symbol and reason)
    table.setSearch('spreadcheap');
    expect(getSymbols()).toEqual(['EEE/202608']);
    table.setSearch('');

    // Numeric column sort (bid1 ascending: -20, -15, -10, -5, -2)
    table.setSort('bid1', 'asc');
    expect(getSymbols()).toEqual(['BBB/202608', 'EEE/202608', 'CCC/202608', 'AAA/202608', 'DDD/202608']);

    // Dynamic custom column numeric sort (zScore desc: 10.1, 2.4, 1.2, 0.5, -3.5)
    table.setSort('custom:zScore', 'desc');
    expect(getSymbols()).toEqual(['EEE/202608', 'CCC/202608', 'AAA/202608', 'DDD/202608', 'BBB/202608']);

    // Incremental patch updates an existing row and inserts a new row
    const patch: ScannerStreamPatchDto = {
      entryId: 'entry-1',
      state: 'Running',
      kpi: {
        monitoredSymbols: 6,
        activeSignals: 2,
        workingOrders: 2,
        openPositions: 1,
        totalOpenLots: 3,
        faultedSymbols: 1,
        realizedPnL: 0,
        unrealizedPnL: -600,
        totalPnL: -600,
        totalQuotesProcessed: 10,
        totalTradesProcessed: 1,
        avgCallbackMicros: 5,
      },
      updatedRows: [
        makeRow(1, { symbol: 'AAA/202608', signalState: 'Triggered', bid1: -30, customColumns: { zScore: '25.0' } }),
        makeRow(6, { symbol: 'FFF/202608', signalState: 'Watching', bid1: 0, customColumns: { zScore: '0.0' } }),
      ],
      logs: [],
      timestampMs: 2000,
    };
    table.applyPatch(patch);
    expect(getSymbols()[0]).toBe('AAA/202608');
    expect(getSymbols()).toContain('FFF/202608');
    expect(host.textContent).toContain('-30 (5)');

    // Array form of applyPatch also updates rows incrementally
    table.applyPatch([
      makeRow(6, { symbol: 'FFF/202608', signalState: 'Watching', bid1: -45, customColumns: { zScore: '99.0' } }),
    ]);
    expect(getSymbols()[0]).toBe('FFF/202608');
    expect(host.textContent).toContain('-45 (5)');

    // Clicking a column header sorts and toggles direction (bid1: desc -> asc)
    const bidHeaderBtn = host.querySelector<HTMLButtonElement>('.owl-scanner-sort-btn[data-sort-key="bid1"]');
    expect(bidHeaderBtn).not.toBeNull();
    bidHeaderBtn!.click();
    expect(getSymbols()[0]).toBe('DDD/202608'); // bid1 = -2 (highest)
    const bidHeaderBtnAfter = host.querySelector<HTMLButtonElement>('.owl-scanner-sort-btn[data-sort-key="bid1"]');
    bidHeaderBtnAfter!.click();
    expect(getSymbols()[0]).toBe('FFF/202608'); // bid1 = -45 (lowest)

    table.destroy();
  });

  it('escapes HTML in symbols, reasons, and custom columns to prevent XSS and tracks selectSymbol state', () => {
    const host = document.createElement('div');
    document.body.append(host);
    const onSelect = vi.fn();
    const table = mountScannerVirtualTable(host, {
      viewportHeightPx: 300,
      rowHeightPx: 28,
      onSelectSymbol: onSelect,
    });

    table.setColumns([{ key: 'note', label: '<img src=x onerror=alert(1)>', align: 'left' }]);
    table.setRows([
      makeRow(1, {
        symbol: '<script>alert(1)</script>',
        signalState: 'Triggered',
        signalReason: '<b>bad</b>',
        customColumns: { note: '<svg onload=alert(1)>' },
      }),
    ]);

    expect(host.querySelector('script')).toBeNull();
    expect(host.querySelector('img')).toBeNull();
    expect(host.querySelector('svg')).toBeNull();
    expect(host.textContent).toContain('<script>alert(1)</script>');
    expect(host.textContent).toContain('<svg onload=alert(1)>');

    table.selectSymbol('<script>alert(1)</script>');
    expect(onSelect).not.toHaveBeenCalled();
    const row = host.querySelector('.owl-scanner-row') as HTMLElement;
    expect(row.classList.contains('is-selected')).toBe(true);
    expect(row.getAttribute('aria-selected')).toBe('true');

    table.destroy();
    expect(host.innerHTML).toBe('');
  });
});

describe('REQ014_AC08 scannerApi', () => {
  it('calls exact backend REST endpoints with proper encoding and methods', async () => {
    (globalThis as { __OWL_CHART_API__?: string }).__OWL_CHART_API__ = 'http://127.0.0.1:5055';
    const calls: Array<{ url: string; method: string; body?: string }> = [];
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
      const url = typeof input === 'string' ? input : input.toString();
      const method = init?.method ?? 'GET';
      const body = typeof init?.body === 'string' ? init.body : undefined;
      calls.push({ url, method, body });
      return new Response(JSON.stringify({ ok: true }), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      });
    });

    await fetchScannerBootstrap();
    await estimateScannerBudget({
      universeSource: 'custom-list',
      universeFilter: { explicitSymbols: ['TXF202607/202608'], spreadsOnly: true },
      subscribeBooks: true,
      subscribeTrades: true,
    });
    await createScannerEntry({ id: 'entry-1', strategyId: 'calendar-spread-scanner' });
    await updateScannerEntry('entry-1', { executionMode: 'sim' });
    await startScannerEntry('entry-1');
    await stopScannerEntry('entry-1');
    await flattenScannerEntry('entry-1');
    await fetchScannerSnapshot('entry-1');
    await fetchScannerSymbolDetail('entry-1', 'TXF202607/202608');
    await deleteScannerEntry('entry-1');

    expect(calls.map((c) => `${c.method} ${c.url}`)).toEqual([
      'GET http://127.0.0.1:5055/api/scanner/bootstrap',
      'POST http://127.0.0.1:5055/api/scanner/budget',
      'POST http://127.0.0.1:5055/api/scanner/entries',
      'PUT http://127.0.0.1:5055/api/scanner/entries/entry-1',
      'POST http://127.0.0.1:5055/api/scanner/entries/entry-1/start',
      'POST http://127.0.0.1:5055/api/scanner/entries/entry-1/stop',
      'POST http://127.0.0.1:5055/api/scanner/entries/entry-1/flatten',
      'GET http://127.0.0.1:5055/api/scanner/entries/entry-1/snapshot',
      'GET http://127.0.0.1:5055/api/scanner/entries/entry-1/symbols/TXF202607%2F202608/detail',
      'DELETE http://127.0.0.1:5055/api/scanner/entries/entry-1',
    ]);
  });

  it('streams SSE patches via EventSource, falls back to snapshot polling on errors, and tears down cleanly', async () => {
    vi.useFakeTimers();
    (globalThis as { __OWL_CHART_API__?: string }).__OWL_CHART_API__ = 'http://127.0.0.1:5055';

    const createdSources: FakeEventSource[] = [];
    class FakeEventSource {
      static CLOSED = 2;
      url: string;
      readyState = 1;
      closed = false;
      onopen: (() => void) | null = null;
      onmessage: ((ev: { data: string }) => void) | null = null;
      onerror: ((ev: unknown) => void) | null = null;
      constructor(url: string) {
        this.url = url;
        createdSources.push(this);
      }
      close(): void {
        this.closed = true;
        this.readyState = FakeEventSource.CLOSED;
      }
    }

    const originalES = globalThis.EventSource;
    (globalThis as unknown as { EventSource: typeof FakeEventSource }).EventSource = FakeEventSource;

    const snapshotPayload = {
      entryId: 'entry-sse',
      strategyId: 'calendar-spread-scanner',
      executionMode: 'sim',
      state: 'Running',
      kpi: {
        monitoredSymbols: 1,
        activeSignals: 0,
        workingOrders: 0,
        openPositions: 0,
        totalOpenLots: 0,
        faultedSymbols: 0,
        realizedPnL: 0,
        unrealizedPnL: 0,
        totalPnL: 0,
        totalQuotesProcessed: 5,
        totalTradesProcessed: 0,
        avgCallbackMicros: 2,
      },
      columns: [],
      rows: [makeRow(0, { symbol: 'TXF202607/202608', bid1: -9 })],
      recentLogs: [],
      capturedAtMs: 5000,
    };

    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValue(
      new Response(JSON.stringify(snapshotPayload), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    );

    const patches: ScannerStreamPatchDto[] = [];
    const statuses: string[] = [];

    try {
      const handle = openScannerStream(
        'entry-sse',
        {
          onPatch: (p) => patches.push(p),
          onStatusChange: (s) => statuses.push(s),
        },
        { maxSseErrors: 2, pollIntervalMs: 500, sseRetryIntervalMs: 0 },
      );

      expect(createdSources).toHaveLength(1);
      expect(createdSources[0].url).toBe('http://127.0.0.1:5055/api/scanner/entries/entry-sse/stream');

      createdSources[0].onopen?.();
      createdSources[0].onmessage?.({
        data: JSON.stringify({
          entryId: 'entry-sse',
          state: 'Running',
          kpi: snapshotPayload.kpi,
          updatedRows: [makeRow(0, { symbol: 'TXF202607/202608', bid1: -12 })],
          logs: [],
          timestampMs: 4000,
        }),
      });
      expect(patches).toHaveLength(1);
      expect(patches[0].updatedRows[0].bid1).toBe(-12);

      // Trigger 2 consecutive SSE errors -> switches to polling fallback
      createdSources[0].onerror?.(new Event('error'));
      createdSources[0].onerror?.(new Event('error'));
      expect(createdSources[0].closed).toBe(true);
      expect(statuses).toContain('polling');

      await vi.advanceTimersByTimeAsync(10);
      expect(fetchSpy).toHaveBeenCalledWith(
        'http://127.0.0.1:5055/api/scanner/entries/entry-sse/snapshot',
        expect.anything(),
      );
      expect(patches).toHaveLength(2);
      expect(patches[1].updatedRows[0].bid1).toBe(-9);

      handle.close();
      expect(statuses[statuses.length - 1]).toBe('closed');

      const fetchCountAfterClose = fetchSpy.mock.calls.length;
      await vi.advanceTimersByTimeAsync(2000);
      expect(fetchSpy.mock.calls.length).toBe(fetchCountAfterClose);
    } finally {
      (globalThis as unknown as { EventSource: typeof EventSource }).EventSource = originalES;
    }
  });
});
