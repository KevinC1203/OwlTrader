import { describe, expect, it } from 'vitest';
import {
  CONTRACT_MONTH_LETTERS,
  defaultNewContinuousConfig,
  encodeCustomFuturesSymbolCode,
  validateCustomFuturesSymbolRoot,
} from './symbolSettingsCustomFutures';
import type { SymbolDto } from './symbolSettingsPage';

describe('symbolSettingsCustomFutures', () => {
  it('REQ_CustomFutures_AC01_validateSymbolRoot_rejectsForbiddenCharacters', () => {
    expect(validateCustomFuturesSymbolRoot('TX').ok).toBe(true);
    expect(validateCustomFuturesSymbolRoot('TX_CONT').ok).toBe(false);
    expect(validateCustomFuturesSymbolRoot('A;B').ok).toBe(false);
  });

  it('REQ_CustomFutures_AC06_encodedSymbolCode_updatesWithRank', () => {
    const base: SymbolDto = {
      symbol: 'TX_CONT',
      exchange: 'TAIFEX',
      isContinuous: true,
      storageSourceId: 'custom',
      symbolRoot: 'TX',
      continuousConfig: {
        rootSymbol: 'TX',
        contractMonths: [3, 6, 9, 12],
        contractMonthLetters: ['H', 'M', 'U', 'Z'],
        rolloverMode: 'Time',
        tradingDaysPriorToExpiration: 2,
        contractRankNearest: 1,
        backAdjustmentMode: 'AbsoluteDifference',
      },
    };
    const line = encodeCustomFuturesSymbolCode(base);
    expect(line).toContain('root=TX');
    expect(line).toContain('adj=AbsoluteDifference');
    const updated: SymbolDto = {
      ...base,
      continuousConfig: { ...base.continuousConfig!, contractRankNearest: 2 },
    };
    expect(encodeCustomFuturesSymbolCode(updated)).not.toBe(line);
  });

  it('REQ_CustomFutures_AC09_contractMonthLetters_useStandardFThroughZ', () => {
    expect(CONTRACT_MONTH_LETTERS).toEqual(['F', 'G', 'H', 'J', 'K', 'M', 'N', 'Q', 'U', 'V', 'X', 'Z']);
  });

  it('REQ_CustomFutures_AC10_newContinuousDefaultsToTimeMode', () => {
    expect(defaultNewContinuousConfig().rolloverMode).toBe('Time');
  });
});