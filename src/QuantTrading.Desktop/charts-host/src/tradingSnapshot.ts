/** Shape accepted by chart trading panels — mirrors OwlTrader loopback API. */
export interface TradingSnapshot {
  orders: readonly ChartOrderRow[];
  positions: readonly ChartPositionRow[];
  fills: readonly ChartFillRow[];
  syncWarning?: string | null;
}

export interface ChartOrderRow {
  id: string;
  clientToken?: string;
  symbol: string;
  exchange: string;
  side: 'BUY' | 'SELL';
  type: 'MARKET' | 'LIMIT' | 'SL' | 'SL-M';
  status: string;
  qty: number;
  price?: number;
}

export interface ChartFillRow {
  id: string;
  orderId: string;
  symbol: string;
  exchange: string;
  side: 'BUY' | 'SELL';
  qty: number;
  price?: number;
  status: string;
  updatedAtUtcNs: number;
}

export interface ChartPositionRow {
  symbol: string;
  exchange: string;
  side: 'LONG' | 'SHORT' | 'FLAT';
  qty: number;
  avgPrice: number;
  unrealizedPnl?: number;
}

export function emptyTradingSnapshot(): TradingSnapshot {
  return { orders: [], positions: [], fills: [], syncWarning: null };
}