import { describe, expect, it } from 'vitest';
import {
  CONTINUOUS_BACKFILL_SESSION_OPTIONS,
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
});