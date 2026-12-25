import type { TradingOrder, TradingPosition, TradingSyncPayload } from 'openalgo-charts';
import type { Order, OrderStatus, Position } from 'openalgo-charts/trade';
import type { ChartOrderRow, ChartPositionRow, TradingSnapshot } from './tradingSnapshot';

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

export function filterSnapshotForSymbol(snapshot: TradingSnapshot, symbol: string): TradingSnapshot {
  const sym = symbol.trim();
  return {
    ...snapshot,
    orders: snapshot.orders.filter((o) => o.symbol === sym),
    positions: snapshot.positions.filter((p) => p.symbol === sym),
    fills: snapshot.fills.filter((f) => f.symbol === sym),
  };
}

export function toTradeTierOrders(rows: readonly ChartOrderRow[], exchange: string): Order[] {
  return rows
    .filter(isWorkingChartOrder)
    .map((o) => {
      const type = mapOrderType(o.type);
      const filled = Math.max(0, (o.afterLot ?? o.qty) - (o.remainingLot ?? o.qty));
      return {
        id: o.id,
        symbol: o.symbol,
        exchange,
        side: o.side,
        type,
        qty: o.afterLot ?? o.qty,
        filledQty: o.filledLot ?? filled,
        price: o.price ?? 0,
        status: mapOrderStatus(o.status),
      } satisfies Order;
    });
}

export function toTradeTierPositions(rows: readonly ChartPositionRow[], exchange: string): Position[] {
  return rows
    .filter((p) => p.side !== 'FLAT' && p.qty > 0)
    .map((p) => ({
      symbol: p.symbol,
      exchange,
      netQty: p.side === 'LONG' ? p.qty : -p.qty,
      avgPrice: p.avgPrice,
    }));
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