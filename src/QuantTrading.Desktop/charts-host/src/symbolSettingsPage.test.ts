import { describe, expect, it } from 'vitest';
import {
  CONTINUOUS_BACKFILL_SESSION_OPTIONS,
  SYMBOL_API_SEARCH_DISPLAY_LIMIT,
  formatBrokerSpecProvenance,
  formatContinuousBackfillSummaryMessage,
  mergeBrokerSpecIntoDraft,
  resolveQuoteManagerStorageCode,
  resolveQuoteManagerStorageSource,
  renderSymbolSettingsPage,
  shouldShowBrokerAutofillButton,
  sliceApiSearchMatchesForDisplay,
} from './symbolSettingsPage';

describe('symbolSettingsPage', () => {
  it('exports renderSymbolSettingsPage', () => {
    expect(typeof renderSymbolSettingsPage).toBe('function');
  });

  it('REQ_SymbolSettings_AC18_ContinuousDownload_IncludesBothSessionOption', () => {
    expect(CONTINUOUS_BACKFILL_SESSION_OPTIONS.map((o) => o.value)).toEqual([
      'both',
      'regular',
      'afterhours',
    ]);
    expect(CONTINUOUS_BACKFILL_SESSION_OPTIONS[0].label).toBe('全盤');
  });

  it('REQ_QuoteManager_AC11_ResolvesStorageSourceFromMapping', () => {
    const taifex = resolveQuoteManagerStorageSource(null, {
      dataSources: [{ priority: 1, sourceType: 'LocalTaifexRpt', symbolCode: 'MTX', enabled: true }],
    });
    expect(taifex.sourceId).toBe('taifex');
    const fubon = resolveQuoteManagerStorageSource(null, {
      dataSources: [{ priority: 2, sourceType: 'BrokerFubon', symbolCode: 'MXFA7', enabled: true }],
    });
    expect(fubon.sourceId).toBe('fubon');
    expect(
      resolveQuoteManagerStorageCode(
        { symbol: 'MTX', storageSourceId: 'fubon' },
        { dataSources: [{ priority: 1, sourceType: 'BrokerFubon', symbolCode: 'mxfa7', enabled: true }] },
      ),
    ).toBe('MTX');
    expect(
      resolveQuoteManagerStorageCode(
        { symbol: 'MTX' },
        { dataSources: [{ priority: 1, sourceType: 'BrokerFubon', symbolCode: 'mxfa7', enabled: true }] },
      ),
    ).toBe('MXFA7');
  });

  it('REQ_SymbolBrokerSpec_AC13_ShouldShowAutofillOnlyWhenSupported', () => {
    expect(shouldShowBrokerAutofillButton({ supported: true, connected: false })).toBe(true);
    expect(shouldShowBrokerAutofillButton({ supported: false })).toBe(false);
    expect(shouldShowBrokerAutofillButton(null)).toBe(false);
  });

  it('REQ_SymbolBrokerSpec_AC14_MergeBrokerSpec_RespectsPreserveExisting', () => {
    const draft = {
      symbol: 'TXFA7',
      displayName: '自訂名稱',
      priceScaleDenominator: 1,
      minMovement: 1,
      bigPointValue: 99,
    };
    const merged = mergeBrokerSpecIntoDraft(
      draft,
      {
        displayName: '臺股期貨',
        bigPointValue: 200,
        minMovement: 1,
        priceScaleDenominator: 1,
        exchange: 'TAIFEX',
        assetClass: 'Futures',
        currency: 'TWD',
      },
      { preserveExisting: true },
    );
    expect(merged.displayName).toBe('自訂名稱');
    expect(merged.bigPointValue).toBe(99);
    const fresh = mergeBrokerSpecIntoDraft(draft, { displayName: '臺股期貨', bigPointValue: 200 }, { preserveExisting: false });
    expect(fresh.displayName).toBe('臺股期貨');
    expect(fresh.bigPointValue).toBe(200);
  });

  it('REQ_SymbolBrokerSpec_AC15_FormatProvenance_IncludesResolvedContract', () => {
    expect(formatBrokerSpecProvenance('FubonNeo', 'TXFA7')).toContain('TXFA7');
  });

  it('REQ_SymbolBrokerSpec_AC20_ContinuousSymbol_PreservesDisplayNameOnBrokerFill', () => {
    const merged = mergeBrokerSpecIntoDraft(
      {
        symbol: 'TX_CONT',
        displayName: '台指連續月',
        isContinuous: true,
        bigPointValue: 200,
        priceScaleDenominator: 1,
        minMovement: 1,
      },
      {
        displayName: '臺股期貨017',
        bigPointValue: 200,
        minMovement: 1,
        priceScaleDenominator: 1,
      },
      { preserveDisplayName: true },
    );
    expect(merged.displayName).toBe('台指連續月');
    expect(merged.bigPointValue).toBe(200);
  });

  it('REQ_SymbolBrokerSpec_AC22_ApiSearchDisplayLimit_ShowsMoreThanTwelveResults', () => {
    expect(SYMBOL_API_SEARCH_DISPLAY_LIMIT).toBe(50);
    const rows = Array.from({ length: 13 }, (_, i) => ({ symbol: String(i), name: `n${i}` }));
    expect(sliceApiSearchMatchesForDisplay(rows)).toHaveLength(13);
    const many = Array.from({ length: 60 }, (_, i) => ({ symbol: String(i) }));
    expect(sliceApiSearchMatchesForDisplay(many)).toHaveLength(50);
  });

  it('REQ_SymbolSettings_AC25_ContinuousDownload_SummaryDistinguishesContractsAndSegments', () => {
    const message = formatContinuousBackfillSummaryMessage({
      segmentsSucceeded: 4,
      segmentsRequested: 4,
      totalRowsWritten: 22538,
      segments: [
        { instrumentId: 'TXFL6', session: 'regular', succeeded: true },
        { instrumentId: 'TXFL6', session: 'afterhours', succeeded: true },
        { instrumentId: 'TXFA7', session: 'regular', succeeded: true },
        { instrumentId: 'TXFA7', session: 'afterhours', succeeded: true },
      ],
    });
    expect(message).toContain('2 個月份合約');
    expect(message).toContain('4/4 盤別區段');
    expect(message).not.toContain('4/4 月份合約');
  });
});