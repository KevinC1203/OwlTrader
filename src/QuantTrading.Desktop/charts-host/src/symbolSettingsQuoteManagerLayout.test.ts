import { describe, expect, it } from 'vitest';
import {
  compareQmRows,
  filterAndSortQmRows,
  matchesQmCategory,
  matchesQmFind,
  symbolCategoryLabel,
} from './symbolSettingsQuoteManagerLayout';
import type { SymbolDto } from './symbolSettingsPage';

describe('symbolSettingsQuoteManagerLayout', () => {
  const futures: SymbolDto = { symbol: 'TXFA7', assetClass: 'Futures', symbolRoot: 'TX' };
  const cont: SymbolDto = { symbol: 'TX_CONT', isContinuous: true, symbolRoot: 'TX' };

  it('REQ_QmLayout_AC01_categoryFilter', () => {
    expect(matchesQmCategory(cont, 'continuous')).toBe(true);
    expect(matchesQmCategory(futures, 'continuous')).toBe(false);
    expect(symbolCategoryLabel(cont)).toBe('連續期貨');
  });

  it('REQ_QmLayout_AC02_findColumn', () => {
    expect(matchesQmFind(futures, 'txfa', 'symbol')).toBe(true);
    expect(matchesQmFind(futures, 'mtx', 'symbol')).toBe(false);
    expect(matchesQmFind(futures, 'tx', 'root')).toBe(true);
  });

  it('REQ_QmLayout_AC03_sortBySymbol', () => {
    const rows = filterAndSortQmRows([cont, futures], {
      sourceFilter: '',
      categoryFilter: '',
      findQuery: '',
      findColumn: 'all',
      sortKey: 'symbol',
      sortDir: 'asc',
    });
    expect(rows.map((r) => r.symbol)).toEqual(['TX_CONT', 'TXFA7']);
    expect(compareQmRows(cont, futures, 'symbol', 'desc')).toBeGreaterThan(0);
  });
});