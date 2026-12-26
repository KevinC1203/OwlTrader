import { PANEL_DOCK_CSS } from 'openalgo-charts/widget';
import { OrderEngine } from 'openalgo-charts/trade';
import { OwlTraderOrderFeed } from './owlTraderOrderFeed';
import type { ChartFillRow, ChartOrderRow, ChartPositionRow, TradingSnapshot } from './tradingSnapshot';
import { emptyTradingSnapshot } from './tradingSnapshot';
import { apiBase, getJson } from './settingsApi';
import type { ActiveContractDto, SymbolDto } from './symbolSettingsPage';
import { effectiveDisplayName } from './chartSymbolDisplay';
import { isChartTradingArmed } from './chartTradingArmed';
import type { ChartStrategyEntry, TradePointDto } from './strategyListPanel';
import { mountStrategyListPanel } from './strategyListPanel';
import {
  CATEGORY_LABELS,
  clearRuntimeLogs,
  fetchRuntimeLogs,
  renderLogTableHtml,
} from './runtimeLogPanel';
import type {
  RuntimeLogCategoryFilter,
  RuntimeLogEntry,
  RuntimeLogLevelFilter,
  RuntimeLogViewState,
} from './runtimeLogTypes';
import {
  buildChartPlaceOrderBody,
  marketStyleOrderType,
  normalizedTimeInForce,
} from './chartOrderEntryModel';

export type ChartTradingContext = {
  getSymbol: () => string;
  getDisplayName: () => string;
  getExchange: () => string;
  getAccountId: () => string | undefined;
  getTickSize: () => number;
  onSnapshotChange?: (snapshot: TradingSnapshot) => void;
  onStrategySelected?: (entry: ChartStrategyEntry | null) => void;
  onStrategySignals?: (points: TradePointDto[] | null) => void;
};

export type ChartTradingUiHandle = {
  refreshSnapshot: () => Promise<void>;
  syncSymbolMeta: () => void;
  setRuntimeActive: (active: boolean) => void;
  destroy: () => void;
};

const DOCK_WIDTH_KEY = 'owl.chart.dockWidth';
const DOCK_OPEN_KEY = 'owl.chart.dockOpen';
const BOTTOM_HEIGHT_KEY = 'owl.chart.bottomHeight';
const BOTTOM_OPEN_KEY = 'owl.chart.bottomOpen';

function readBool(key: string, fallback: boolean): boolean {
  try {
    const raw = globalThis.localStorage.getItem(key);
    if (raw === null) return fallback;
    return raw === '1' || raw === 'true';
  } catch {
    return fallback;
  }
}

function writeBool(key: string, value: boolean): void {
  try {
    globalThis.localStorage.setItem(key, value ? '1' : '0');
  } catch {
    // ignore
  }
}

function readNumber(key: string, fallback: number): number {
  try {
    const raw = globalThis.localStorage.getItem(key);
    if (raw === null) return fallback;
    const n = Number(raw);
    return Number.isFinite(n) ? n : fallback;
  } catch {
    return fallback;
  }
}

function writeNumber(key: string, value: number): void {
  try {
    globalThis.localStorage.setItem(key, String(value));
  } catch {
    // ignore
  }
}

function quantityUnitLabel(symbol: string): string {
  if (/^\d+$/.test(symbol)) return '張';
  if (/^TXO/i.test(symbol)) return '口';
  return '口數';
}

function isModifiableOrder(row: ChartOrderRow): boolean {
  const status = row.status.toUpperCase();
  return status.includes('ACCEPT') || status.includes('PARTIAL') || status === 'WORKING';
}

function displayCell(value: string | number | null | undefined): string {
  if (value === null || value === undefined || value === '') return '—';
  return escapeHtml(String(value));
}

function escapeHtml(value: string): string {
  return value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}

function sideClass(side: string): string {
  const normalized = side.toUpperCase();
  if (normalized === 'BUY' || normalized === 'LONG') return 'owl-side-buy';
  if (normalized === 'SELL' || normalized === 'SHORT') return 'owl-side-sell';
  return '';
}

type DockPanelId = 'order' | 'strategies';

type DockPanelDef = {
  id: DockPanelId;
  label: string;
  title: string;
  iconSvg: string;
  render: (host: HTMLElement) => void;
};

const ICON_ORDER_ENTRY = `<svg class="owl-chart-right-rail__icon" viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M9 5H7a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2h-2"/><path d="M9 5a2 2 0 0 1 2-2h2a2 2 0 0 1 2 2v0a2 2 0 0 1-2 2h-2a2 2 0 0 1-2-2z"/><path d="M9 12h6"/><path d="M9 16h4"/></svg>`;

const ICON_STRATEGIES = `<svg class="owl-chart-right-rail__icon" viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M4 6h16"/><path d="M4 12h10"/><path d="M4 18h14"/><circle cx="19" cy="17" r="3"/><path d="m21 19-1.5-1.5"/></svg>`;

async function fetchTradingSnapshot(
  accountId: string | undefined,
  chartSymbol: string | undefined,
): Promise<TradingSnapshot> {
  if (!accountId) return emptyTradingSnapshot();
  const params = new URLSearchParams({ accountId });
  if (chartSymbol?.trim()) {
    params.set('chartSymbol', chartSymbol.trim());
  }
  const response = await fetch(`${apiBase()}/api/trading/snapshot?${params.toString()}`);
  if (!response.ok) return emptyTradingSnapshot();
  const json = (await response.json()) as TradingSnapshot;
  return {
    orders: json.orders ?? [],
    positions: json.positions ?? [],
    fills: json.fills ?? [],
    syncWarning: json.syncWarning ?? null,
    symbolScope: json.symbolScope ?? null,
  };
}

async function fetchRuntimeActive(): Promise<boolean> {
  try {
    const status = await getJson<{ runtimeActive?: boolean }>('/api/runtime/status');
    return status.runtimeActive === true;
  } catch {
    return false;
  }
}

export function mountChartTradingUi(
  workspace: HTMLElement,
  chartContainer: HTMLElement,
  ctx: ChartTradingContext,
): ChartTradingUiHandle {
  injectDockStyles();

  const row = document.createElement('div');
  row.className = 'owl-chart-row';
  const center = document.createElement('div');
  center.className = 'owl-chart-center';
  const continuousBanner = document.createElement('div');
  continuousBanner.className = 'owl-continuous-banner owl-hidden';
  continuousBanner.setAttribute('aria-live', 'polite');
  chartContainer.parentElement?.insertBefore(row, chartContainer);
  row.append(center);
  center.append(continuousBanner, chartContainer);

  let dockOpen = readBool(DOCK_OPEN_KEY, true);
  let dockWidth = readNumber(DOCK_WIDTH_KEY, 280);
  let bottomOpen = readBool(BOTTOM_OPEN_KEY, true);
  let bottomHeight = readNumber(BOTTOM_HEIGHT_KEY, 200);
  let activeDockPanel: DockPanelId = 'order';
  let runtimeActive = false;
  let snapshot: TradingSnapshot = emptyTradingSnapshot();
  let bottomTab: 'orders' | 'fills' | 'positions' | 'logs' = 'orders';
  const logViewState: RuntimeLogViewState = {
    category: 'all',
    level: 'all',
    query: '',
    autoScroll: true,
  };
  const logEntries = new Map<number, RuntimeLogEntry>();
  let lastLogId = 0;
  let logPollBusy = false;
  const logExpandedIds = new Set<number>();

  const orderFeed = new OwlTraderOrderFeed();
  const orderEngine = new OrderEngine({
    feed: orderFeed,
    mode: 'analyzer',
    armed: true,
    constraints: { tickSize: ctx.getTickSize() },
    gate: async () => globalThis.confirm('送出這筆委託？'),
    features: { modify: () => runtimeActive, bracket: () => false },
  });

  const rightRail = document.createElement('nav');
  rightRail.className = 'owl-chart-right-rail';
  rightRail.setAttribute('role', 'tablist');
  rightRail.setAttribute('aria-label', '圖表側欄');

  const dock = document.createElement('aside');
  dock.className = 'oac-panel-dock owl-chart-dock';
  dock.hidden = !dockOpen;
  dock.style.width = `${dockWidth}px`;

  const dockHeader = document.createElement('div');
  dockHeader.className = 'oac-panel-dock__header owl-chart-dock__header';
  const dockTitle = document.createElement('span');
  dockTitle.className = 'owl-chart-dock__title';
  const dockClose = document.createElement('button');
  dockClose.type = 'button';
  dockClose.className = 'oac-btn oac-panel-dock__close owl-chart-dock__close';
  dockClose.title = '收合側欄';
  dockClose.setAttribute('aria-label', '收合側欄');
  dockClose.textContent = '×';
  dockHeader.append(dockTitle, dockClose);

  const dockBody = document.createElement('div');
  dockBody.className = 'oac-panel-dock__body';
  const dockResize = document.createElement('div');
  dockResize.className = 'oac-panel-dock__resize';
  dockResize.setAttribute('role', 'separator');
  dockResize.setAttribute('aria-orientation', 'vertical');
  dock.append(dockResize, dockHeader, dockBody);

  row.append(dock, rightRail);

  const bottom = document.createElement('section');
  bottom.className = 'owl-chart-bottom';
  bottom.hidden = !bottomOpen;
  bottom.style.height = `${bottomHeight}px`;
  const bottomHandle = document.createElement('div');
  bottomHandle.className = 'owl-chart-bottom__resize';
  bottomHandle.setAttribute('role', 'separator');
  bottomHandle.setAttribute('aria-orientation', 'horizontal');
  const bottomBar = document.createElement('div');
  bottomBar.className = 'owl-chart-bottom__bar';
  const bottomTabs = document.createElement('div');
  bottomTabs.className = 'owl-chart-bottom__tabs';
  bottomTabs.setAttribute('role', 'tablist');
  const bottomToggle = document.createElement('button');
  bottomToggle.type = 'button';
  bottomToggle.className = 'oac-btn owl-chart-bottom__collapse';
  bottomToggle.title = '收合交易面板';
  bottomToggle.textContent = '▾';
  bottomBar.append(bottomTabs, bottomToggle);
  const bottomBody = document.createElement('div');
  bottomBody.className = 'owl-chart-bottom__body';
  bottom.append(bottomHandle, bottomBar, bottomBody);
  center.append(bottom);

  const orderPanelHost = document.createElement('div');
  orderPanelHost.className = 'owl-order-entry';

  const strategyPanelHost = document.createElement('div');
  strategyPanelHost.className = 'owl-strategy-panel-host';
  const strategyPanel = mountStrategyListPanel(strategyPanelHost, {
    getAccountId: () => ctx.getAccountId(),
    onSelect: (entry) => ctx.onStrategySelected?.(entry),
    onSignals: (points) => ctx.onStrategySignals?.(points),
  });

  const orderMsg = document.createElement('div');
  orderMsg.className = 'owl-order-entry__msg owl-muted';
  const orderDisabled = document.createElement('div');
  orderDisabled.className = 'owl-order-entry__disabled owl-muted';
  orderDisabled.textContent = '尚未啟動交易 Runtime。請至「登入」或「系統」啟動 Live／Demo 後再下單。';

  const symbolLine = document.createElement('div');
  symbolLine.className = 'owl-order-entry__symbol';
  const sideRow = document.createElement('div');
  sideRow.className = 'owl-order-entry__sides';
  const buyBtn = document.createElement('button');
  buyBtn.type = 'button';
  buyBtn.className = 'oac-btn owl-order-entry__side owl-side-buy';
  buyBtn.dataset.side = 'BUY';
  buyBtn.textContent = '買進';
  const sellBtn = document.createElement('button');
  sellBtn.type = 'button';
  sellBtn.className = 'oac-btn owl-order-entry__side owl-side-sell';
  sellBtn.dataset.side = 'SELL';
  sellBtn.textContent = '賣出';
  sideRow.append(buyBtn, sellBtn);

  const formGrid = document.createElement('div');
  formGrid.className = 'owl-order-entry__grid';
  formGrid.innerHTML = `
    <label class="owl-field"><span>委託類型</span>
      <select id="oe-type">
        <option value="LIMIT">限價</option>
        <option value="MARKET">市價</option>
        <option value="RANGE_MARKET">範圍市價</option>
      </select>
    </label>
    <label class="owl-field"><span>盤別</span>
      <select id="oe-session">
        <option value="Auto">自動</option>
        <option value="Day">日盤</option>
        <option value="Night">夜盤</option>
      </select>
    </label>
    <label class="owl-field"><span>倉別</span>
      <select id="oe-ordertype">
        <option value="Auto">自動</option>
        <option value="New">新倉</option>
        <option value="Close">平倉</option>
        <option value="FdayTrade">當沖</option>
      </select>
    </label>
    <label class="owl-field"><span>有效期限</span>
      <select id="oe-tif">
        <option value="DAY">ROD</option>
        <option value="IOC">IOC</option>
        <option value="FOK">FOK</option>
      </select>
    </label>
    <label class="owl-field"><span>價格</span><input id="oe-price" type="number" step="any" /></label>
    <label class="owl-field"><span id="oe-qty-label">口數</span><input id="oe-qty" type="number" min="1" step="1" value="1" /></label>
    <label class="owl-field owl-field--stock-only owl-hidden"><span>股票單位</span>
      <select id="oe-stock-lot">
        <option value="Common">整股（張）</option>
        <option value="IntradayOdd">零股（股）</option>
      </select>
    </label>`;

  const submitBtn = document.createElement('button');
  submitBtn.type = 'button';
  submitBtn.className = 'oac-btn owl-order-entry__submit owl-side-buy';
  submitBtn.textContent = '送出委託';

  orderPanelHost.append(symbolLine, orderDisabled, sideRow, formGrid, submitBtn, orderMsg);

  let selectedSide: 'BUY' | 'SELL' = 'BUY';

  const dockPanels: DockPanelDef[] = [
    {
      id: 'order',
      label: '下單匣',
      title: '下單匣',
      iconSvg: ICON_ORDER_ENTRY,
      render: (host) => {
        host.replaceChildren(orderPanelHost);
      },
    },
    {
      id: 'strategies',
      label: '策略列表',
      title: '策略列表',
      iconSvg: ICON_STRATEGIES,
      render: (host) => {
        host.replaceChildren(strategyPanelHost);
      },
    },
  ];

  function renderRightRail(): void {
    rightRail.replaceChildren(
      ...dockPanels.map((panel) => {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'owl-chart-right-rail__btn';
        btn.dataset.panel = panel.id;
        btn.setAttribute('role', 'tab');
        btn.title = panel.title;
        btn.setAttribute('aria-label', panel.title);
        const isActive = dockOpen && activeDockPanel === panel.id;
        btn.setAttribute('aria-selected', isActive ? 'true' : 'false');
        btn.innerHTML = panel.iconSvg;
        btn.addEventListener('click', () => {
          if (dockOpen && activeDockPanel === panel.id) {
            setDockOpen(false);
            return;
          }
          activeDockPanel = panel.id;
          setDockOpen(true);
          renderDockBody();
          renderRightRail();
        });
        return btn;
      }),
    );
  }

  function renderDockBody(): void {
    const panel = dockPanels.find((p) => p.id === activeDockPanel) ?? dockPanels[0];
    dockTitle.textContent = panel?.title ?? '';
    dockBody.replaceChildren();
    const host = document.createElement('div');
    host.className = 'owl-dock-panel-host';
    dockBody.append(host);
    panel?.render(host);
    syncOrderEntryUi();
  }

  function setDockOpen(open: boolean): void {
    dockOpen = open;
    dock.hidden = !open;
    writeBool(DOCK_OPEN_KEY, open);
    renderRightRail();
    notifyChartResize();
  }

  function setBottomOpen(open: boolean): void {
    bottomOpen = open;
    bottom.hidden = !open;
    bottomToggle.textContent = open ? '▾' : '▴';
    bottomToggle.title = open ? '收合交易面板' : '展開交易面板';
    writeBool(BOTTOM_OPEN_KEY, open);
    notifyChartResize();
  }

  async function refreshContinuousBanner(): Promise<void> {
    const symbol = ctx.getSymbol().trim();
    if (!symbol) {
      continuousBanner.classList.add('owl-hidden');
      continuousBanner.textContent = '';
      return;
    }
    try {
      const detail = await getJson<SymbolDto>(`/api/symbols/${encodeURIComponent(symbol)}`);
      const active: ActiveContractDto | null | undefined = detail.activeContract;
      if (!active) {
        continuousBanner.classList.add('owl-hidden');
        continuousBanner.textContent = '';
        return;
      }
      const contract =
        active.outrightInstrumentId ?? active.canonicalContractId ?? active.brokerMarketDataSymbol ?? '';
      continuousBanner.classList.remove('owl-hidden');
      continuousBanner.textContent = `連續商品 · 目前契約 ${contract}（${active.expiryYyyyMm ?? ''}）`;
    } catch {
      continuousBanner.classList.add('owl-hidden');
      continuousBanner.textContent = '';
    }
  }

  function syncOrderEntryUi(): void {
    const symbol = ctx.getSymbol();
    const exchange = ctx.getExchange();
    const displayName = effectiveDisplayName(symbol, ctx.getDisplayName());
    const displayHtml = displayName
      ? ` <span class="owl-order-entry__display-name">${escapeHtml(displayName)}</span>`
      : '';
    const dockTitle = displayName ? `${symbol} ${displayName}` : symbol;
    symbolLine.innerHTML = `<span class="owl-order-entry__sym">${escapeHtml(symbol)}${displayHtml}</span><span class="owl-order-entry__ex">${escapeHtml(exchange)}</span>`;
    symbolLine.title = dockTitle ? `${dockTitle} · ${exchange}` : exchange;
    void refreshContinuousBanner();
    buyBtn.setAttribute('aria-pressed', selectedSide === 'BUY' ? 'true' : 'false');
    sellBtn.setAttribute('aria-pressed', selectedSide === 'SELL' ? 'true' : 'false');
    const canTrade = runtimeActive && Boolean(ctx.getAccountId());
    orderDisabled.hidden = canTrade;
    submitBtn.disabled = !canTrade;
    formGrid.querySelectorAll('input, select').forEach((el) => {
      (el as HTMLInputElement | HTMLSelectElement).disabled = !canTrade;
    });
    buyBtn.disabled = !canTrade;
    sellBtn.disabled = !canTrade;
    const type = (formGrid.querySelector('#oe-type') as HTMLSelectElement).value as
      | 'LIMIT'
      | 'MARKET'
      | 'RANGE_MARKET';
    const priceInput = formGrid.querySelector('#oe-price') as HTMLInputElement;
    const tifSelect = formGrid.querySelector('#oe-tif') as HTMLSelectElement;
    const sessionSelect = formGrid.querySelector('#oe-session') as HTMLSelectElement;
    const orderTypeSelect = formGrid.querySelector('#oe-ordertype') as HTMLSelectElement;
    const nonLimitMarket = marketStyleOrderType(type);
    priceInput.disabled = !canTrade || nonLimitMarket;
    if (nonLimitMarket) {
      priceInput.value = '';
    }
    const rodDisabled = nonLimitMarket;
    Array.from(tifSelect.options).forEach((opt) => {
      if (opt.value === 'DAY') opt.disabled = rodDisabled;
    });
    const coercedTif = normalizedTimeInForce(type, tifSelect.value as 'DAY' | 'IOC' | 'FOK');
    if (coercedTif !== tifSelect.value) {
      tifSelect.value = coercedTif;
    }
    const fdayOpt = Array.from(orderTypeSelect.options).find((o) => o.value === 'FdayTrade');
    if (fdayOpt) {
      const blockFday = sessionSelect.value === 'Night';
      fdayOpt.disabled = blockFday;
      if (blockFday && orderTypeSelect.value === 'FdayTrade') {
        orderTypeSelect.value = 'Auto';
      }
    }
    submitBtn.classList.remove('owl-side-buy', 'owl-side-sell');
    submitBtn.classList.add(selectedSide === 'BUY' ? 'owl-side-buy' : 'owl-side-sell');
    const qtyLabel = formGrid.querySelector('#oe-qty-label');
    const stockLotField = formGrid.querySelector('.owl-field--stock-only') as HTMLElement;
    const isStock = /^\d+$/.test(symbol);
    stockLotField.classList.toggle('owl-hidden', !isStock);
    const stockLot = (formGrid.querySelector('#oe-stock-lot') as HTMLSelectElement)?.value;
    if (qtyLabel) {
      qtyLabel.textContent = isStock
        ? stockLot === 'IntradayOdd'
          ? '股數'
          : '張'
        : quantityUnitLabel(symbol);
    }
  }

  function notifyChartResize(): void {
    globalThis.dispatchEvent(new Event('resize'));
  }

  function renderBottomTabs(): void {
    const defs: Array<{ id: typeof bottomTab; label: string; count: number }> = [
      { id: 'orders', label: '委託', count: snapshot.orders.length },
      { id: 'fills', label: '成交', count: snapshot.fills.length },
      { id: 'positions', label: '未平倉', count: snapshot.positions.filter((p) => p.side !== 'FLAT' && p.qty > 0).length },
      { id: 'logs', label: 'Log', count: logEntries.size },
    ];
    bottomTabs.replaceChildren(
      ...defs.map((tab) => {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'oac-btn owl-chart-bottom__tab';
        btn.dataset.tab = tab.id;
        btn.setAttribute('role', 'tab');
        btn.setAttribute('aria-pressed', tab.id === bottomTab ? 'true' : 'false');
        btn.innerHTML = `${escapeHtml(tab.label)} <span class="owl-badge">${tab.count}</span>`;
        btn.addEventListener('click', () => {
          bottomTab = tab.id;
          renderBottomBody();
          renderBottomTabs();
        });
        return btn;
      }),
    );
  }

  function emptyRow(message: string): string {
    return `<tr><td colspan="99" class="owl-table-empty">${escapeHtml(message)}</td></tr>`;
  }

  function renderOrdersTable(): string {
    if (!runtimeActive) return emptyRow('尚未啟動交易 Runtime');
    if (snapshot.orders.length === 0) return emptyRow('目前無委託');
    return snapshot.orders
      .map(
        (o: ChartOrderRow) => `
        <tr>
          <td class="owl-tabnum">${displayCell(o.orderNo)}</td>
          <td>${displayCell(o.marketTypeDisplay)}</td>
          <td>${escapeHtml(o.symbol)}</td>
          <td class="${sideClass(o.side)}">${escapeHtml(o.side === 'BUY' ? '買' : '賣')}</td>
          <td>${displayCell(o.orderTypeDisplay)}</td>
          <td>${displayCell(o.priceConditionDisplay ?? o.type)}</td>
          <td class="owl-tabnum">${displayCell(o.price)}</td>
          <td class="owl-tabnum">${displayCell(o.afterLot)}</td>
          <td class="owl-tabnum">${displayCell(o.filledLot)}</td>
          <td class="owl-tabnum">${displayCell(o.remainingLot ?? o.qty)}</td>
          <td>${escapeHtml(o.status)}</td>
          <td>${displayCell(o.lastTime)}</td>
          <td class="owl-trade-error">${displayCell(o.errorMessage)}</td>
          <td class="owl-order-actions">
            ${isModifiableOrder(o) ? `<button type="button" class="oac-btn owl-btn-compact" data-modify="${escapeHtml(o.id)}" data-price="${o.price ?? ''}" data-qty="${o.afterLot ?? o.qty}" data-filled="${o.filledLot ?? 0}" data-symbol="${escapeHtml(o.symbol)}">改單</button>` : ''}
            <button type="button" class="oac-btn owl-btn-compact" data-cancel="${escapeHtml(o.id)}">取消</button>
          </td>
        </tr>`,
      )
      .join('');
  }

  function renderFillsTable(): string {
    if (!runtimeActive) return emptyRow('尚未啟動交易 Runtime');
    if (snapshot.fills.length === 0) return emptyRow('尚無成交紀錄');
    return snapshot.fills
      .map(
        (f: ChartFillRow) => `
        <tr>
          <td>${displayCell(f.filledTimeDisplay)}</td>
          <td class="owl-tabnum">${displayCell(f.orderId)}</td>
          <td>${displayCell(f.marketTypeDisplay)}</td>
          <td>${escapeHtml(f.symbol)}</td>
          <td class="${sideClass(f.side)}">${escapeHtml(f.side === 'BUY' ? '買' : '賣')}</td>
          <td>${displayCell(f.orderTypeDisplay)}</td>
          <td class="owl-tabnum">${f.qty}</td>
          <td class="owl-tabnum">${displayCell(f.filledAvgPrice ?? f.price)}</td>
          <td>${escapeHtml(f.status)}</td>
        </tr>`,
      )
      .join('');
  }

  function renderPositionsTable(): string {
    if (!runtimeActive) return emptyRow('尚未啟動交易 Runtime');
    const rows = snapshot.positions.filter((p) => p.side !== 'FLAT' && p.qty > 0);
    if (rows.length === 0) return emptyRow('目前無未平倉');
    return rows
      .map(
        (p: ChartPositionRow) => `
        <tr>
          <td>${escapeHtml(p.symbol)}</td>
          <td>${displayCell(p.positionKindDisplay)}</td>
          <td class="${sideClass(p.side)}">${escapeHtml(p.side === 'LONG' ? '多' : '空')}</td>
          <td class="owl-tabnum">${displayCell(p.origLots)}</td>
          <td class="owl-tabnum">${displayCell(p.tradableLots ?? p.qty)}</td>
          <td class="owl-tabnum">${p.avgPrice}</td>
          <td class="owl-tabnum">${displayCell(p.marketPrice)}</td>
          <td class="owl-tabnum">${p.unrealizedPnl ?? '—'}</td>
          <td>${displayCell(p.currency)}</td>
          <td><button type="button" class="oac-btn owl-btn-compact" data-close="${escapeHtml(p.symbol)}" data-side="${escapeHtml(p.side)}">平倉</button></td>
        </tr>`,
      )
      .join('');
  }

  function sortedLogEntries(): RuntimeLogEntry[] {
    return [...logEntries.values()].sort((a, b) => a.id - b.id).slice(-2000);
  }

  function renderLogToolbar(): HTMLElement {
    const bar = document.createElement('div');
    bar.className = 'owl-log-toolbar';
    const categories: RuntimeLogCategoryFilter[] = ['all', 'system', 'api', 'strategy'];
    const categoryRow = document.createElement('div');
    categoryRow.className = 'owl-log-toolbar__filters';
    for (const cat of categories) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'oac-btn owl-log-filter-btn';
      btn.dataset.filterCategory = cat;
      btn.setAttribute('aria-pressed', logViewState.category === cat ? 'true' : 'false');
      btn.textContent = cat === 'all' ? '全部' : CATEGORY_LABELS[cat];
      categoryRow.append(btn);
    }

    const levels: RuntimeLogLevelFilter[] = ['all', 'info', 'warn', 'error'];
    const levelRow = document.createElement('div');
    levelRow.className = 'owl-log-toolbar__filters';
    for (const level of levels) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'oac-btn owl-log-filter-btn';
      btn.dataset.filterLevel = level;
      btn.setAttribute('aria-pressed', logViewState.level === level ? 'true' : 'false');
      btn.textContent = level === 'all' ? '全部' : level.toUpperCase();
      levelRow.append(btn);
    }

    const search = document.createElement('input');
    search.type = 'search';
    search.className = 'owl-log-search';
    search.placeholder = '關鍵字…';
    search.value = logViewState.query;

    const autoScroll = document.createElement('label');
    autoScroll.className = 'owl-check owl-log-autoscroll';
    autoScroll.innerHTML = `<input type="checkbox" ${logViewState.autoScroll ? 'checked' : ''} /> 自動捲動`;

    const clearBtn = document.createElement('button');
    clearBtn.type = 'button';
    clearBtn.className = 'oac-btn owl-log-clear';
    clearBtn.textContent = '清除';

    bar.append(categoryRow, levelRow, search, autoScroll, clearBtn);
    return bar;
  }

  function wireLogToolbar(host: HTMLElement): void {
    host.querySelectorAll<HTMLButtonElement>('[data-filter-category]').forEach((btn) => {
      btn.addEventListener('click', () => {
        logViewState.category = (btn.dataset.filterCategory ?? 'all') as RuntimeLogCategoryFilter;
        lastLogId = 0;
        logEntries.clear();
        void refreshLogs(true);
        renderBottomBody();
      });
    });
    host.querySelectorAll<HTMLButtonElement>('[data-filter-level]').forEach((btn) => {
      btn.addEventListener('click', () => {
        logViewState.level = (btn.dataset.filterLevel ?? 'all') as RuntimeLogLevelFilter;
        lastLogId = 0;
        logEntries.clear();
        void refreshLogs(true);
        renderBottomBody();
      });
    });
    const search = host.querySelector<HTMLInputElement>('.owl-log-search');
    search?.addEventListener('change', () => {
      logViewState.query = search.value;
      lastLogId = 0;
      logEntries.clear();
      void refreshLogs(true);
    });
    const auto = host.querySelector<HTMLInputElement>('.owl-log-autoscroll input');
    auto?.addEventListener('change', () => {
      logViewState.autoScroll = auto.checked;
    });
    host.querySelector('.owl-log-clear')?.addEventListener('click', () => {
      void (async () => {
        try {
          await clearRuntimeLogs(logViewState.category);
          logEntries.clear();
          lastLogId = 0;
          logExpandedIds.clear();
          renderBottomTabs();
          renderBottomBody();
        } catch {
          // ignore
        }
      })();
    });
  }

  function wireLogRows(): void {
    bottomBody.querySelectorAll<HTMLButtonElement>('.owl-log-detail-toggle').forEach((btn) => {
      btn.addEventListener('click', () => {
        const row = btn.closest('tr');
        const id = Number(row?.getAttribute('data-log-id') ?? '0');
        const detail = row?.querySelector('.owl-log-detail');
        const expanded = btn.dataset.expanded === '1';
        if (expanded) {
          logExpandedIds.delete(id);
          btn.dataset.expanded = '0';
          btn.textContent = '▸';
          detail?.setAttribute('hidden', '');
        } else {
          logExpandedIds.add(id);
          btn.dataset.expanded = '1';
          btn.textContent = '▾';
          detail?.removeAttribute('hidden');
        }
      });
    });
  }

  async function refreshLogs(forceFull = false): Promise<void> {
    if (logPollBusy) return;
    logPollBusy = true;
    try {
      const sinceId = forceFull ? 0 : lastLogId;
      const result = await fetchRuntimeLogs({
        sinceId,
        category: logViewState.category,
        level: logViewState.level,
        query: logViewState.query,
      });
      if (forceFull) {
        logEntries.clear();
      }
      for (const entry of result.entries) {
        logEntries.set(entry.id, entry);
      }
      if (result.latestId > lastLogId) {
        lastLogId = result.latestId;
      }
      while (logEntries.size > 2500) {
        const first = sortedLogEntries()[0];
        if (!first) break;
        logEntries.delete(first.id);
      }
      if (bottomTab === 'logs') {
        renderBottomTabs();
        const stream = bottomBody.querySelector('.owl-log-stream');
        if (stream) {
          const atBottom =
            stream.scrollTop + stream.clientHeight >= stream.scrollHeight - 24;
          stream.innerHTML = renderLogTableHtml(sortedLogEntries(), logExpandedIds);
          wireLogRows();
          if (logViewState.autoScroll && (atBottom || forceFull)) {
            stream.scrollTop = stream.scrollHeight;
          }
        }
      }
    } finally {
      logPollBusy = false;
    }
  }

  function renderBottomBody(): void {
    if (bottomTab === 'logs') {
      bottomBody.replaceChildren();
      const toolbar = renderLogToolbar();
      wireLogToolbar(toolbar);
      const stream = document.createElement('div');
      stream.className = 'owl-log-stream';
      stream.innerHTML = renderLogTableHtml(sortedLogEntries(), logExpandedIds);
      bottomBody.append(toolbar, stream);
      wireLogRows();
      void refreshLogs(true);
      return;
    }

    const tables: Record<Exclude<typeof bottomTab, 'logs'>, string> = {
      orders: `<div class="owl-trade-table-scroll"><table class="owl-table owl-trade-table"><thead><tr>
        <th>委託書號</th><th>盤別</th><th>商品</th><th>買賣</th><th>倉別</th><th>條件</th><th>委託價</th>
        <th>有效</th><th>成交</th><th>剩餘</th><th>狀態</th><th>異動</th><th>訊息</th><th></th>
      </tr></thead><tbody>${renderOrdersTable()}</tbody></table></div>`,
      fills: `<div class="owl-trade-table-scroll"><table class="owl-table owl-trade-table"><thead><tr>
        <th>成交時間</th><th>委託書號</th><th>盤別</th><th>商品</th><th>買賣</th><th>倉別</th><th>成交量</th><th>成交價</th><th>狀態</th>
      </tr></thead><tbody>${renderFillsTable()}</tbody></table></div>`,
      positions: `<div class="owl-trade-table-scroll"><table class="owl-table owl-trade-table"><thead><tr>
        <th>商品</th><th>類別</th><th>方向</th><th>原始</th><th>可平</th><th>均價</th><th>即時</th><th>未實現損益</th><th>幣別</th><th></th>
      </tr></thead><tbody>${renderPositionsTable()}</tbody></table></div>`,
    };
    bottomBody.innerHTML = tables[bottomTab];
    bottomBody.querySelectorAll<HTMLButtonElement>('[data-cancel]').forEach((btn) => {
      btn.addEventListener('click', () => void cancelOrder(btn.dataset.cancel ?? ''));
    });
    bottomBody.querySelectorAll<HTMLButtonElement>('[data-modify]').forEach((btn) => {
      btn.addEventListener('click', () => {
        openModifyDialog({
          id: btn.dataset.modify ?? '',
          price: btn.dataset.price ? Number(btn.dataset.price) : undefined,
          qty: Number(btn.dataset.qty ?? '0'),
          filled: Number(btn.dataset.filled ?? '0'),
          symbol: btn.dataset.symbol ?? '',
        });
      });
    });
    bottomBody.querySelectorAll<HTMLButtonElement>('[data-close]').forEach((btn) => {
      btn.addEventListener('click', () =>
        void closePosition(btn.dataset.close ?? '', (btn.dataset.side ?? 'LONG') as 'LONG' | 'SHORT'),
      );
    });
  }

  let modifyBackdrop: HTMLDivElement | null = null;

  function closeModifyDialog(): void {
    modifyBackdrop?.remove();
    modifyBackdrop = null;
  }

  function openModifyDialog(row: { id: string; price?: number; qty: number; filled: number; symbol: string }): void {
    closeModifyDialog();
    const unit = quantityUnitLabel(row.symbol);
    modifyBackdrop = document.createElement('div');
    modifyBackdrop.className = 'owl-modify-backdrop';
    modifyBackdrop.dataset.originalQty = String(row.qty);
    modifyBackdrop.dataset.originalPrice = row.price !== undefined ? String(row.price) : '';
    modifyBackdrop.innerHTML = `
      <div class="owl-modify-dialog" role="dialog" aria-label="改單">
        <header class="owl-modify-dialog__header">
          <strong>改單 · ${escapeHtml(row.symbol)}</strong>
          <button type="button" class="oac-btn owl-modify-dialog__close" aria-label="關閉">×</button>
        </header>
        <div class="owl-modify-dialog__body">
          <label class="owl-field"><span>限價</span>
            <input id="owl-mod-price" type="number" step="any" value="${row.price ?? ''}" />
          </label>
          <label class="owl-field"><span>新有效${escapeHtml(unit)}（含已成交，僅能減量）</span>
            <input id="owl-mod-qty" type="number" min="1" step="1" value="${row.qty}" />
          </label>
          <p class="owl-muted owl-modify-dialog__hint">已成交 ${row.filled} ${escapeHtml(unit)}。改量請輸入新的有效總量（≥ 已成交）。</p>
        </div>
        <footer class="owl-modify-dialog__footer">
          <button type="button" class="oac-btn" data-mod-cancel>取消</button>
          <button type="button" class="oac-btn owl-order-entry__submit" data-mod-submit>送出改單</button>
        </footer>
        <p class="owl-modify-dialog__msg owl-muted"></p>
      </div>`;
    document.body.append(modifyBackdrop);
    modifyBackdrop.addEventListener('click', (ev) => {
      if (ev.target === modifyBackdrop) closeModifyDialog();
    });
    modifyBackdrop.querySelector('.owl-modify-dialog__close')?.addEventListener('click', closeModifyDialog);
    modifyBackdrop.querySelector('[data-mod-cancel]')?.addEventListener('click', closeModifyDialog);
    modifyBackdrop.querySelector('[data-mod-submit]')?.addEventListener('click', () => {
      void submitModify(row.id, modifyBackdrop!);
    });
  }

  async function submitModify(orderId: string, backdrop: HTMLDivElement): Promise<void> {
    const msg = backdrop.querySelector('.owl-modify-dialog__msg') as HTMLElement;
    const priceRaw = (backdrop.querySelector('#owl-mod-price') as HTMLInputElement).value;
    const qtyRaw = (backdrop.querySelector('#owl-mod-qty') as HTMLInputElement).value;
    const originalQty = Number(backdrop.dataset.originalQty ?? '');
    const originalPriceRaw = backdrop.dataset.originalPrice ?? '';
    const originalPrice = originalPriceRaw ? Number(originalPriceRaw) : undefined;
    const parsedPrice = priceRaw ? Number(priceRaw) : undefined;
    const parsedQty = qtyRaw ? Number(qtyRaw) : undefined;
    const price =
      parsedPrice !== undefined && parsedPrice !== originalPrice ? parsedPrice : undefined;
    const quantity =
      parsedQty !== undefined && Number.isFinite(originalQty) && parsedQty !== originalQty
        ? parsedQty
        : undefined;
    if (price === undefined && quantity === undefined) {
      msg.className = 'owl-modify-dialog__msg owl-error';
      msg.textContent = '請輸入新價格或新數量';
      return;
    }
    if (price !== undefined && price <= 0) {
      msg.className = 'owl-modify-dialog__msg owl-error';
      msg.textContent = '限價必須大於 0';
      return;
    }
    try {
      await orderFeed.modify(orderId, { price, quantity });
      msg.className = 'owl-modify-dialog__msg owl-ok';
      msg.textContent = '改單已送出';
      closeModifyDialog();
      await refreshSnapshot();
    } catch (err) {
      msg.className = 'owl-modify-dialog__msg owl-error';
      msg.textContent = err instanceof Error ? err.message : String(err);
    }
  }

  async function cancelOrder(orderId: string): Promise<void> {
    if (!orderId) return;
    try {
      await orderFeed.cancel(orderId);
      orderMsg.className = 'owl-order-entry__msg owl-ok';
      orderMsg.textContent = '刪單已送出';
      await refreshSnapshot();
    } catch (err) {
      orderMsg.className = 'owl-order-entry__msg owl-error';
      orderMsg.textContent = err instanceof Error ? err.message : String(err);
    }
  }

  async function closePosition(symbol: string, side: 'LONG' | 'SHORT'): Promise<void> {
    if (!symbol) return;
    const closeSide = side === 'LONG' ? 'SELL' : 'BUY';
    const row = snapshot.positions.find((p) => p.symbol === symbol);
    const qty = row?.qty ?? 1;
    if (!isChartTradingArmed()) {
      orderMsg.className = 'owl-order-entry__msg owl-error';
      orderMsg.textContent = '請先勾選「啟用圖表下單」後再平倉';
      return;
    }
    try {
      await orderFeed.place({
        symbol,
        exchange: ctx.getExchange(),
        side: closeSide,
        type: 'MARKET',
        qty,
        product: 'NRML',
        duration: 'ioc',
        mode: 'analyzer',
      });
      orderMsg.className = 'owl-order-entry__msg owl-ok';
      orderMsg.textContent = '平倉委託已送出';
      await refreshSnapshot();
    } catch (err) {
      orderMsg.className = 'owl-order-entry__msg owl-error';
      orderMsg.textContent = String(err);
    }
  }

  async function submitOrder(): Promise<void> {
    orderMsg.textContent = '';
    orderMsg.className = 'owl-order-entry__msg owl-muted';
    const type = (formGrid.querySelector('#oe-type') as HTMLSelectElement).value as
      | 'LIMIT'
      | 'MARKET'
      | 'RANGE_MARKET';
    const tif = (formGrid.querySelector('#oe-tif') as HTMLSelectElement).value as 'DAY' | 'IOC' | 'FOK';
    const sessionOverride = (formGrid.querySelector('#oe-session') as HTMLSelectElement).value;
    const futOptOrderType = (formGrid.querySelector('#oe-ordertype') as HTMLSelectElement).value;
    const stockLotKind = (formGrid.querySelector('#oe-stock-lot') as HTMLSelectElement)?.value;
    const qty = Number((formGrid.querySelector('#oe-qty') as HTMLInputElement).value);
    const priceRaw = (formGrid.querySelector('#oe-price') as HTMLInputElement).value;
    const price = priceRaw ? Number(priceRaw) : undefined;
    const qtyLabel = (formGrid.querySelector('#oe-qty-label') as HTMLElement)?.textContent ?? '數量';
    if (!Number.isFinite(qty) || qty <= 0) {
      orderMsg.className = 'owl-order-entry__msg owl-error';
      orderMsg.textContent = `請輸入有效${qtyLabel}`;
      return;
    }
    if (type === 'LIMIT' && (price === undefined || !Number.isFinite(price))) {
      orderMsg.className = 'owl-order-entry__msg owl-error';
      orderMsg.textContent = '限價單請輸入價格';
      return;
    }
    if (marketStyleOrderType(type) && tif === 'DAY') {
      orderMsg.className = 'owl-order-entry__msg owl-error';
      orderMsg.textContent = '市價／範圍市價不可使用 ROD';
      return;
    }
    if (sessionOverride === 'Night' && futOptOrderType === 'FdayTrade') {
      orderMsg.className = 'owl-order-entry__msg owl-error';
      orderMsg.textContent = '當沖委託不支援夜盤';
      return;
    }
    if (!isChartTradingArmed()) {
      orderMsg.className = 'owl-order-entry__msg owl-error';
      orderMsg.textContent = '請先勾選「啟用圖表下單」後再送出委託';
      return;
    }
    try {
      const body = buildChartPlaceOrderBody({
        symbol: ctx.getSymbol(),
        exchange: ctx.getExchange(),
        accountId: ctx.getAccountId(),
        side: selectedSide,
        type,
        timeInForce: tif,
        sessionOverride,
        futOptOrderType,
        stockLotKind,
        qty,
        price,
      });
      await orderFeed.place({
        symbol: body.symbol,
        exchange: body.exchange,
        side: body.side,
        type: body.type,
        qty: body.qty,
        price: body.price,
        product: body.product,
        duration: body.timeInForce === 'DAY' ? 'day' : body.timeInForce === 'IOC' ? 'ioc' : 'fok',
        mode: 'analyzer',
        sessionOverride: body.sessionOverride,
        futOptOrderType: body.futOptOrderType,
        stockLotKind: body.stockLotKind,
      });
      orderMsg.className = 'owl-order-entry__msg owl-ok';
      orderMsg.textContent = '委託已送出';
      await refreshSnapshot();
    } catch (err) {
      orderMsg.className = 'owl-order-entry__msg owl-error';
      orderMsg.textContent = String(err);
    }
  }

  async function refreshSnapshot(): Promise<void> {
    runtimeActive = await fetchRuntimeActive();
    syncOrderEntryUi();
    snapshot = await fetchTradingSnapshot(ctx.getAccountId(), ctx.getSymbol());
    if (snapshot.syncWarning) {
      orderMsg.className = 'owl-order-entry__msg owl-error';
      orderMsg.textContent = snapshot.syncWarning;
    }
    renderBottomTabs();
    renderBottomBody();
    ctx.onSnapshotChange?.(snapshot);
  }

  dockClose.addEventListener('click', () => setDockOpen(false));

  const onDockKeyDown = (ev: KeyboardEvent): void => {
    if (ev.key !== 'Escape' || !dockOpen) return;
    const target = ev.target;
    if (
      target instanceof HTMLInputElement
      || target instanceof HTMLTextAreaElement
      || target instanceof HTMLSelectElement
    ) {
      return;
    }
    setDockOpen(false);
  };
  document.addEventListener('keydown', onDockKeyDown);
  bottomToggle.addEventListener('click', () => setBottomOpen(!bottomOpen));
  buyBtn.addEventListener('click', () => {
    selectedSide = 'BUY';
    syncOrderEntryUi();
  });
  sellBtn.addEventListener('click', () => {
    selectedSide = 'SELL';
    syncOrderEntryUi();
  });
  for (const id of ['#oe-type', '#oe-tif', '#oe-session', '#oe-ordertype', '#oe-stock-lot']) {
    formGrid.querySelector(id)?.addEventListener('change', () => syncOrderEntryUi());
  }
  submitBtn.addEventListener('click', () => void submitOrder());

  let dockDrag: { startX: number; startW: number } | undefined;
  dockResize.addEventListener('pointerdown', (ev) => {
    if (!dockOpen) return;
    dockDrag = { startX: ev.clientX, startW: dockWidth };
    dockResize.setPointerCapture(ev.pointerId);
    ev.preventDefault();
  });
  dockResize.addEventListener('pointermove', (ev) => {
    if (!dockDrag) return;
    const delta = dockDrag.startX - ev.clientX;
    dockWidth = Math.min(480, Math.max(220, dockDrag.startW + delta));
    dock.style.width = `${dockWidth}px`;
    notifyChartResize();
  });
  dockResize.addEventListener('pointerup', () => {
    if (dockDrag) writeNumber(DOCK_WIDTH_KEY, dockWidth);
    dockDrag = undefined;
  });

  let bottomDrag: { startY: number; startH: number } | undefined;
  bottomHandle.addEventListener('pointerdown', (ev) => {
    if (!bottomOpen) return;
    bottomDrag = { startY: ev.clientY, startH: bottomHeight };
    bottomHandle.setPointerCapture(ev.pointerId);
    ev.preventDefault();
  });
  bottomHandle.addEventListener('pointermove', (ev) => {
    if (!bottomDrag) return;
    const delta = bottomDrag.startY - ev.clientY;
    bottomHeight = Math.min(420, Math.max(120, bottomDrag.startH + delta));
    bottom.style.height = `${bottomHeight}px`;
    notifyChartResize();
  });
  bottomHandle.addEventListener('pointerup', () => {
    if (bottomDrag) writeNumber(BOTTOM_HEIGHT_KEY, bottomHeight);
    bottomDrag = undefined;
  });

  renderRightRail();
  renderDockBody();
  renderBottomTabs();
  renderBottomBody();

  const poll = globalThis.setInterval(() => {
    void refreshSnapshot();
    if (bottomTab === 'logs') {
      void refreshLogs();
    }
  }, 1000);
  void refreshSnapshot();

  const resizeObs = new ResizeObserver(() => notifyChartResize());
  resizeObs.observe(center);

  return {
    refreshSnapshot,
    syncSymbolMeta: () => {
      syncOrderEntryUi();
    },
    setRuntimeActive: (active: boolean) => {
      runtimeActive = active;
      syncOrderEntryUi();
      void refreshSnapshot();
    },
    destroy: () => {
      globalThis.clearInterval(poll);
      resizeObs.disconnect();
      document.removeEventListener('keydown', onDockKeyDown);
      strategyPanel.destroy();
      closeModifyDialog();
      row.replaceWith(chartContainer);
    },
  };
}

let dockStylesInjected = false;

function injectDockStyles(): void {
  if (dockStylesInjected) return;
  dockStylesInjected = true;
  const style = document.createElement('style');
  style.textContent =
    PANEL_DOCK_CSS +
    `
.owl-order-actions { display: flex; gap: 4px; flex-wrap: wrap; }
`;
  document.head.append(style);
}