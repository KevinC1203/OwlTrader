import type { OrderFeed, PlaceRequest, TradeMode } from 'openalgo-charts/trade';

function apiBase(): string {
  const fromWindow = (globalThis as { __OWL_CHART_API__?: string }).__OWL_CHART_API__;
  if (fromWindow) return fromWindow.replace(/\/$/, '');
  const params = new URLSearchParams(globalThis.location.search);
  return (params.get('api') ?? globalThis.location.origin).replace(/\/$/, '');
}

function accountId(): string | undefined {
  return (globalThis as { __OWL_CHART_ACCOUNT__?: string }).__OWL_CHART_ACCOUNT__;
}

function mapDuration(duration?: string): string {
  const raw = (duration ?? 'day').toLowerCase();
  if (raw === 'ioc') return 'IOC';
  if (raw === 'fok') return 'FOK';
  return 'DAY';
}

async function postJson<T>(path: string, body: unknown): Promise<T> {
  const response = await fetch(`${apiBase()}${path}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify(body),
  });
  if (!response.ok) {
    const text = await response.text();
    const err = Object.assign(new Error(text || `HTTP ${response.status}`), { rejected: true });
    throw err;
  }
  return (await response.json()) as T;
}

export class OwlTraderOrderFeed implements OrderFeed {
  readonly capabilities = {
    orderTypes: (): ReadonlySet<string> => new Set(['MARKET', 'LIMIT']),
  } as const;

  async place(req: PlaceRequest & { mode: TradeMode }): Promise<{ orderId: string }> {
    if (req.type !== 'MARKET' && req.type !== 'LIMIT') {
      const err = Object.assign(new Error('Only MARKET and LIMIT orders are supported.'), { rejected: true });
      throw err;
    }
    const result = await postJson<{ orderId: string }>('/api/trading/place', {
      symbol: req.symbol,
      exchange: req.exchange,
      side: req.side,
      type: req.type,
      qty: req.qty,
      price: req.price,
      clientToken: req.clientToken,
      product: req.product,
      mode: req.mode,
      account: req.account ?? accountId(),
      timeInForce: mapDuration(req.duration),
    });
    return result;
  }

  async modify(): Promise<void> {
    const err = Object.assign(new Error('Order modify is not enabled in OwlTrader MVP.'), { rejected: true });
    throw err;
  }

  async cancel(orderId: string): Promise<void> {
    await postJson('/api/trading/cancel', {
      orderId,
      account: accountId(),
    });
  }
}