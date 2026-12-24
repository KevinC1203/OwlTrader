import { describe, expect, it } from 'vitest';
import {
  escapeCsvCell,
  optimizationMethodLabel,
  optimizationRowsToCsv,
  sortOptimizationRows,
  tradesToCsv,
  type OptimizationReportRow,
} from './strategyReportFormat';

describe('strategyReportFormat', () => {
  it('REQ_Report_UI_AC01_formatsCsvAndSortsOptimizationRows', () => {
    expect(escapeCsvCell('a,b')).toBe('"a,b"');
    const rows: OptimizationReportRow[] = [
      {
        rank: 2,
        parameters: { Fast: '10' },
        netProfit: 100,
        tradeCount: 5,
        winRate: 0.5,
        profitFactor: 1.2,
        maxDrawdown: 50,
        sharpeRatio: 0.8,
        returnOverMaxDrawdown: 2,
      },
      {
        rank: 1,
        parameters: { Fast: '5' },
        netProfit: 200,
        tradeCount: 8,
        winRate: 0.6,
        profitFactor: 1.5,
        maxDrawdown: 40,
        sharpeRatio: 1.1,
        returnOverMaxDrawdown: 3,
      },
    ];
    const sorted = sortOptimizationRows(rows, 'netProfit', 'desc');
    expect(sorted[0].rank).toBe(1);
    const csv = optimizationRowsToCsv(sorted);
    expect(csv.split('\n').length).toBe(3);
    expect(optimizationMethodLabel('exhaustive', false)).toBe('窮舉');
    expect(optimizationMethodLabel('genetic', false)).toBe('基因演算法');
    expect(optimizationMethodLabel('exhaustive', true)).toBe('Walk-Forward');
  });

  it('REQ_Report_UI_AC02_tradeListCsvHasHeader', () => {
    const csv = tradesToCsv([
      {
        tradeNumber: 1,
        direction: 'Long',
        entryTimeUtc: '2026-01-01T00:00:00.0000000Z',
        entryPrice: 10000,
        exitTimeUtc: '2026-01-02T00:00:00.0000000Z',
        exitPrice: 10010,
        quantity: 1,
        pointsPnL: 10,
        commissionTwd: 50,
        slippageTwd: 200,
        netProfitTwd: 1500,
        cumulativeNetProfitTwd: 1500,
        barsHeld: 3,
        entrySignal: 'open-long',
        exitSignal: 'exit-long',
      },
    ]);
    expect(csv.startsWith('交易編號,方向')).toBe(true);
    expect(csv).toContain('open-long');
  });
});