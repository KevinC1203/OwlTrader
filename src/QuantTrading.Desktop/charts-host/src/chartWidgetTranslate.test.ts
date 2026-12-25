import { describe, expect, it } from 'vitest';
import { owlChartWidgetTranslator } from './chartWidgetTranslate';

describe('owlChartWidgetTranslator', () => {
  it('translates order context-menu keys', () => {
    const t = owlChartWidgetTranslator();
    expect(t('Buy market', 'Buy market', {})).toBe('買進市價');
    expect(t('Sell limit at {price}', 'Sell limit at {price}', { price: 41160 })).toBe(
      '賣出限價 41160',
    );
    expect(t('Unknown key', 'Fallback', {})).toBe('Fallback');
  });
});