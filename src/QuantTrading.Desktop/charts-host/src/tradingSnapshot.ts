/** Shape accepted by chart.trading.syncState — mirrors OwlTrader loopback API. */
export interface TradingSnapshot {
  orders: readonly ChartOrderRow[];
  positions: readonly ChartPositionRow[];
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

export interface ChartPositionRow {
  symbol: string;
  exchange: string;
  side: 'LONG' | 'SHORT' | 'FLAT';
  qty: number;
  avgPrice: number;
  unrealizedPnl?: number;
}