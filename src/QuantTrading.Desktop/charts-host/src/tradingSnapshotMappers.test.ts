import { describe, expect, it } from 'vitest';
import {
  filterSnapshotForSymbol,
  isModifiableChartOrder,
  symbolBelongsToChart,
  toTradeTierOrders,
  toTradeTierPositions,
} from './tradingSnapshotMappers';
import type { TradingSnapshot } from './tradingSnapshot';

describe('tradingSnapshotMappers', () => {
  const snapshot: TradingSnapshot = {
    orders: [
      {
        id: 'a',
        symbol: 'TX-202703',
        exchange: 'TAIFEX',
        side: 'BUY',
        type: 'LIMIT',
        status: 'ACCEPTED',
        qty: 2,
        price: 21000,
      },
      {
        id: 'b',
        symbol: 'MTX-202701',
        exchange: 'TAIFEX',
        side: 'SELL',
        type: 'LIMIT',
        status: 'WORKING',
        qty: 1,
        price: 18000,
      },
    ],
    positions: [
      { symbol: 'TX-202703', exchange: 'TAIFEX', side: 'LONG', qty: 1, avgPrice: 20990 },
      { symbol: 'MXFA7', exchange: 'TAIFEX', side: 'SHORT', qty: 2, avgPrice: 18100 },
    ],
    fills: [],
    symbolScope: {
      chartSymbol: 'TX',
      aliases: ['TX', 'TX-202703', 'TXFA7', 'TXF'],
      executableSymbol: 'TX-202703',
    },
  };

  it('REQ_SymbolParity_AC11_filters snapshot to active chart symbol with aliases', () => {
    const scoped = filterSnapshotForSymbol(snapshot, 'TX');
    expect(scoped.orders).toHaveLength(1);
    expect(scoped.orders[0].id).toBe('a');
    expect(scoped.positions).toHaveLength(1);
    expect(scoped.positions[0].symbol).toBe('TX-202703');
  });

  it('REQ_SymbolParity_AC12_does not cross-match MTX vs TX', () => {
    expect(symbolBelongsToChart('MTX-202701', 'TX', snapshot.symbolScope)).toBe(false);
    expect(symbolBelongsToChart('MTX-202701', 'MTX')).toBe(true);
    expect(symbolBelongsToChart('MXFA7', 'MTX')).toBe(true);
  });

  it('marks accepted limit orders modifiable', () => {
    expect(isModifiableChartOrder(snapshot.orders[0])).toBe(true);
  });

  it('REQ_SymbolParity_AC13_maps reconcile symbols to chart symbol while keeping execution ids', () => {
    const scoped = filterSnapshotForSymbol(snapshot, 'MTX');
    const orders = toTradeTierOrders(scoped.orders, 'TAIFEX', 'MTX');
    const positions = toTradeTierPositions(scoped.positions, 'TAIFEX', 'MTX');
    expect(orders).toHaveLength(1);
    expect(orders[0].symbol).toBe('MTX');
    expect((orders[0] as { executionSymbol?: string }).executionSymbol).toBe('MTX-202701');
    expect(positions).toHaveLength(1);
    expect(positions[0].symbol).toBe('MTX');
    expect((positions[0] as { executionSymbol?: string }).executionSymbol).toBe('MXFA7');
  });
});