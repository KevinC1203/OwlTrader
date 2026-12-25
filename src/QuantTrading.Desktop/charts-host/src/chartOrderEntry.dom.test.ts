// @vitest-environment happy-dom
import { describe, expect, it, vi, beforeEach, afterEach } from 'vitest';
import { readFileSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { darkTheme } from 'openalgo-charts';
import { CHART_BUY_SELL_COLORS } from './chartOrderEntryModel';
import { mountChartTradingUi } from './chartTradingUi';

const __dirname = dirname(fileURLToPath(import.meta.url));

vi.mock('./strategyListPanel', () => ({
  mountStrategyListPanel: () => ({ destroy: () => {} }),
}));

const placeMock = vi.fn().mockResolvedValue({ orderId: '1' });

vi.mock('./owlTraderOrderFeed', () => ({
  OwlTraderOrderFeed: class {
    cancel = vi.fn();
    place = placeMock;
    modify = vi.fn();
  },
}));

vi.mock('./settingsApi', () => ({
  apiBase: () => 'http://test',
  getJson: vi.fn().mockResolvedValue({ runtimeActive: true }),
}));

vi.mock('./chartTradingArmed', () => ({
  isChartTradingArmed: () => true,
}));

describe('chartOrderEntry DOM', () => {
  beforeEach(() => {
    placeMock.mockClear();
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue({
        ok: true,
        json: async () => ({ orders: [], positions: [], fills: [], syncWarning: null }),
      }),
    );
    localStorage.clear();
    document.documentElement.style.setProperty('--oac-buy', darkTheme.buy);
    document.documentElement.style.setProperty('--oac-sell', darkTheme.sell);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('REQ011_AC08_ShellCss_OrderEntryBuySell_UseOpenAlgoBuySellTokens', () => {
    const css = readFileSync(resolve(__dirname, 'shell.css'), 'utf8');
    expect(css).toContain('var(--oac-buy');
    expect(css).toContain('var(--oac-sell');
    expect(CHART_BUY_SELL_COLORS.buy).toBe(darkTheme.buy);
    expect(CHART_BUY_SELL_COLORS.sell).toBe(darkTheme.sell);
  });

  it('REQ011_AC09_OrderEntry_UsesSelectsForTypeTifSessionAndOrderType', async () => {
    const workspace = document.createElement('div');
    const chartHost = document.createElement('div');
    workspace.append(chartHost);
    document.body.append(workspace);

    const handle = mountChartTradingUi(workspace, chartHost, {
      getSymbol: () => 'TX-202612',
      getDisplayName: () => '',
      getExchange: () => 'TAIFEX',
      getAccountId: () => 'acct-1',
      getTickSize: () => 1,
    });

    await vi.waitFor(() => {
      expect(document.querySelector('#oe-type')).toBeTruthy();
    });

    for (const id of ['#oe-type', '#oe-tif', '#oe-session', '#oe-ordertype']) {
      expect(document.querySelector(id)?.tagName).toBe('SELECT');
    }

    const typeOpts = Array.from((document.querySelector('#oe-type') as HTMLSelectElement).options).map(
      (o) => o.value,
    );
    expect(typeOpts).toEqual(['LIMIT', 'MARKET', 'RANGE_MARKET']);

    const tifOpts = Array.from((document.querySelector('#oe-tif') as HTMLSelectElement).options).map(
      (o) => o.value,
    );
    expect(tifOpts).toEqual(['DAY', 'IOC', 'FOK']);

    handle.destroy();
    workspace.remove();
  });

  it('REQ002_AC10_SubmitButton_MatchesSelectedSideColorClass', async () => {
    const workspace = document.createElement('div');
    const chartHost = document.createElement('div');
    workspace.append(chartHost);
    document.body.append(workspace);

    const handle = mountChartTradingUi(workspace, chartHost, {
      getSymbol: () => 'TX-202612',
      getDisplayName: () => '',
      getExchange: () => 'TAIFEX',
      getAccountId: () => 'acct-1',
      getTickSize: () => 1,
    });

    await handle.refreshSnapshot();
    await vi.waitFor(() => {
      const sellBtn = document.querySelector('.owl-order-entry__side.owl-side-sell') as HTMLButtonElement;
      expect(sellBtn.disabled).toBe(false);
    });

    const sellBtn = document.querySelector('.owl-order-entry__side.owl-side-sell') as HTMLButtonElement;
    sellBtn.click();
    const submit = document.querySelector('.owl-order-entry__submit') as HTMLButtonElement;
    expect(submit.classList.contains('owl-side-sell')).toBe(true);

    handle.destroy();
    workspace.remove();
  });

  it('REQ011_AC11_PlaceOrder_SerializesLimitRodAndMarketIoc', async () => {
    const workspace = document.createElement('div');
    const chartHost = document.createElement('div');
    workspace.append(chartHost);
    document.body.append(workspace);

    const handle = mountChartTradingUi(workspace, chartHost, {
      getSymbol: () => 'TX-202612',
      getDisplayName: () => '',
      getExchange: () => 'TAIFEX',
      getAccountId: () => 'acct-1',
      getTickSize: () => 1,
    });

    await vi.waitFor(() => document.querySelector('#oe-type'));

    (document.querySelector('#oe-price') as HTMLInputElement).value = '21000';
    (document.querySelector('#oe-qty') as HTMLInputElement).value = '2';
    document.querySelector('.owl-order-entry__submit')?.dispatchEvent(new Event('click', { bubbles: true }));
    await vi.waitFor(() => expect(placeMock).toHaveBeenCalled());
    expect(placeMock.mock.calls[0][0]).toMatchObject({
      type: 'LIMIT',
      duration: 'day',
      price: 21000,
      qty: 2,
    });

    placeMock.mockClear();
    const typeSel = document.querySelector('#oe-type') as HTMLSelectElement;
    typeSel.value = 'MARKET';
    typeSel.dispatchEvent(new Event('change', { bubbles: true }));
    const tifSel = document.querySelector('#oe-tif') as HTMLSelectElement;
    tifSel.value = 'IOC';
    tifSel.dispatchEvent(new Event('change', { bubbles: true }));
    document.querySelector('.owl-order-entry__submit')?.dispatchEvent(new Event('click', { bubbles: true }));
    await vi.waitFor(() => expect(placeMock).toHaveBeenCalled());
    expect(placeMock.mock.calls[0][0]).toMatchObject({
      type: 'MARKET',
      duration: 'ioc',
      price: undefined,
    });

    handle.destroy();
    workspace.remove();
  });
});