import type { TradingOrder, TradingPosition, TradingSyncPayload } from 'openalgo-charts';
import type { Order, OrderStatus, Position } from 'openalgo-charts/trade';
import type { ChartOrderRow, ChartPositionRow, ChartSymbolScope, TradingSnapshot } from './tradingSnapshot';

function mapOrderStatus(status: string): OrderStatus {
  const u = status.toUpperCase();
  if (u.includes('PARTIAL')) return 'partial';
  if (u.includes('FILL')) return 'filled';
  if (u.includes('CANCEL')) return 'cancelled';
  if (u.includes('REJECT')) return 'rejected';
  if (u.includes('PENDING')) return 'pending';
  return 'working';
}

function isWorkingChartOrder(row: ChartOrderRow): boolean {
  const status = row.status.toUpperCase();
  return (
    status.includes('ACCEPT')
    || status.includes('PARTIAL')
    || status === 'WORKING'
    || status.includes('PENDING')
  );
}

function mapOrderType(type: string): 'MARKET' | 'LIMIT' | 'SL' | 'SL-M' {
  const u = type.toUpperCase();
  if (u === 'MARKET' || u === 'RANGE_MARKET') return 'MARKET';
  if (u === 'SL' || u === 'STOP') return 'SL';
  if (u === 'SL-M' || u === 'STOP_MARKET') return 'SL-M';
  return 'LIMIT';
}

function normalizeProductRoot(symbol: string): string {
  const s = symbol.trim().toUpperCase();
  if (s === 'TXF1' || s === 'TXF' || s === 'TX') return 'TX';
  if (s === 'MXF1' || s === 'MXF' || s === 'MTX') return 'MTX';
  if (s === 'TMF1' || s === 'TMF') return 'TMF';
  if (/^\d+$/.test(s)) return s;
  const dash = s.indexOf('-');
  if (dash > 0) return normalizeProductRoot(s.slice(0, dash));
  if (s.length > 3 && /[A-L]\d$/.test(s)) return normalizeProductRoot(s.slice(0, -2));
  return s;
}

function isBrokerMonthContract(code: string): boolean {
  if (code.length < 4) return false;
  const c = code[code.length - 2];
  return c >= 'A' && c <= 'L' && /\d/.test(code[code.length - 1] ?? '');
}

export function symbolBelongsToChart(
  instrumentSymbol: string,
  chartSymbol: string,
  scope?: ChartSymbolScope | null,
): boolean {
  const sym = instrumentSymbol.trim();
  const chart = chartSymbol.trim();
  if (!sym || !chart) return false;
  if (sym.toUpperCase() === chart.toUpperCase()) return true;

  if (scope?.aliases?.some((a) => a.toUpperCase() === sym.toUpperCase())) {
    return true;
  }

  if (/^\d+$/.test(sym) && /^\d+$/.test(chart)) {
    return sym === chart;
  }

  const chartRoot = normalizeProductRoot(chart);
  const symRoot = normalizeProductRoot(sym);
  if (chartRoot !== symRoot) return false;

  return sym.includes('-') || isBrokerMonthContract(sym);
}

export function filterSnapshotForSymbol(snapshot: TradingSnapshot, symbol: string): TradingSnapshot {
  const sym = symbol.trim();
  const scope = snapshot.symbolScope?.chartSymbol.toUpperCase() === sym.toUpperCase()
    ? snapshot.symbolScope
    : null;
  return {
    ...snapshot,
    orders: snapshot.orders.filter((o) => symbolBelongsToChart(o.symbol, sym, scope)),
    positions: snapshot.positions.filter((p) => symbolBelongsToChart(p.symbol, sym, scope)),
    fills: snapshot.fills.filter((f) => symbolBelongsToChart(f.symbol, sym, scope)),
  };
}

export function toTradeTierOrders(
  rows: readonly ChartOrderRow[],
  exchange: string,
  chartSymbol?: string,
): Order[] {
  const displaySymbol = chartSymbol?.trim();
  return rows
    .filter(isWorkingChartOrder)
    .map((o) => {
      const type = mapOrderType(o.type);
      const filled = Math.max(0, (o.afterLot ?? o.qty) - (o.remainingLot ?? o.qty));
      return {
        id: o.id,
        symbol: displaySymbol && displaySymbol.length > 0 ? displaySymbol : o.symbol,
        exchange,
        side: o.side,
        type,
        qty: o.afterLot ?? o.qty,
        filledQty: o.filledLot ?? filled,
        price: o.price ?? 0,
        status: mapOrderStatus(o.status),
        executionSymbol: o.symbol,
      } satisfies Order & { executionSymbol?: string };
    });
}

export function toTradeTierPositions(
  rows: readonly ChartPositionRow[],
  exchange: string,
  chartSymbol?: string,
): Position[] {
  const displaySymbol = chartSymbol?.trim();
  return rows
    .filter((p) => p.side !== 'FLAT' && p.qty > 0)
    .map((p) => ({
      symbol: displaySymbol && displaySymbol.length > 0 ? displaySymbol : p.symbol,
      exchange,
      netQty: p.side === 'LONG' ? p.qty : -p.qty,
      avgPrice: p.avgPrice,
      executionSymbol: p.symbol,
    } satisfies Position & { executionSymbol?: string }));
}

export function toTradingLayerSync(
  snapshot: TradingSnapshot,
  symbol: string,
  exchange: string,
): TradingSyncPayload {
  const scoped = filterSnapshotForSymbol(snapshot, symbol);
  const orders: TradingOrder[] = scoped.orders
    .filter(isWorkingChartOrder)
    .map((o) => ({
      id: o.id,
      type: o.type === 'LIMIT' || o.type === 'MARKET' ? 'limit' : 'stop',
      side: o.side === 'BUY' ? 'buy' : 'sell',
      price: o.price ?? 0,
      size: o.remainingLot ?? o.qty,
      draggable: isModifiableChartOrder(o),
      readOnly: !isModifiableChartOrder(o),
    }));

  const positions: TradingPosition[] = scoped.positions
    .filter((p) => p.side !== 'FLAT' && p.qty > 0)
    .map((p, index) => ({
      id: `${p.symbol}-${index}`,
      side: p.side === 'LONG' ? 'long' : 'short',
      entryPrice: p.avgPrice,
      size: p.qty,
      pnlText: p.unrealizedPnl !== undefined ? String(p.unrealizedPnl) : undefined,
      readOnly: false,
    }));

  return { orders, positions };
}

export function isModifiableChartOrder(row: ChartOrderRow): boolean {
  if (mapOrderType(row.type) !== 'LIMIT') return false;
  const status = row.status.toUpperCase();
  return status.includes('ACCEPT') || status.includes('PARTIAL') || status === 'WORKING';
}