import { describe, expect, it } from 'vitest';
import { filterSnapshotForSymbol, isModifiableChartOrder, toTradeTierOrders } from './tradingSnapshotMappers';
import type { TradingSnapshot } from './tradingSnapshot';

describe('tradingSnapshotMappers', () => {
  const snapshot: TradingSnapshot = {
    orders: [
      {
        id: 'a',
        symbol: 'TX',
        exchange: 'TAIFEX',
        side: 'BUY',
        type: 'LIMIT',
        status: 'ACCEPTED',
        qty: 2,
        price: 21000,
      },
      {
        id: 'b',
        symbol: 'MTX',
        exchange: 'TAIFEX',
        side: 'SELL',
        type: 'LIMIT',
        status: 'WORKING',
        qty: 1,
        price: 18000,
      },
    ],
    positions: [
      { symbol: 'TX', exchange: 'TAIFEX', side: 'LONG', qty: 1, avgPrice: 20990 },
    ],
    fills: [],
  };

  it('filters snapshot to active chart symbol', () => {
    const scoped = filterSnapshotForSymbol(snapshot, 'TX');
    expect(scoped.orders).toHaveLength(1);
    expect(scoped.positions).toHaveLength(1);
  });

  it('marks accepted limit orders modifiable', () => {
    expect(isModifiableChartOrder(snapshot.orders[0])).toBe(true);
  });

  it('maps working orders for TradeController reconcile', () => {
    const orders = toTradeTierOrders(filterSnapshotForSymbol(snapshot, 'TX').orders, 'TAIFEX');
    expect(orders).toHaveLength(1);
    expect(orders[0].status).toBe('working');
    expect(orders[0].side).toBe('BUY');
  });
});