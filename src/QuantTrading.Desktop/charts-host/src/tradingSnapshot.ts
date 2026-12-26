/** Shape accepted by chart trading panels — mirrors OwlTrader loopback API. */
export interface TradingSnapshot {
  orders: readonly ChartOrderRow[];
  positions: readonly ChartPositionRow[];
  fills: readonly ChartFillRow[];
  syncWarning?: string | null;
  symbolScope?: ChartSymbolScope | null;
}

export interface ChartSymbolScope {
  chartSymbol: string;
  aliases: readonly string[];
  executableSymbol?: string | null;
}

export interface ChartOrderRow {
  id: string;
  clientToken?: string;
  symbol: string;
  exchange: string;
  side: 'BUY' | 'SELL';
  type: 'MARKET' | 'LIMIT' | 'SL' | 'SL-M' | string;
  status: string;
  qty: number;
  price?: number;
  orderNo?: string | null;
  marketTypeDisplay?: string | null;
  orderTypeDisplay?: string | null;
  priceConditionDisplay?: string | null;
  afterLot?: number | null;
  filledLot?: number | null;
  remainingLot?: number | null;
  lastTime?: string | null;
  errorMessage?: string | null;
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
  filledTimeDisplay?: string | null;
  marketTypeDisplay?: string | null;
  orderTypeDisplay?: string | null;
  filledAvgPrice?: number | null;
}

export interface ChartPositionRow {
  symbol: string;
  exchange: string;
  side: 'LONG' | 'SHORT' | 'FLAT';
  qty: number;
  avgPrice: number;
  unrealizedPnl?: number;
  origLots?: number | null;
  tradableLots?: number | null;
  marketPrice?: number | null;
  currency?: string | null;
  positionKindDisplay?: string | null;
  orderTypeDisplay?: string | null;
}

export function emptyTradingSnapshot(): TradingSnapshot {
  return { orders: [], positions: [], fills: [], syncWarning: null };
}