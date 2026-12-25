import { describe, expect, it } from 'vitest';
import {
  CONTINUOUS_BACKFILL_SESSION_OPTIONS,
  formatContinuousBackfillSummaryMessage,
  renderSymbolSettingsPage,
} from './symbolSettingsPage';

describe('symbolSettingsPage', () => {
  it('exports renderSymbolSettingsPage', () => {
    expect(typeof renderSymbolSettingsPage).toBe('function');
  });

  it('REQ_SymbolSettings_AC18_ContinuousDownload_IncludesBothSessionOption', () => {
    expect(CONTINUOUS_BACKFILL_SESSION_OPTIONS.map((o) => o.value)).toEqual([
      'both',
      'regular',
      'afterhours',
    ]);
    expect(CONTINUOUS_BACKFILL_SESSION_OPTIONS[0].label).toBe('全盤');
  });

  it('REQ_SymbolSettings_AC25_ContinuousDownload_SummaryDistinguishesContractsAndSegments', () => {
    const message = formatContinuousBackfillSummaryMessage({
      segmentsSucceeded: 4,
      segmentsRequested: 4,
      totalRowsWritten: 22538,
      segments: [
        { instrumentId: 'TXFL6', session: 'regular', succeeded: true },
        { instrumentId: 'TXFL6', session: 'afterhours', succeeded: true },
        { instrumentId: 'TXFA7', session: 'regular', succeeded: true },
        { instrumentId: 'TXFA7', session: 'afterhours', succeeded: true },
      ],
    });
    expect(message).toContain('2 個月份合約');
    expect(message).toContain('4/4 盤別區段');
    expect(message).not.toContain('4/4 月份合約');
  });
});