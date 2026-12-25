// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import {
  CATEGORY_LABELS,
  formatLogTimeTaipei,
  matchesClientFilters,
  renderLogRowHtml,
} from './runtimeLogPanel';
import type { RuntimeLogEntry, RuntimeLogViewState } from './runtimeLogTypes';

function entry(partial: Partial<RuntimeLogEntry> & Pick<RuntimeLogEntry, 'id'>): RuntimeLogEntry {
  return {
    timestampUtc: '2026-01-01T00:00:00.000Z',
    category: 'system',
    level: 'info',
    source: 'Host',
    message: 'hello',
    ...partial,
  };
}

describe('runtimeLogPanel', () => {
  it('formats Taipei time with fractional seconds', () => {
    const formatted = formatLogTimeTaipei('2026-01-01T16:00:00.123Z');
    expect(formatted).toMatch(/^\d{2}:\d{2}:\d{2}\.\d{3}$/);
  });

  it('matches category and level filters', () => {
    const state: RuntimeLogViewState = {
      category: 'api',
      level: 'warn',
      query: '',
      autoScroll: true,
    };
    expect(matchesClientFilters(entry({ id: 1, category: 'api', level: 'warn' }), state)).toBe(true);
    expect(matchesClientFilters(entry({ id: 2, category: 'system', level: 'warn' }), state)).toBe(false);
    expect(matchesClientFilters(entry({ id: 3, category: 'api', level: 'info' }), state)).toBe(false);
    expect(matchesClientFilters(entry({ id: 4, category: 'api', level: 'error' }), state)).toBe(true);
  });

  it('renders category badge labels in Traditional Chinese', () => {
    const html = renderLogRowHtml(
      entry({ id: 5, category: 'strategy', message: 'started' }),
      false,
    );
    expect(html).toContain(CATEGORY_LABELS.strategy);
    expect(html).toContain('started');
  });
});