import { createWidget } from 'openalgo-charts/widget';
import 'openalgo-charts/indicators';
import { OrderEngine } from 'openalgo-charts/trade';
import type { TradingOrder, TradingPosition, TradingSyncPayload } from 'openalgo-charts';
import { OwlTraderDataFeed } from './owlTraderDataFeed';
import { OwlTraderOrderFeed } from './owlTraderOrderFeed';
import type { ChartOrderRow, ChartPositionRow, TradingSnapshot } from './tradingSnapshot';

function apiBase(): string {
  const fromWindow = (globalThis as { __OWL_CHART_API__?: string }).__OWL_CHART_API__;
  if (fromWindow) return fromWindow.replace(/\/$/, '');
  const params = new URLSearchParams(globalThis.location.search);
  return (params.get('api') ?? 'http://127.0.0.1:8765').replace(/\/$/, '');
}

function accountId(): string | undefined {
  return (globalThis as { __OWL_CHART_ACCOUNT__?: string }).__OWL_CHART_ACCOUNT__;
}

async function loadConfig(): Promise<{ tickSize: number; symbol: string; exchange: string }> {
  try {
    const cfg = await fetch(`${apiBase()}/api/config`).then((r) => r.json());
    return {
      tickSize: typeof cfg.tickSize === 'number' ? cfg.tickSize : 1,
      symbol: cfg.defaultSymbol ?? 'TX',
      exchange: cfg.defaultExchange ?? 'TAIFEX',
    };
  } catch {
    return { tickSize: 1, symbol: 'TX', exchange: 'TAIFEX' };
  }
}

async function fetchSnapshot(): Promise<TradingSnapshot | null> {
  const account = accountId();
  if (!account) return null;
  const params = new URLSearchParams({ accountId: account });
  const response = await fetch(`${apiBase()}/api/trading/snapshot?${params.toString()}`);
  if (!response.ok) return null;
  return (await response.json()) as TradingSnapshot;
}

function mapSnapshot(snapshot: TradingSnapshot): TradingSyncPayload {
  const orders: TradingOrder[] = snapshot.orders.map((o: ChartOrderRow) => ({
    id: o.id,
    type: o.type === 'LIMIT' || o.type === 'MARKET' ? 'limit' : 'stop',
    side: o.side === 'BUY' ? 'buy' : 'sell',
    price: o.price ?? 0,
    size: o.qty,
    draggable: false,
    readOnly: true,
  }));
  const positions: TradingPosition[] = snapshot.positions
    .filter((p: ChartPositionRow) => p.side !== 'FLAT' && p.qty > 0)
    .map((p: ChartPositionRow, index: number) => ({
      id: `${p.symbol}-${index}`,
      side: p.side === 'LONG' ? 'long' : 'short',
      entryPrice: p.avgPrice,
      size: p.qty,
      pnlText: p.unrealizedPnl !== undefined ? String(p.unrealizedPnl) : undefined,
    }));
  return { orders, positions };
}

async function bootstrap(): Promise<void> {
  const container = document.getElementById('terminal');
  if (!container) throw new Error('Chart container #terminal not found');

  const cfg = await loadConfig();
  const feed = new OwlTraderDataFeed();
  const orderFeed = new OwlTraderOrderFeed();

  const armed = (globalThis as { __OWL_CHART_ARMED__?: boolean }).__OWL_CHART_ARMED__ === true;
  const mode =
    (globalThis as { __OWL_CHART_TRADE_MODE__?: 'live' | 'analyzer' }).__OWL_CHART_TRADE_MODE__ ?? 'analyzer';

  const engine = new OrderEngine({
    feed: orderFeed,
    mode,
    armed,
    constraints: { tickSize: cfg.tickSize },
    gate: async () => {
      if (armed) return true;
      return globalThis.confirm('Place this order? (Chart trading gate)');
    },
    features: {
      modify: () => false,
      bracket: () => false,
    },
  });

  const widget = createWidget(container, {
    feed,
    symbol: cfg.symbol,
    exchange: cfg.exchange,
    interval: '1m',
    theme: 'dark',
    persist: 'owltrader',
    branding: false,
    onOrder: (request) => {
      const qty = 1;
      if (request.type === 'MARKET') {
        void engine.placeMarket(cfg.symbol, request.side, qty, { exchange: cfg.exchange, product: 'NRML' });
        return;
      }

      if (request.type === 'LIMIT' && request.price !== null) {
        void engine.placeOrder({
          symbol: cfg.symbol,
          exchange: cfg.exchange,
          side: request.side,
          type: 'LIMIT',
          qty,
          price: request.price,
          product: 'NRML',
        });
      }
    },
  });

  await widget.ready;

  const chart = widget.chart;

  chart.on('trading:order_cancel', (payload) => {
    const id = (payload as { id?: string }).id;
    if (id) void orderFeed.cancel(id);
  });

  const syncTrading = async () => {
    const snapshot = await fetchSnapshot();
    if (!snapshot) return;
    chart.trading.syncState(mapSnapshot(snapshot));
  };

  syncTrading();
  const syncTimer = globalThis.setInterval(syncTrading, 1000);

  globalThis.addEventListener('beforeunload', () => {
    globalThis.clearInterval(syncTimer);
    widget.destroy();
  });
}

void bootstrap();