import { describe, expect, it } from 'vitest';
import {
  alignTradePoints,
  formatBacktestRanAtTaipei,
  normalizeTradeKind,
  snapToBarOpen,
  tradePointsToMarkers,
} from './chartStrategyMarkers';
import type { TradePointDto } from './strategyListPanel';

const barOpen = 1_735_689_600;

describe('chartStrategyMarkers', () => {
  it('normalizes enum integers and strings', () => {
    expect(normalizeTradeKind('longEntry')).toBe('longentry');
    expect(normalizeTradeKind(2)).toBe('longexit');
    expect(normalizeTradeKind({})).toBe('');
  });

  it('snaps mid-bar fill timestamps to the bar open', () => {
    expect(snapToBarOpen(barOpen + 10, 60)).toBe(barOpen);
    expect(snapToBarOpen(barOpen + 37, 60)).toBe(barOpen);
  });

  it('sorts markers after alignment', () => {
    const points: TradePointDto[] = [
      {
        kind: 'shortExit',
        timeUtcSeconds: barOpen + 37,
        price: 100,
        quantity: 1,
        label: '平空',
        source: 'backtest',
      },
      {
        kind: 'longEntry',
        timeUtcSeconds: barOpen + 10,
        price: 99,
        quantity: 1,
        label: '多',
        source: 'backtest',
      },
    ];
    const aligned = alignTradePoints(points, '1m');
    expect(aligned[0]?.timeUtcSeconds).toBe(barOpen);
    expect(aligned[1]?.timeUtcSeconds).toBe(barOpen);
    expect(tradePointsToMarkers(aligned, '1m')).toHaveLength(2);
  });

  it('formats last backtest time in Asia/Taipei', () => {
    const formatted = formatBacktestRanAtTaipei('2026-12-24T15:16:27.4708264+00:00');
    expect(formatted).toContain('UTC+8');
    expect(formatted).toMatch(/2026\/12\/24 23:16:27/);
  });
});