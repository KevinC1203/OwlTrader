import type { Chart } from 'openalgo-charts';
import { BuySellButtons } from 'openalgo-charts';
import {
  OrderEngine,
  TradeController,
  validatePrice,
  type MarketDepth,
  type OrderConstraints,
} from 'openalgo-charts/trade';
import {
  computeFixedDomLadderTopPx,
  createChartFixedDomLadder,
} from './chartFixedDomLadder';
import { mountChartTradeControls } from './chartTradeControlsMount';
import type { OwlTraderOrderFeed } from './owlTraderOrderFeed';
import type { TradingSnapshot } from './tradingSnapshot';
import {
  filterSnapshotForSymbol,
  toTradeTierOrders,
  toTradeTierPositions,
} from './tradingSnapshotMappers';
import { isChartTradingArmed, requireChartTradingArmed } from './chartTradingArmed';
import { showChartTradingToast } from './chartTradingToast';
import { apiBase } from './settingsApi';
import { chartLegendOffsetPx } from './chartSymbolDisplay';

const BUY_SELL_KEY = 'owl.chart.buySellOn';
const DOM_KEY = 'owl.chart.domOn';
const QTY_STEPS = [1, 2, 3, 5, 10];

export type ChartOrderDefaults = {
  sessionOverride?: string;
  futOptOrderType?: string;
  timeInForce?: 'DAY' | 'IOC' | 'FOK';
  stockLotKind?: string;
};

export type ChartOnChartTradingOptions = {
  chart: Chart;
  chartRoot: HTMLElement;
  orderEngine: OrderEngine;
  orderFeed: OwlTraderOrderFeed;
  getSymbol: () => string;
  getExchange: () => string;
  getTickSize: () => number;
  getQty: () => number;
  setQty?: (qty: number) => void;
  getOrderDefaults?: () => ChartOrderDefaults;
  onAfterCommand?: () => void | Promise<void>;
};

export type ChartOnChartTradingHandle = {
  syncSnapshot: (snapshot: TradingSnapshot) => void;
  applyDepth: (depth: MarketDepth | null) => void;
  refreshDepthSubscription: () => void;
  destroy: () => void;
};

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

function chartSession(): string {
  return (globalThis as { __OWL_CHART_SESSION__?: string }).__OWL_CHART_SESSION__ ?? 'regular';
}

type DepthDto = {
  ltp?: number;
  bids?: Array<{ price: number; qty: number }>;
  asks?: Array<{ price: number; qty: number }>;
  timeSec?: number;
};

function dtoToMarketDepth(dto: DepthDto | null, fallbackLtp: number): MarketDepth | null {
  if (!dto) return null;
  const bids = (dto.bids ?? []).map((l) => ({ price: l.price, qty: l.qty }));
  const asks = (dto.asks ?? []).map((l) => ({ price: l.price, qty: l.qty }));
  const ltp = dto.ltp && dto.ltp > 0 ? dto.ltp : fallbackLtp;
  if (bids.length === 0 && asks.length === 0 && ltp <= 0) return null;
  return {
    bids,
    asks,
    ltp,
    timeSec: dto.timeSec,
  };
}

export function mountChartOnChartTrading(opts: ChartOnChartTradingOptions): ChartOnChartTradingHandle {
  const { chart, chartRoot, orderEngine, orderFeed } = opts;
  let buySellVisible = readBool(BUY_SELL_KEY, true);
  let domVisible = readBool(DOM_KEY, false);
  let depthUnsub: (() => void) | undefined;
  let lastDepth: MarketDepth | null = null;
  let lastLtp = 0;

  const constraints = (): OrderConstraints => ({ tickSize: opts.getTickSize() });

  const tradeHost = {
    addPrimitive: (p: Parameters<Chart['addPrimitive']>[0]) => chart.addPrimitive(p),
    removePrimitive: (p: Parameters<Chart['removePrimitive']>[0]) => chart.removePrimitive(p),
  };
  const tradeController = new TradeController(tradeHost);

  const legend = chartLegendOffsetPx();
  const buySell = new BuySellButtons({
    id: 'owltrade',
    position: 'top-right',
    margin: { x: 12, y: legend.top },
    qty: opts.getQty(),
    buyLabel: '買進',
    sellLabel: '賣出',
    scale: 0.92,
  });

  const chartCenter =
    chartRoot.querySelector('.owl-chart-center') instanceof HTMLElement
      ? (chartRoot.querySelector('.owl-chart-center') as HTMLElement)
      : chartRoot;

  const fixedDomLadder = createChartFixedDomLadder({
    onLevelClick: (side, price) => {
      const orderSide = side === 'bid' ? 'SELL' : 'BUY';
      void placeLimit(orderSide, price);
    },
  });
  chartCenter.append(fixedDomLadder.element);

  const controls = document.createElement('div');
  controls.className = 'owl-chart-trade-controls';
  controls.innerHTML = `
    <button type="button" class="oac-btn owl-chart-trade-toggle" data-toggle="buysell" aria-pressed="true">快買賣</button>
    <button type="button" class="oac-btn owl-chart-trade-toggle" data-toggle="dom" aria-pressed="false">深度</button>`;
  mountChartTradeControls(chartRoot, controls);

  function syncToggleUi(): void {
    controls.querySelectorAll<HTMLButtonElement>('[data-toggle]').forEach((btn) => {
      const kind = btn.dataset.toggle;
      const on = kind === 'buysell' ? buySellVisible : domVisible;
      btn.setAttribute('aria-pressed', on ? 'true' : 'false');
      btn.classList.toggle('is-on', on);
    });
  }

  function syncDomLadderTop(): void {
    fixedDomLadder.setTopPx(computeFixedDomLadderTopPx(buySellVisible, legend.top));
  }

  function attachBuySell(): void {
    if (buySellVisible) chart.addPrimitive(buySell);
    else chart.removePrimitive(buySell);
    syncDomLadderTop();
  }

  function attachDom(): void {
    fixedDomLadder.setVisible(domVisible);
    syncDomLadderTop();
    if (domVisible && lastDepth) fixedDomLadder.setDepth(lastDepth);
  }

  attachBuySell();
  attachDom();
  syncDomLadderTop();
  syncToggleUi();
  buySell.setQty(opts.getQty());

  controls.querySelectorAll<HTMLButtonElement>('[data-toggle]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const kind = btn.dataset.toggle;
      if (kind === 'buysell') {
        buySellVisible = !buySellVisible;
        writeBool(BUY_SELL_KEY, buySellVisible);
        attachBuySell();
      } else if (kind === 'dom') {
        domVisible = !domVisible;
        writeBool(DOM_KEY, domVisible);
        attachDom();
        if (domVisible) refreshDepthSubscription();
      }
      syncToggleUi();
    });
  });

  const snapPrice = (price: number): number => {
    const validated = validatePrice(price, constraints());
    return validated.ok && validated.price !== undefined ? validated.price : price;
  };

  const placeLimit = async (side: 'BUY' | 'SELL', rawPrice: number): Promise<void> => {
    if (!requireChartTradingArmed(chartRoot)) return;
    const price = snapPrice(rawPrice);
    const defaults = opts.getOrderDefaults?.() ?? {};
    try {
      await orderFeed.place({
        symbol: opts.getSymbol(),
        exchange: opts.getExchange(),
        side,
        type: 'LIMIT',
        qty: opts.getQty(),
        price,
        product: 'NRML',
        duration: (defaults.timeInForce ?? 'DAY').toLowerCase() as 'day' | 'ioc' | 'fok',
        mode: 'analyzer',
        sessionOverride: defaults.sessionOverride,
        futOptOrderType: defaults.futOptOrderType,
        stockLotKind: defaults.stockLotKind,
      });
      showChartTradingToast(chartRoot, `${side === 'BUY' ? '買進' : '賣出'}限價 ${price} 已送出`, 'ok');
      await opts.onAfterCommand?.();
    } catch (err) {
      showChartTradingToast(chartRoot, err instanceof Error ? err.message : String(err), 'error');
    }
  };

  const placeMarket = async (side: 'BUY' | 'SELL'): Promise<void> => {
    if (!requireChartTradingArmed(chartRoot)) return;
    const defaults = opts.getOrderDefaults?.() ?? {};
    try {
      await orderFeed.place({
        symbol: opts.getSymbol(),
        exchange: opts.getExchange(),
        side,
        type: 'MARKET',
        qty: opts.getQty(),
        product: 'NRML',
        duration: (defaults.timeInForce ?? 'IOC').toLowerCase() as 'day' | 'ioc' | 'fok',
        mode: 'analyzer',
        sessionOverride: defaults.sessionOverride,
        futOptOrderType: defaults.futOptOrderType,
        stockLotKind: defaults.stockLotKind,
      });
      showChartTradingToast(chartRoot, side === 'BUY' ? '買進市價委託已送出' : '賣出市價委託已送出', 'ok');
      await opts.onAfterCommand?.();
    } catch (err) {
      showChartTradingToast(chartRoot, err instanceof Error ? err.message : String(err), 'error');
    }
  };

  const unsubClick = chart.subscribeClick((externalId) => {
    if (externalId === 'owltrade:sell') {
      void placeMarket('SELL');
      return;
    }
    if (externalId === 'owltrade:buy') {
      void placeMarket('BUY');
      return;
    }
    if (externalId === 'owltrade:qty') {
      const current = opts.getQty();
      const idx = QTY_STEPS.indexOf(current);
      const next = QTY_STEPS[(idx + 1) % QTY_STEPS.length] ?? 1;
      opts.setQty?.(next);
      buySell.setQty(next);
      return;
    }

    if (externalId.startsWith('ladder-')) {
      const rest = externalId.slice('ladder-'.length);
      const colon = rest.indexOf(':');
      if (colon < 0) return;
      const side = rest.slice(0, colon);
      const price = Number(rest.slice(colon + 1));
      if (!Number.isFinite(price)) return;
      const orderSide = side === 'bid' ? 'SELL' : 'BUY';
      void placeLimit(orderSide, price);
      return;
    }

    if (externalId.startsWith('order:') && externalId.endsWith('::close')) {
      if (!requireChartTradingArmed(chartRoot)) return;
      const orderId = externalId.slice('order:'.length, -'::close'.length);
      void (async () => {
        try {
          await orderFeed.cancel(orderId);
          showChartTradingToast(chartRoot, '刪單已送出', 'ok');
          await opts.onAfterCommand?.();
        } catch (err) {
          showChartTradingToast(chartRoot, String(err), 'error');
        }
      })();
      return;
    }

    if (externalId.startsWith('position:') && externalId.endsWith('::close')) {
      if (!requireChartTradingArmed(chartRoot)) return;
      const key = externalId.slice('position:'.length, -'::close'.length);
      void (async () => {
        const pos = tradeController.positionOf(externalId);
        const net = pos?.netQty ?? 0;
        if (net === 0) return;
        const side = net > 0 ? 'SELL' : 'BUY';
        const qty = Math.abs(net);
        try {
          const execSymbol = (pos as { executionSymbol?: string } | undefined)?.executionSymbol;
          await orderFeed.place({
            symbol: execSymbol ?? opts.getSymbol(),
            exchange: opts.getExchange(),
            side,
            type: 'MARKET',
            qty,
            product: 'NRML',
            duration: 'ioc',
            mode: 'analyzer',
          });
          showChartTradingToast(chartRoot, `平倉 ${key} 委託已送出`, 'ok');
          await opts.onAfterCommand?.();
        } catch (err) {
          showChartTradingToast(chartRoot, String(err), 'error');
        }
      })();
    }
  });

  const unsubDrag = chart.subscribeDrag(
    (externalId, price) => {
      if (!externalId.startsWith('order:') || externalId.includes('::close')) return;
      const orderId = externalId.slice('order:'.length);
      orderEngine.requestModify(orderId, snapPrice(price));
    },
    (externalId, price) => {
      if (!externalId.startsWith('order:') || externalId.includes('::close')) return;
      if (!requireChartTradingArmed(chartRoot)) return;
      const orderId = externalId.slice('order:'.length);
      void (async () => {
        try {
          await orderFeed.modify(orderId, { price: snapPrice(price) });
          showChartTradingToast(chartRoot, '改價已送出', 'ok');
          await opts.onAfterCommand?.();
        } catch (err) {
          showChartTradingToast(chartRoot, err instanceof Error ? err.message : String(err), 'error');
        }
      })();
    },
  );

  function updateQuotes(depth: MarketDepth | null): void {
    if (!depth) return;
    lastLtp = depth.ltp;
    const bid = depth.bids[0]?.price;
    const ask = depth.asks[0]?.price;
    if (bid !== undefined && ask !== undefined) buySell.setPrices(bid, ask);
    else buySell.setMark(depth.ltp);
    tradeController.onLtp(opts.getSymbol(), depth.ltp, opts.getExchange());
    if (domVisible) fixedDomLadder.setDepth(depth);
  }

  function refreshDepthSubscription(): void {
    depthUnsub?.();
    depthUnsub = undefined;
    const symbol = opts.getSymbol();
    const exchange = opts.getExchange();
    const params = new URLSearchParams({ symbol, exchange, session: chartSession() });
    const es = new EventSource(`${apiBase()}/api/stream/depth?${params.toString()}`);
    es.onmessage = (msg) => {
      try {
        const dto = JSON.parse(msg.data) as DepthDto;
        lastDepth = dtoToMarketDepth(dto, lastLtp);
        updateQuotes(lastDepth);
      } catch {
        // ignore
      }
    };
    es.onerror = () => {
      es.close();
    };
    depthUnsub = () => es.close();
  }

  refreshDepthSubscription();

  const armedListener = (): void => {
    if (!isChartTradingArmed()) {
      showChartTradingToast(chartRoot, '圖表下單已解除武裝', 'info');
    }
  };
  document.getElementById('chart-armed')?.addEventListener('change', armedListener);

  return {
    syncSnapshot(snapshot: TradingSnapshot) {
      const symbol = opts.getSymbol();
      const exchange = opts.getExchange();
      const scoped = filterSnapshotForSymbol(snapshot, symbol);
      tradeController.reconcile(
        toTradeTierOrders(scoped.orders, exchange, symbol),
        toTradeTierPositions(scoped.positions, exchange, symbol),
        { symbol, exchange },
      );
      const ltp = lastDepth?.ltp ?? lastLtp;
      if (ltp > 0) tradeController.onLtp(symbol, ltp, exchange);
      chart.trading.clear();
    },
    applyDepth(depth: MarketDepth | null) {
      lastDepth = depth;
      updateQuotes(depth);
    },
    refreshDepthSubscription() {
      refreshDepthSubscription();
    },
    destroy() {
      depthUnsub?.();
      unsubClick();
      unsubDrag();
      chart.removePrimitive(buySell);
      fixedDomLadder.destroy();
      controls.remove();
      document.getElementById('chart-armed')?.removeEventListener('change', armedListener);
    },
  };
}