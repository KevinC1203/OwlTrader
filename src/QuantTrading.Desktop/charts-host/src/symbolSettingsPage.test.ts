import { describe, expect, it } from 'vitest';
import { renderSymbolSettingsPage } from './symbolSettingsPage';

describe('symbolSettingsPage', () => {
  it('exports renderSymbolSettingsPage', () => {
    expect(typeof renderSymbolSettingsPage).toBe('function');
  });
});