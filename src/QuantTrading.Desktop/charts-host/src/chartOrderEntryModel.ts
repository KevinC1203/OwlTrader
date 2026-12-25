import { darkTheme } from 'openalgo-charts';

/** Matches on-chart `BuySellButtons` default colors (`ChartTheme.buy` / `sell`, dark theme). */
export const CHART_BUY_SELL_COLORS = {
  buy: darkTheme.buy,
  sell: darkTheme.sell,
} as const;

export type ChartOrderEntrySide = 'BUY' | 'SELL';
export type ChartOrderEntryType = 'LIMIT' | 'MARKET' | 'RANGE_MARKET';
export type ChartOrderEntryTif = 'DAY' | 'IOC' | 'FOK';

export type ChartOrderEntryForm = {
  symbol: string;
  exchange: string;
  accountId?: string;
  side: ChartOrderEntrySide;
  type: ChartOrderEntryType;
  timeInForce: ChartOrderEntryTif;
  sessionOverride: string;
  futOptOrderType: string;
  stockLotKind?: string;
  qty: number;
  price?: number;
};

export type ChartPlaceOrderHttpBody = {
  symbol: string;
  exchange: string;
  side: ChartOrderEntrySide;
  type: ChartOrderEntryType;
  qty: number;
  price?: number;
  clientToken?: string;
  product: string;
  mode: string;
  account?: string;
  timeInForce: ChartOrderEntryTif;
  sessionOverride: string;
  futOptOrderType: string;
  stockLotKind?: string;
};

export function marketStyleOrderType(type: ChartOrderEntryType): boolean {
  return type === 'MARKET' || type === 'RANGE_MARKET';
}

/** Disable ROD for market / range-market; coerce selection away from ROD. */
export function normalizedTimeInForce(
  type: ChartOrderEntryType,
  timeInForce: ChartOrderEntryTif,
): ChartOrderEntryTif {
  if (marketStyleOrderType(type) && timeInForce === 'DAY') {
    return 'IOC';
  }
  return timeInForce;
}

export function buildChartPlaceOrderBody(form: ChartOrderEntryForm): ChartPlaceOrderHttpBody {
  const type = form.type;
  const timeInForce = normalizedTimeInForce(type, form.timeInForce);
  const isStock = /^\d+$/.test(form.symbol.trim());
  return {
    symbol: form.symbol,
    exchange: form.exchange,
    side: form.side,
    type,
    qty: form.qty,
    price: type === 'LIMIT' ? form.price : undefined,
    product: 'NRML',
    mode: 'analyzer',
    account: form.accountId,
    timeInForce,
    sessionOverride: form.sessionOverride,
    futOptOrderType: form.futOptOrderType,
    stockLotKind: isStock ? form.stockLotKind : undefined,
  };
}