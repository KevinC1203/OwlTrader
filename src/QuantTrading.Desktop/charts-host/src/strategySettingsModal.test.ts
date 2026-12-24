import { describe, expect, it } from 'vitest';
import { buildParameterFields, serializeStrategyEntryForApi } from './strategySettingsModal';
import { defaultChartStrategyEntry } from './strategyListPanel';

describe('strategySettingsModal', () => {
  it('renders dynamic parameter defaults', () => {
    const fields = buildParameterFields(
      {
        id: 'sma-cross',
        displayName: 'SMA',
        description: '',
        parameters: [
          { name: 'FastLength', displayName: 'Fast', kind: 'Int32', defaultValue: '12' },
        ],
      },
      {},
    );
    expect(fields.FastLength).toBe('12');
  });

  it('serializes entry payload for API', () => {
    const entry = defaultChartStrategyEntry('TX');
    entry.strategyParameters.SlowLength = '20';
    const json = serializeStrategyEntryForApi(entry);
    expect(json.strategyParameters.SlowLength).toBe('20');
    expect(json.referenceSeries).toEqual([]);
  });
});