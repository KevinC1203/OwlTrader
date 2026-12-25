// @vitest-environment happy-dom
import { describe, expect, it, vi, beforeEach, afterEach } from 'vitest';
import { mountChartTradingUi } from './chartTradingUi';

vi.mock('./strategyListPanel', () => ({
  mountStrategyListPanel: () => ({ destroy: () => {} }),
}));

vi.mock('./owlTraderOrderFeed', () => ({
  OwlTraderOrderFeed: class {
    cancel = vi.fn();
    place = vi.fn();
    modify = vi.fn();
  },
}));

vi.mock('./settingsApi', () => ({
  apiBase: () => 'http://test',
  getJson: vi.fn().mockResolvedValue({ runtimeActive: true }),
}));

describe('chartTradingUi Fubon columns', () => {
  beforeEach(() => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue({
        ok: true,
        json: async () => ({
          orders: [
            {
              id: 'c1',
              symbol: 'TX-202612',
              exchange: 'TAIFEX',
              side: 'BUY',
              type: 'LIMIT',
              status: 'Working',
              qty: 2,
              orderNo: 'A001',
              marketTypeDisplay: '日盤',
              orderTypeDisplay: '新倉',
              priceConditionDisplay: '限價 + ROD',
              afterLot: 3,
              filledLot: 1,
              remainingLot: 2,
            },
          ],
          positions: [],
          fills: [],
          syncWarning: null,
        }),
      }),
    );
    localStorage.clear();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('renders expanded 委託 headers when runtime is active', async () => {
    const workspace = document.createElement('div');
    workspace.className = 'owl-chart-workspace';
    const chartHost = document.createElement('div');
    chartHost.id = 'terminal';
    workspace.append(chartHost);
    document.body.append(workspace);

    const handle = mountChartTradingUi(workspace, chartHost, {
      getSymbol: () => 'TX',
      getDisplayName: () => '',
      getExchange: () => 'TAIFEX',
      getAccountId: () => 'acct-1',
      getTickSize: () => 1,
    });

    await handle.refreshSnapshot();
    await vi.waitFor(() => {
      expect(document.body.textContent).toContain('A001');
    });

    const headers = Array.from(document.querySelectorAll('.owl-trade-table th')).map((th) => th.textContent);
    expect(headers).toContain('委託書號');
    expect(headers).toContain('盤別');
    expect(document.body.textContent).toContain('A001');
    expect(document.body.textContent).toContain('日盤');
  });
});