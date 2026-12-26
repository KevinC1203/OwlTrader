import { describe, expect, it } from 'vitest';
import {
  compareQmRows,
  computeQmNavCounts,
  dataSourceBadgeLabel,
  filterAndSortQmRows,
  matchesQmCategory,
  matchesQmFind,
  renderQmToolbar,
  symbolCategoryLabel,
} from './symbolSettingsQuoteManagerLayout';
import type { SymbolDto } from './symbolSettingsPage';

describe('symbolSettingsQuoteManagerLayout', () => {
  const futures: SymbolDto = { symbol: 'TXFA7', assetClass: 'Futures', symbolRoot: 'TX', storageSourceId: 'fubon' };
  const cont: SymbolDto = { symbol: 'TX_CONT', isContinuous: true, symbolRoot: 'TX', storageSourceId: 'custom' };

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

  it('REQ_QmLayout_AC04_navCountsBySource', () => {
    const counts = computeQmNavCounts([futures, cont]);
    expect(counts.total).toBe(2);
    expect(counts.bySource.fubon).toBe(1);
    expect(counts.bySource.custom).toBe(1);
    expect(counts.bySourceCategory.fubon?.futures).toBe(1);
    expect(counts.bySourceCategory.custom?.continuous).toBe(1);
  });

  it('REQ_QmLayout_AC05_toolbarZonesAndButtonIds', () => {
    const html = renderQmToolbar(true);
    expect(html).toContain('id="qm-btn-add-symbol"');
    expect(html).toContain('id="qm-btn-import-data"');
    expect(html).toContain('id="qm-btn-export-data"');
    expect(html).toContain('id="qm-btn-tools"');
    expect(html).toContain('id="qm-btn-import-list"');
    expect(html).not.toContain('id="qm-btn-import"');
    expect(dataSourceBadgeLabel('fubon')).toBe('富邦 API');
  });
});