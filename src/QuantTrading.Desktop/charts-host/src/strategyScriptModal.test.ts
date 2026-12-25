import { describe, expect, it } from 'vitest';
import {
  STRATEGY_SCRIPT_TEMPLATES,
  TEMPLATE_EMA_CROSS_MINIMAL,
  suggestUniqueScriptFileName,
} from './strategyScriptModal';

describe('strategyScriptModal', () => {
  it('EMA template does not exit immediately after entry', () => {
    expect(TEMPLATE_EMA_CROSS_MINIMAL).not.toContain('ExitAll()');
    expect(TEMPLATE_EMA_CROSS_MINIMAL).toContain('ExitShort()');
  });

  it('suggestUniqueScriptFileName avoids overwriting existing scripts', () => {
    expect(suggestUniqueScriptFileName('EmaCrossStrategy.cs', ['Other.cs'])).toBe('EmaCrossStrategy.cs');
    expect(suggestUniqueScriptFileName('EmaCrossStrategy.cs', ['EmaCrossStrategy.cs'])).toBe('EmaCrossStrategy2.cs');
  });

  it('ships two script templates with suggested file names', () => {
    expect(STRATEGY_SCRIPT_TEMPLATES).toHaveLength(2);
    expect(STRATEGY_SCRIPT_TEMPLATES[0]?.suggestedFileName).toBe('EmaCrossStrategy.cs');
  });
});