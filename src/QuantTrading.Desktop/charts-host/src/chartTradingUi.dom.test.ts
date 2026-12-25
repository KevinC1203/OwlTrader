// @vitest-environment happy-dom
import { describe, expect, it, vi, beforeEach, afterEach } from 'vitest';
import { readFileSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { mountChartTradingUi } from './chartTradingUi';

const __dirname = dirname(fileURLToPath(import.meta.url));

vi.mock('./strategyListPanel', () => ({
  mountStrategyListPanel: () => ({ destroy: () => {} }),
}));

vi.mock('./owlTraderOrderFeed', () => ({
  OwlTraderOrderFeed: class {
    cancel = vi.fn();
    place = vi.fn();
  },
}));

vi.mock('./settingsApi', () => ({
  apiBase: () => 'http://test',
  getJson: vi.fn().mockResolvedValue({ runtimeActive: false }),
}));

describe('chartTradingUi DOM', () => {
  beforeEach(() => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue({
        ok: true,
        json: async () => ({ orders: [], positions: [], fills: [], syncWarning: null }),
      }),
    );
    localStorage.clear();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('shell.css defines OpenAlgo-style right rail and single-row bottom bar rules', () => {
    const css = readFileSync(resolve(__dirname, 'shell.css'), 'utf8');
    expect(css).toMatch(/\.owl-chart-right-rail\s*\{[^}]*width:\s*44px/s);
    expect(css).toMatch(/#terminal \.oac-bottombar\s*\{[^}]*flex-wrap:\s*nowrap/s);
    expect(css).toMatch(/#terminal \.oac-bottombar\s*\{[^}]*height:\s*32px/s);
  });

  it('toggles dock panel from the right rail and collapses on repeat click or Escape', async () => {
    const workspace = document.createElement('div');
    workspace.className = 'owl-chart-workspace';
    const chartHost = document.createElement('div');
    chartHost.id = 'terminal';
    workspace.append(chartHost);
    document.body.append(workspace);

    const handle = mountChartTradingUi(workspace, chartHost, {
      getSymbol: () => 'TX',
      getDisplayName: () => '台指期貨',
      getExchange: () => 'TAIFEX',
      getAccountId: () => undefined,
      getTickSize: () => 1,
    });

    await vi.waitFor(() => {
      expect(document.querySelector('.owl-chart-right-rail')).toBeTruthy();
    });

    const dock = document.querySelector('.owl-chart-dock') as HTMLElement;
    const railBtn = (panel: string) =>
      document.querySelector(`.owl-chart-right-rail [data-panel="${panel}"]`) as HTMLButtonElement;

    expect(dock.hidden).toBe(false);
    expect(railBtn('order').getAttribute('aria-selected')).toBe('true');

    railBtn('order').click();
    expect(dock.hidden).toBe(true);
    expect(railBtn('order').getAttribute('aria-selected')).toBe('false');

    railBtn('strategies').click();
    expect(dock.hidden).toBe(false);
    expect(railBtn('strategies').getAttribute('aria-selected')).toBe('true');
    expect(document.querySelector('.owl-chart-dock__title')?.textContent).toBe('策略列表');

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(dock.hidden).toBe(true);

    handle.destroy();
    workspace.remove();
  });

  it('shows symbol display name in order entry header line', async () => {
    const workspace = document.createElement('div');
    workspace.className = 'owl-chart-workspace';
    const chartHost = document.createElement('div');
    chartHost.id = 'terminal';
    workspace.append(chartHost);
    document.body.append(workspace);

    const handle = mountChartTradingUi(workspace, chartHost, {
      getSymbol: () => 'TX',
      getDisplayName: () => '台指期貨',
      getExchange: () => 'TAIFEX',
      getAccountId: () => undefined,
      getTickSize: () => 1,
    });

    await vi.waitFor(() => {
      expect(document.querySelector('.owl-order-entry__display-name')?.textContent).toBe('台指期貨');
    });

    handle.destroy();
    workspace.remove();
  });
});