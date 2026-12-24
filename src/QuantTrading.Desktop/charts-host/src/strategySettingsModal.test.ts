import { describe, expect, it } from 'vitest';
import {
  buildParameterFields,
  findParamValue,
  serializeStrategyEntryForApi,
} from './strategySettingsModal';
import { defaultChartStrategyEntry } from './strategyListPanel';

describe('strategySettingsModal', () => {
  it('findParamValue is case-insensitive', () => {
    expect(findParamValue({ fastLength: '5', SlowLength: '15' }, 'FastLength')).toBe('5');
    expect(findParamValue({ FastLength: '7' }, 'fastlength')).toBe('7');
  });

  it('renders dynamic parameter defaults without overwriting saved keys', () => {
    const fields = buildParameterFields(
      {
        id: 'sma-cross',
        displayName: 'SMA',
        description: '',
        parameters: [
          { name: 'FastLength', displayName: 'Fast', kind: 'Int32', defaultValue: '10' },
          { name: 'SlowLength', displayName: 'Slow', kind: 'Int32', defaultValue: '30' },
        ],
      },
      { FastLength: '5', SlowLength: '15' },
    );
    expect(fields.FastLength).toBe('5');
    expect(fields.SlowLength).toBe('15');
  });

  it('preserves entry fields across tab panel model (snapshot)', () => {
    const entry = defaultChartStrategyEntry('TX');
    entry.startDateTaipei = '2026-01-01';
    entry.endDateTaipei = '2026-01-31';
    entry.continuousRolloverEnabled = true;
    entry.virtualPositionManagementEnabled = true;
    entry.strategyParameters = { FastLength: '5', SlowLength: '15' };

    const serialized = serializeStrategyEntryForApi(entry);
    expect(serialized.startDateTaipei).toBe('2026-01-01');
    expect(serialized.endDateTaipei).toBe('2026-01-31');
    expect(serialized.continuousRolloverEnabled).toBe(true);
    expect(serialized.virtualPositionManagementEnabled).toBe(true);
    expect(serialized.strategyParameters.FastLength).toBe('5');
  });
});