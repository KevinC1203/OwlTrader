import type { ContinuousDto, SymbolDto } from './symbolSettingsPage';

export const CONTRACT_MONTH_LETTERS = ['F', 'G', 'H', 'J', 'K', 'M', 'N', 'Q', 'U', 'V', 'X', 'Z'] as const;

const LETTER_TO_MONTH: Record<string, number> = Object.fromEntries(
  CONTRACT_MONTH_LETTERS.map((letter, index) => [letter, index + 1]),
);

export const CUSTOM_FUTURES_ROLLOVER_MODES = ['Legacy', 'Time', 'Event'] as const;
export type CustomFuturesRolloverMode = (typeof CUSTOM_FUTURES_ROLLOVER_MODES)[number];

export const CUSTOM_FUTURES_EVENT_METRICS = [
  'Volume',
  'OpenInterest',
  'OpenInterestOrVolume',
  'OpenInterestAndVolume',
] as const;

export const CUSTOM_FUTURES_BACK_ADJUSTMENT = ['None', 'AbsoluteDifference', 'Ratio'] as const;

const ROLLOVER_MODE_LABELS: Record<CustomFuturesRolloverMode, string> = {
  Time: '依時間 (Time)',
  Event: '依量能或未平倉 (Event)',
  Legacy: '舊版規則 (Legacy)',
};

const BACK_ADJUSTMENT_LABELS: Record<(typeof CUSTOM_FUTURES_BACK_ADJUSTMENT)[number], string> = {
  None: '不調整',
  AbsoluteDifference: '價差平移 (Absolute)',
  Ratio: '比例調整 (Ratio)',
};

const EVENT_METRIC_LABELS: Record<(typeof CUSTOM_FUTURES_EVENT_METRICS)[number], string> = {
  Volume: '成交量',
  OpenInterest: '未平倉量',
  OpenInterestOrVolume: '未平倉或成交量',
  OpenInterestAndVolume: '未平倉且成交量',
};

export function defaultNewContinuousConfig(): ContinuousDto {
  return {
    rootSymbol: 'TX',
    contractMonths: [3, 6, 9, 12],
    contractMonthLetters: ['H', 'M', 'U', 'Z'],
    contractCodePrefix: 'TXF',
    rolloverMode: 'Time',
    contractRankNearest: 1,
    tradingDaysPriorToExpiration: 2,
    offsetMonthsPrior: 0,
    backAdjustmentMode: 'None',
  };
}

const FORBIDDEN_ROOT = /[;:=_]/;

export function validateCustomFuturesSymbolRoot(root: string | null | undefined): { ok: boolean; message: string } {
  const trimmed = (root ?? '').trim();
  if (!trimmed) {
    return { ok: false, message: 'Symbol Root 為必填' };
  }
  if (FORBIDDEN_ROOT.test(trimmed)) {
    return { ok: false, message: 'Symbol Root 不可包含 ; : = _' };
  }
  return { ok: true, message: '' };
}

export function clampInt(value: number, min: number, max: number): number {
  if (!Number.isFinite(value)) {
    return min;
  }
  return Math.min(max, Math.max(min, Math.trunc(value)));
}

function resolveMonthNumbers(cfg: ContinuousDto): number[] {
  const letters = cfg.contractMonthLetters ?? [];
  if (letters.length > 0) {
    const fromLetters = letters
      .map((l) => l.trim().toUpperCase().charAt(0))
      .filter((c) => LETTER_TO_MONTH[c])
      .map((c) => LETTER_TO_MONTH[c]);
    return [...new Set(fromLetters)].sort((a, b) => a - b);
  }
  const months = cfg.contractMonths ?? [];
  if (months.length > 0) {
    return [...months].sort((a, b) => a - b);
  }
  return CONTRACT_MONTH_LETTERS.map((l) => LETTER_TO_MONTH[l]);
}

function formatAdjustment(mode: string | null | undefined): string {
  if (mode === 'Difference' || mode === 'AbsoluteDifference') {
    return 'AbsoluteDifference';
  }
  if (mode === 'Ratio') {
    return 'Ratio';
  }
  return 'None';
}

/** Client-side preview matching server CustomFuturesSymbolCodeEncoder. */
export function encodeCustomFuturesSymbolCode(symbol: SymbolDto): string {
  if (!symbol.isContinuous || !symbol.continuousConfig) {
    return '';
  }
  const cfg = symbol.continuousConfig;
  const root = (symbol.symbolRoot ?? cfg.rootSymbol ?? '').trim().toUpperCase();
  const source = (symbol.storageSourceId ?? 'custom').trim().toLowerCase();
  const exchange = (symbol.exchange ?? 'TAIFEX').trim().toUpperCase();
  const name = (symbol.symbol ?? '').trim().toUpperCase();
  const rank = clampInt(cfg.contractRankNearest ?? 1, 1, 99);
  const letters =
    (cfg.contractMonthLetters ?? []).length > 0
      ? (cfg.contractMonthLetters ?? []).map((l) => l.trim().toUpperCase()).join(',')
      : resolveMonthNumbers(cfg).join(',');
  const adj = formatAdjustment(cfg.backAdjustmentMode);
  const roll = (cfg.rolloverMode ?? 'Time') as CustomFuturesRolloverMode;
  let tail = '';
  switch (roll) {
    case 'Time':
      tail = `|${clampInt(cfg.tradingDaysPriorToExpiration ?? 0, 0, 99)}TD|${clampInt(cfg.offsetMonthsPrior ?? 0, 0, 9)}MO`;
      break;
    case 'Event':
      tail = `|${clampInt(cfg.daysOfHigher ?? 1, 1, 9)}DH|${cfg.eventMetric ?? 'Volume'}`;
      break;
    default:
      tail = `|${cfg.rolloverRuleType ?? 'DaysBeforeExpiry'}`;
      if (cfg.daysBeforeExpiry?.tradingDaysBeforeExpiry !== undefined) {
        tail += `|${cfg.daysBeforeExpiry.tradingDaysBeforeExpiry}TD`;
      }
      break;
  }
  return `CF|src=${source}|ex=${exchange}|root=${root}|name=${name}|rank=${rank}|months=${letters}|adj=${adj}|roll=${roll}${tail}`;
}

export function readContractMonthLettersFromDom(): string[] {
  const host = document.getElementById('sym-cf-month-letters');
  if (!host) {
    return [];
  }
  const selected: string[] = [];
  host.querySelectorAll<HTMLInputElement>('input[type="checkbox"][data-cf-month]:checked').forEach((el) => {
    const letter = el.dataset.cfMonth?.trim().toUpperCase();
    if (letter) {
      selected.push(letter);
    }
  });
  return selected;
}

export function readCustomFuturesFieldsFromDom(
  base: SymbolDto,
  legacyCollect: () => ContinuousDto | null,
): SymbolDto {
  const q = (id: string) => (document.getElementById(id) as HTMLInputElement | HTMLSelectElement | null)?.value ?? '';
  const continuous = legacyCollect();
  if (!continuous) {
    return { ...base, isContinuous: false, continuousConfig: null };
  }
  const rolloverMode = (q('sym-cf-rollover-mode') || 'Time') as CustomFuturesRolloverMode;
  const root = q('sym-cf-symbol-root').trim().toUpperCase() || continuous.rootSymbol || null;
  return {
    ...base,
    symbolRoot: root,
    storageSourceId: q('sym-cf-storage-source').trim().toLowerCase() || base.storageSourceId,
    isContinuous: true,
    continuousConfig: {
      ...continuous,
      rootSymbol: root,
      rolloverMode,
      contractRankNearest: clampInt(Number(q('sym-cf-rank')) || 1, 1, 99),
      contractMonthLetters: readContractMonthLettersFromDom(),
      tradingDaysPriorToExpiration: clampInt(Number(q('sym-cf-trading-days')) || 0, 0, 99),
      offsetMonthsPrior: clampInt(Number(q('sym-cf-offset-months')) || 0, 0, 9),
      daysOfHigher: clampInt(Number(q('sym-cf-days-higher')) || 1, 1, 9),
      eventMetric: q('sym-cf-event-metric') || 'Volume',
      backAdjustmentMode: q('sym-cf-back-adj') || 'None',
    },
  };
}

function escapeHtml(value: string): string {
  return value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}

function escapeAttr(value: string): string {
  return escapeHtml(value);
}

export type RenderCustomFuturesOptions = {
  draft: SymbolDto;
  readOnly: boolean;
  storageSourceLabel: string;
  encodedFromApi: string | null | undefined;
  stitchWarnings?: string[] | null;
  legacyRolloverHtml: string;
  downloadActionsHtml: string;
};

export function renderCustomFuturesSection(options: RenderCustomFuturesOptions): string {
  const { draft, readOnly, storageSourceLabel, encodedFromApi, stitchWarnings, legacyRolloverHtml, downloadActionsHtml } =
    options;
  const cont = draft.continuousConfig ?? {};
  const rolloverMode = (cont.rolloverMode ?? 'Time') as CustomFuturesRolloverMode;
  const selectedLetters = new Set((cont.contractMonthLetters ?? []).map((l) => l.trim().toUpperCase()));
  if (selectedLetters.size === 0 && (cont.contractMonths ?? []).length > 0) {
    for (const m of cont.contractMonths ?? []) {
      const letter = CONTRACT_MONTH_LETTERS[m - 1];
      if (letter) {
        selectedLetters.add(letter);
      }
    }
  }
  if (selectedLetters.size === 0) {
    CONTRACT_MONTH_LETTERS.forEach((l) => selectedLetters.add(l));
  }
  const monthBoxes = CONTRACT_MONTH_LETTERS.map((letter) => {
    const checked = selectedLetters.has(letter) ? 'checked' : '';
    const ro = readOnly ? 'disabled' : '';
    return `<label class="owl-cf-month"><input type="checkbox" data-cf-month="${letter}" ${checked} ${ro}/> ${letter}</label>`;
  }).join('');
  const rootValidation = validateCustomFuturesSymbolRoot(draft.symbolRoot ?? cont.rootSymbol);
  const preview = encodeCustomFuturesSymbolCode(draft);
  const encoded = preview || encodedFromApi || '';
  const warnList = stitchWarnings ?? [];
  const warningsHtml =
    warnList.length > 0
      ? `<ul class="owl-cf-warnings">${warnList.map((w) => `<li>${escapeHtml(w)}</li>`).join('')}</ul>`
      : '<div id="sym-cf-warnings-placeholder" class="owl-muted">底層契約警示將於回補／合成後由 API 提供。</div>';
  const ro = readOnly ? 'disabled' : '';
  const roText = readOnly ? 'readonly' : '';
  const storageId = (draft.storageSourceId ?? 'custom').toLowerCase();

  return `
    <div class="owl-card owl-custom-futures">
      <h2>連續期貨（Custom Futures）</h2>
      <label class="owl-check"><input id="sym-is-continuous" type="checkbox" ${draft.isContinuous ? 'checked' : ''} ${ro}/> 啟用連續期貨（合成契約）</label>
      <div id="sym-continuous-fields" class="${draft.isContinuous ? '' : 'owl-hidden'}">
        <div class="owl-grid owl-cf-identity">
          <label class="owl-field"><span>資料來源</span><input id="sym-cf-storage-source" type="text" value="${escapeAttr(storageId)}" readonly /></label>
          <label class="owl-field"><span>商品代碼</span><input type="text" value="${escapeAttr(draft.symbol ?? '')}" readonly /></label>
          <label class="owl-field${rootValidation.ok ? '' : ' owl-field--error'}"><span>根代碼 (Symbol Root)</span>
            <input id="sym-cf-symbol-root" type="text" value="${escapeAttr(draft.symbolRoot ?? cont.rootSymbol ?? '')}" ${roText} />
            ${rootValidation.ok ? '' : `<span class="owl-error owl-cf-inline-msg">${escapeHtml(rootValidation.message)}</span>`}
          </label>
        </div>
        <p class="owl-muted">來源：<strong>${escapeHtml(storageSourceLabel)}</strong></p>
        <label class="owl-field owl-cf-encoded"><span>連續合約編碼 (SymbolCode，唯讀)</span>
          <div class="owl-cf-encoded-row">
            <input id="sym-cf-encoded" class="owl-cf-encoded-input" type="text" readonly value="${escapeAttr(encoded)}" />
            <button type="button" class="oac-btn owl-btn-compact" id="sym-cf-copy-encoded" title="複製 SymbolCode">複製</button>
          </div>
        </label>
        <div class="owl-grid">
          <label class="owl-field"><span>換倉模式</span>
            <select id="sym-cf-rollover-mode" ${ro}>
              ${CUSTOM_FUTURES_ROLLOVER_MODES.map((m) => `<option value="${m}" ${rolloverMode === m ? 'selected' : ''}>${ROLLOVER_MODE_LABELS[m]}</option>`).join('')}
            </select>
          </label>
          <label class="owl-field"><span>目標近月順位（1 = 近月、2 = 次近月）</span><input id="sym-cf-rank" type="number" min="1" max="99" value="${cont.contractRankNearest ?? 1}" ${roText} /></label>
          <label class="owl-field"><span>歷史價差調整 (Back Adjustment)</span>
            <select id="sym-cf-back-adj" ${ro}>
              ${CUSTOM_FUTURES_BACK_ADJUSTMENT.map((m) => {
                const cur = cont.backAdjustmentMode === 'Difference' ? 'AbsoluteDifference' : (cont.backAdjustmentMode ?? 'None');
                return `<option value="${m}" ${cur === m ? 'selected' : ''}>${BACK_ADJUSTMENT_LABELS[m]}</option>`;
              }).join('')}
            </select>
          </label>
        </div>
        <div class="owl-cf-month-host">
          <span class="owl-cf-month-label">納入合約月份</span>
          <div id="sym-cf-month-letters" class="owl-cf-month-grid">${monthBoxes}</div>
        </div>
        <div class="owl-grid sym-cf-roll-time${rolloverMode === 'Time' ? '' : ' owl-hidden'}">
          <label class="owl-field"><span>到期前交易日數</span><input id="sym-cf-trading-days" type="number" min="0" max="99" value="${cont.tradingDaysPriorToExpiration ?? 0}" ${roText} /></label>
          <label class="owl-field"><span>提前月數</span><input id="sym-cf-offset-months" type="number" min="0" max="9" value="${cont.offsetMonthsPrior ?? 0}" ${roText} /></label>
        </div>
        <div class="owl-grid sym-cf-roll-event${rolloverMode === 'Event' ? '' : ' owl-hidden'}">
          <label class="owl-field"><span>連續優勢天數</span><input id="sym-cf-days-higher" type="number" min="1" max="9" value="${cont.daysOfHigher ?? 1}" ${roText} /></label>
          <label class="owl-field"><span>量能指標</span>
            <select id="sym-cf-event-metric" ${ro}>
              ${CUSTOM_FUTURES_EVENT_METRICS.map((m) => `<option value="${m}" ${(cont.eventMetric ?? 'Volume') === m ? 'selected' : ''}>${EVENT_METRIC_LABELS[m]}</option>`).join('')}
            </select>
          </label>
        </div>
        <div class="sym-cf-legacy owl-card${rolloverMode === 'Legacy' ? '' : ' owl-hidden'}">
          <h3 class="owl-cf-sub">舊版換倉規則 (Legacy)</h3>
          ${legacyRolloverHtml}
        </div>
        <div class="owl-cf-stitch-warnings">
          <h3 class="owl-cf-sub">底層契約警示</h3>
          ${warningsHtml}
        </div>
        ${downloadActionsHtml}
        <div id="sym-preview-host" class="owl-muted"></div>
      </div>
    </div>`;
}

export function bindCustomFuturesLivePreview(onUpdate: () => void): void {
  const selector =
    '#sym-cf-rollover-mode, #sym-cf-rank, #sym-cf-back-adj, #sym-cf-trading-days, #sym-cf-offset-months, #sym-cf-days-higher, #sym-cf-event-metric, #sym-cf-symbol-root, #sym-cf-month-letters input';
  document.querySelectorAll<HTMLElement>(selector).forEach((el) => {
    el.addEventListener('change', onUpdate);
    el.addEventListener('input', onUpdate);
  });
  document.getElementById('sym-cf-rollover-mode')?.addEventListener('change', (ev) => {
    const mode = (ev.target as HTMLSelectElement).value;
    document.querySelectorAll<HTMLElement>('.sym-cf-roll-time').forEach((n) => n.classList.toggle('owl-hidden', mode !== 'Time'));
    document.querySelectorAll<HTMLElement>('.sym-cf-roll-event').forEach((n) => n.classList.toggle('owl-hidden', mode !== 'Event'));
    document.querySelectorAll<HTMLElement>('.sym-cf-legacy').forEach((n) => n.classList.toggle('owl-hidden', mode !== 'Legacy'));
  });
}

export function updateCustomFuturesEncodedPreview(symbol: SymbolDto): void {
  const el = document.getElementById('sym-cf-encoded') as HTMLInputElement | null;
  if (!el) {
    return;
  }
  el.value = encodeCustomFuturesSymbolCode(symbol);
}

export function bindCustomFuturesCopyButton(): void {
  document.getElementById('sym-cf-copy-encoded')?.addEventListener('click', async () => {
    const el = document.getElementById('sym-cf-encoded') as HTMLInputElement | null;
    const text = el?.value ?? '';
    if (!text) {
      return;
    }
    try {
      await navigator.clipboard.writeText(text);
    } catch {
      el?.select();
      document.execCommand('copy');
    }
  });
}