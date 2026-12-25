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

export type TradingCommandResult = {
  accepted: boolean;
  orderId?: string;
  errorCode?: string;
  message?: string;
};

function assertAccepted(result: TradingCommandResult, fallback: string): void {
  if (result.accepted) return;
  const message = result.message ?? result.errorCode ?? fallback;
  throw Object.assign(new Error(message), { rejected: true });
}

async function postJson<T>(path: string, body: unknown): Promise<T> {
  const response = await fetch(`${apiBase()}${path}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify(body),
  });
  const text = await response.text();
  let payload: unknown;
  try {
    payload = text ? JSON.parse(text) : {};
  } catch {
    payload = { message: text };
  }
  if (!response.ok) {
    const message =
      typeof payload === 'object' && payload !== null && 'detail' in payload
        ? String((payload as { detail?: string }).detail ?? text)
        : text || `HTTP ${response.status}`;
    throw Object.assign(new Error(message), { rejected: true });
  }
  return payload as T;
}

export class OwlTraderOrderFeed implements OrderFeed {
  readonly capabilities = {
    orderTypes: (): ReadonlySet<string> => new Set(['MARKET', 'LIMIT', 'RANGE_MARKET']),
  } as const;

  async place(
    req: PlaceRequest & {
      mode: TradeMode;
      sessionOverride?: string;
      futOptOrderType?: string;
      stockLotKind?: string;
    },
  ): Promise<{ orderId: string }> {
    const normalizedType =
      req.type === 'RANGE_MARKET' || (req as { type: string }).type === 'RANGE' ? 'RANGE_MARKET' : req.type;
    if (normalizedType !== 'MARKET' && normalizedType !== 'LIMIT' && normalizedType !== 'RANGE_MARKET') {
      const err = Object.assign(new Error('Only MARKET, LIMIT, and RANGE_MARKET orders are supported.'), {
        rejected: true,
      });
      throw err;
    }
    const result = await postJson<TradingCommandResult>('/api/trading/place', {
      symbol: req.symbol,
      exchange: req.exchange,
      side: req.side,
      type: normalizedType,
      qty: req.qty,
      price: req.price,
      clientToken: req.clientToken,
      product: req.product,
      mode: req.mode,
      account: req.account ?? accountId(),
      timeInForce: mapDuration(req.duration),
      sessionOverride: req.sessionOverride,
      futOptOrderType: req.futOptOrderType,
      stockLotKind: req.stockLotKind,
    });
    assertAccepted(result, '委託遭拒絕');
    if (!result.orderId) {
      throw Object.assign(new Error('委託已送出但缺少 orderId'), { rejected: true });
    }
    return { orderId: result.orderId };
  }

  async modify(
    orderId: string,
    patch: { price?: number; quantity?: number },
  ): Promise<void> {
    const result = await postJson<TradingCommandResult>(
      `/api/orders/${encodeURIComponent(orderId)}/modify`,
      {
        price: patch.price,
        quantity: patch.quantity,
        account: accountId(),
      },
    );
    assertAccepted(result, '改單遭拒絕');
  }

  async cancel(orderId: string): Promise<void> {
    const result = await postJson<TradingCommandResult>('/api/trading/cancel', {
      orderId,
      account: accountId(),
    });
    assertAccepted(result, '刪單遭拒絕');
  }
}