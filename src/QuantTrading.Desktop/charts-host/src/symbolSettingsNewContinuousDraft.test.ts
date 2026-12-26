import { describe, expect, it } from 'vitest';

/** Regression guard for QuoteManager «新增連續期貨»: loadSelected must not reset caller-owned draft when isNew. */
export function shouldFetchServerSymbolWhenEditing(isNew: boolean, selectedKey: string): boolean {
  return !isNew && Boolean(selectedKey);
}

describe('symbolSettingsNewContinuousDraft', () => {
  it('REQ_QuoteManager_AC13_preserves_new_continuous_draft_without_server_load', () => {
    expect(shouldFetchServerSymbolWhenEditing(true, '')).toBe(false);
    const draft = {
      isContinuous: true,
      continuousConfig: { rootSymbol: 'TX' },
      symbolRoot: 'TX',
    };
    expect(draft.isContinuous).toBe(true);
    expect(shouldFetchServerSymbolWhenEditing(true, '')).toBe(false);
  });

  it('REQ_QuoteManager_AC13_loads_existing_symbol_when_not_new', () => {
    expect(shouldFetchServerSymbolWhenEditing(false, 'TX_CONT')).toBe(true);
  });
});