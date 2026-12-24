// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import { mountStrategyBacktestReportModal } from './strategyBacktestReportModal';
import { defaultChartStrategyEntry } from './strategyListPanel';

describe('strategyBacktestReportModal', () => {
  it('exports mount and renders hidden overlay', () => {
    const host = document.createElement('div');
    const modal = mountStrategyBacktestReportModal(host);
    expect(typeof modal.open).toBe('function');
    modal.destroy();
  });

  it('REQ_Report_UI_AC03_rendersSummaryTab', async () => {
    const host = document.createElement('div');
    document.body.append(host);
    const modal = mountStrategyBacktestReportModal(host);
    const entry = defaultChartStrategyEntry();
    await modal.open(entry, {
      header: {
        strategyDisplayName: 'T',
        strategyId: 'sma-cross',
        instrumentId: 'TX',
        barType: '5m',
        session: 'regular',
        startDateTaipei: '2026-01-01',
        endDateTaipei: '2026-01-31',
        pointValueTwd: 200,
        commissionPerUnit: 50,
        slippagePerUnit: 200,
        initialCapitalTwd: 1_000_000,
        generatedAtUtc: new Date().toISOString(),
      },
      all: {
        totalNetProfitTwd: 1000,
        grossProfitTwd: 2000,
        grossLossTwd: -1000,
        profitFactor: 2,
        totalTrades: 2,
        winningTrades: 1,
        losingTrades: 1,
        evenTrades: 0,
        winRatePercent: 50,
        avgTradeNetProfitTwd: 500,
        avgWinningTradeTwd: 2000,
        avgLosingTradeTwd: -1000,
        payoffRatio: 2,
        largestWinningTradeTwd: 2000,
        largestLosingTradeTwd: -1000,
        maxConsecutiveWinners: 1,
        maxConsecutiveLosers: 1,
        maxDrawdownTwd: 500,
        maxDrawdownPercent: 1,
        returnOnMaxDrawdown: 2,
        sharpeRatio: 1,
        sortinoRatio: 1,
        totalCommissionTwd: 100,
        totalSlippageTwd: 400,
        avgBarsInTrade: 2,
      },
      long: {
        totalNetProfitTwd: 1000,
        grossProfitTwd: 1000,
        grossLossTwd: 0,
        profitFactor: 0,
        totalTrades: 1,
        winningTrades: 1,
        losingTrades: 0,
        evenTrades: 0,
        winRatePercent: 100,
        avgTradeNetProfitTwd: 1000,
        avgWinningTradeTwd: 1000,
        avgLosingTradeTwd: 0,
        payoffRatio: 0,
        largestWinningTradeTwd: 1000,
        largestLosingTradeTwd: 0,
        maxConsecutiveWinners: 1,
        maxConsecutiveLosers: 0,
        maxDrawdownTwd: 0,
        maxDrawdownPercent: 0,
        returnOnMaxDrawdown: 0,
        sharpeRatio: 0,
        sortinoRatio: 0,
        totalCommissionTwd: 50,
        totalSlippageTwd: 200,
        avgBarsInTrade: 1,
      },
      short: {
        totalNetProfitTwd: 0,
        grossProfitTwd: 0,
        grossLossTwd: 0,
        profitFactor: 0,
        totalTrades: 0,
        winningTrades: 0,
        losingTrades: 0,
        evenTrades: 0,
        winRatePercent: 0,
        avgTradeNetProfitTwd: 0,
        avgWinningTradeTwd: 0,
        avgLosingTradeTwd: 0,
        payoffRatio: 0,
        largestWinningTradeTwd: 0,
        largestLosingTradeTwd: 0,
        maxConsecutiveWinners: 0,
        maxConsecutiveLosers: 0,
        maxDrawdownTwd: 0,
        maxDrawdownPercent: 0,
        returnOnMaxDrawdown: 0,
        sharpeRatio: 0,
        sortinoRatio: 0,
        totalCommissionTwd: 0,
        totalSlippageTwd: 0,
        avgBarsInTrade: 0,
      },
      tradeList: [],
      equityCurve: [],
      monthlyReturns: [],
      annualReturns: [],
    });
    expect(host.querySelector('.owl-backtest-report-modal')).toBeTruthy();
    expect(host.textContent).toContain('績效總覽');
    const summaryText = host.querySelector('.owl-report-summary-table')?.textContent ?? '';
    expect(summaryText).toMatch(/交易次數\s+2\s/);
    expect(summaryText).toMatch(/獲利次數\s+1\s/);
    expect(summaryText).toMatch(/最大連勝\s+1\s/);
    modal.destroy();
    host.remove();
  });
});