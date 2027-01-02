import { bringModalToFront } from './modalStack';
import {
  estimateScannerBudget,
  type ScannerStrategyEntry,
  type ScannerSubscriptionBudgetDto,
  type ScannerUniverseFilterDto,
  type ScannerUniverseSpec,
} from './scannerApi';

export interface ScannerUniverseUpdate {
  universeSource: string;
  universeFilter: ScannerUniverseFilterDto;
  subscribeBooks: boolean;
  subscribeTrades: boolean;
}

const MAX_WS_SUBSCRIPTIONS = 2100;

function escapeHtml(value: string): string {
  return value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}

function parseTokenList(raw: string, uppercase: boolean): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const part of raw.split(/[\s,;]+/)) {
    const trimmed = part.trim();
    if (!trimmed) continue;
    const normalized = uppercase ? trimmed.toUpperCase() : trimmed;
    const key = normalized.toUpperCase();
    if (seen.has(key)) continue;
    seen.add(key);
    out.push(normalized);
  }
  return out;
}

function normalizeSource(raw: string | undefined): 'taifex-all-calendar-spreads' | 'custom-list' {
  return raw?.trim().toLowerCase() === 'custom-list' ? 'custom-list' : 'taifex-all-calendar-spreads';
}

export function openScannerUniverseModal(
  entry: ScannerStrategyEntry,
): Promise<ScannerUniverseUpdate | null> {
  return new Promise<ScannerUniverseUpdate | null>((resolve) => {
    let settled = false;
    let budgetSeq = 0;
    let latestBudget: ScannerSubscriptionBudgetDto | null = null;
    let budgetError: string | null = null;
    let budgetLoading = false;

    const initialFilter = entry.universeFilter ?? {
      productPrefixes: [],
      explicitSymbols: [],
      minNearExpiry: null,
      maxFarExpiry: null,
      spreadsOnly: true,
    };

    const initialSource = normalizeSource(entry.universeSource);
    const initialPrefixes = (initialFilter.productPrefixes ?? []).join(', ');
    const initialExplicit = (initialFilter.explicitSymbols ?? []).join('\n');
    const initialMinNear = initialFilter.minNearExpiry ?? '';
    const initialMaxFar = initialFilter.maxFarExpiry ?? '';
    const initialSpreadsOnly = initialFilter.spreadsOnly !== false;
    const initialBooks = entry.subscribeBooks !== false;
    const initialTrades = entry.subscribeTrades !== false;

    const overlay = document.createElement('div');
    overlay.className = 'owl-modal owl-scanner-universe-modal';
    overlay.innerHTML = `
      <div class="owl-modal__dialog owl-scanner-universe-dialog" role="dialog" aria-modal="true" aria-label="設定掃描標的池">
        <header class="owl-modal__header">
          <h2 class="owl-modal__title">掃描標的池與訂閱預算</h2>
          <button type="button" class="owl-modal__close oac-btn oac-btn--ghost" data-close aria-label="關閉">×</button>
        </header>
        <div class="owl-modal__body owl-scanner-universe-body">
          <label class="owl-field">
            <span>標的來源</span>
            <select class="owl-modal__input" data-field="universeSource">
              <option value="taifex-all-calendar-spreads" ${initialSource === 'taifex-all-calendar-spreads' ? 'selected' : ''}>TAIFEX 跨月價差目錄篩選</option>
              <option value="custom-list" ${initialSource === 'custom-list' ? 'selected' : ''}>手動標的清單</option>
            </select>
          </label>

          <div class="owl-scanner-universe-catalog" data-section="catalog" ${initialSource === 'custom-list' ? 'hidden' : ''}>
            <label class="owl-field">
              <span>商品根代碼篩選（逗號分隔，空白代表全部，例如 TX, MX, MTX）</span>
              <input class="owl-modal__input" type="text" data-field="productPrefixes" value="${escapeHtml(initialPrefixes)}" placeholder="TX, MX, MTX" />
            </label>
            <div class="owl-scanner-universe-row">
              <label class="owl-field">
                <span>近月最小到期 (YYYYMM)</span>
                <input class="owl-modal__input" type="text" data-field="minNearExpiry" value="${escapeHtml(initialMinNear)}" placeholder="202701" />
              </label>
              <label class="owl-field">
                <span>遠月最大到期 (YYYYMM)</span>
                <input class="owl-modal__input" type="text" data-field="maxFarExpiry" value="${escapeHtml(initialMaxFar)}" placeholder="202706" />
              </label>
            </div>
            <label class="owl-check">
              <input type="checkbox" data-field="spreadsOnly" ${initialSpreadsOnly ? 'checked' : ''} />
              <span>僅限交易所掛牌跨月價差合約（Near/Far）</span>
            </label>
          </div>

          <div class="owl-scanner-universe-manual" data-section="manual" ${initialSource === 'custom-list' ? '' : 'hidden'}>
            <label class="owl-field">
              <span>手動標的清單（每行一檔或逗號分隔，例如 TX202701/202702）</span>
              <textarea class="owl-modal__input owl-scanner-universe-textarea" rows="6" data-field="explicitSymbols" spellcheck="false" placeholder="TX202701/202702&#10;MX202701/202702">${escapeHtml(initialExplicit)}</textarea>
            </label>
          </div>

          <fieldset class="owl-scanner-universe-channels">
            <legend>即時訂閱頻道</legend>
            <label class="owl-check">
              <input type="checkbox" data-field="subscribeBooks" ${initialBooks ? 'checked' : ''} />
              <span>五檔盤口 (books)</span>
            </label>
            <label class="owl-check">
              <input type="checkbox" data-field="subscribeTrades" ${initialTrades ? 'checked' : ''} />
              <span>即時逐筆成交 (trades)</span>
            </label>
          </fieldset>

          <div class="owl-scanner-budget-box" data-role="budget-box">
            <div class="owl-scanner-budget-summary" data-role="budget-summary">計算 WebSocket 分片預算中…</div>
            <div class="owl-scanner-budget-meta owl-muted" data-role="budget-meta"></div>
            <div class="owl-scanner-budget-warning" data-role="budget-warning" hidden></div>
          </div>
        </div>
        <footer class="owl-modal__footer">
          <button type="button" class="oac-btn oac-btn--ghost" data-close>取消</button>
          <button type="button" class="oac-btn oac-btn--primary" data-save>儲存標的池</button>
        </footer>
      </div>`;

    document.body.append(overlay);
    bringModalToFront(overlay);

    const sourceSelect = overlay.querySelector<HTMLSelectElement>('[data-field="universeSource"]')!;
    const catalogSection = overlay.querySelector<HTMLElement>('[data-section="catalog"]')!;
    const manualSection = overlay.querySelector<HTMLElement>('[data-section="manual"]')!;
    const prefixesInput = overlay.querySelector<HTMLInputElement>('[data-field="productPrefixes"]')!;
    const minNearInput = overlay.querySelector<HTMLInputElement>('[data-field="minNearExpiry"]')!;
    const maxFarInput = overlay.querySelector<HTMLInputElement>('[data-field="maxFarExpiry"]')!;
    const spreadsOnlyInput = overlay.querySelector<HTMLInputElement>('[data-field="spreadsOnly"]')!;
    const explicitInput = overlay.querySelector<HTMLTextAreaElement>('[data-field="explicitSymbols"]')!;
    const booksInput = overlay.querySelector<HTMLInputElement>('[data-field="subscribeBooks"]')!;
    const tradesInput = overlay.querySelector<HTMLInputElement>('[data-field="subscribeTrades"]')!;
    const budgetBox = overlay.querySelector<HTMLElement>('[data-role="budget-box"]')!;
    const budgetSummaryEl = overlay.querySelector<HTMLElement>('[data-role="budget-summary"]')!;
    const budgetMetaEl = overlay.querySelector<HTMLElement>('[data-role="budget-meta"]')!;
    const budgetWarningEl = overlay.querySelector<HTMLElement>('[data-role="budget-warning"]')!;
    const saveBtn = overlay.querySelector<HTMLButtonElement>('[data-save]')!;

    function collectUpdate(): ScannerUniverseUpdate {
      const universeSource = normalizeSource(sourceSelect.value);
      const isCustom = universeSource === 'custom-list';
      const productPrefixes = isCustom ? [] : parseTokenList(prefixesInput.value, true);
      const explicitSymbols = isCustom ? parseTokenList(explicitInput.value, false) : [];
      const minNearExpiry = !isCustom && minNearInput.value.trim() ? minNearInput.value.trim() : null;
      const maxFarExpiry = !isCustom && maxFarInput.value.trim() ? maxFarInput.value.trim() : null;

      return {
        universeSource,
        universeFilter: {
          productPrefixes,
          explicitSymbols,
          minNearExpiry,
          maxFarExpiry,
          spreadsOnly: isCustom ? false : spreadsOnlyInput.checked,
        },
        subscribeBooks: booksInput.checked,
        subscribeTrades: tradesInput.checked,
      };
    }

    function isSaveBlocked(): boolean {
      if (budgetLoading || budgetError) return true;
      if (!booksInput.checked && !tradesInput.checked) return true;
      if (!latestBudget) return true;
      if (!latestBudget.withinLimit) return true;
      if (latestBudget.totalSubscriptions > MAX_WS_SUBSCRIPTIONS) return true;
      if (latestBudget.combinedTotalSubscriptions > MAX_WS_SUBSCRIPTIONS) return true;
      return false;
    }

    function renderBudget(): void {
      const noChannels = !booksInput.checked && !tradesInput.checked;
      if (noChannels) {
        budgetBox.classList.add('is-over-limit');
        budgetSummaryEl.textContent = '請至少勾選一個即時訂閱頻道（五檔或逐筆）';
        budgetMetaEl.textContent = '';
        budgetWarningEl.hidden = false;
        budgetWarningEl.textContent = '至少須啟用「五檔盤口」或「即時逐筆成交」。';
        saveBtn.disabled = true;
        return;
      }

      if (budgetLoading && !latestBudget) {
        budgetBox.classList.remove('is-over-limit');
        budgetSummaryEl.textContent = '計算 WebSocket 分片預算中…';
        budgetMetaEl.textContent = '';
        budgetWarningEl.hidden = true;
        saveBtn.disabled = true;
        return;
      }

      if (budgetError) {
        budgetBox.classList.add('is-over-limit');
        budgetSummaryEl.textContent = '無法計算訂閱預算';
        budgetMetaEl.textContent = '';
        budgetWarningEl.hidden = false;
        budgetWarningEl.textContent = budgetError;
        saveBtn.disabled = true;
        return;
      }

      if (!latestBudget) {
        saveBtn.disabled = true;
        return;
      }

      const b = latestBudget;
      const channelLabel =
        booksInput.checked && tradesInput.checked
          ? '五檔+逐筆'
          : booksInput.checked
            ? '五檔'
            : '逐筆';

      const overLimit =
        !b.withinLimit ||
        b.totalSubscriptions > MAX_WS_SUBSCRIPTIONS ||
        b.combinedTotalSubscriptions > MAX_WS_SUBSCRIPTIONS;

      budgetBox.classList.toggle('is-over-limit', overLimit);
      budgetSummaryEl.textContent = `${b.symbolCount} 檔 × ${b.channelsPerSymbol} 頻道（${channelLabel}）= ${b.totalSubscriptions} 訂閱 → 需 ${b.requiredShards}/${b.maxShards} 條 WS 連線`;
      budgetMetaEl.textContent =
        b.currentActiveSubscriptions > 0
          ? `含其他運行策略共 ${b.combinedTotalSubscriptions}/${b.maxTotalSubscriptions} 訂閱（${b.combinedRequiredShards}/${b.maxShards} 條 WS 分片，每分片上限 ${b.maxSubscriptionsPerShard}）`
          : `Fubon Neo 上限：單分片 ${b.maxSubscriptionsPerShard} 訂閱 · 最多 ${b.maxShards} 條連線（總上限 ${b.maxTotalSubscriptions.toLocaleString('en-US')} 訂閱）`;

      if (overLimit) {
        budgetWarningEl.hidden = false;
        budgetWarningEl.textContent =
          b.warning ||
          `訂閱總數 ${Math.max(b.totalSubscriptions, b.combinedTotalSubscriptions)} 超過上限 2,100（${b.maxShards} 條 WS 連線），請縮小商品篩選或取消部分頻道。`;
      } else {
        budgetWarningEl.hidden = true;
        budgetWarningEl.textContent = '';
      }

      saveBtn.disabled = isSaveBlocked();
    }

    async function refreshBudget(): Promise<void> {
      if (settled) return;
      if (!booksInput.checked && !tradesInput.checked) {
        latestBudget = null;
        budgetError = null;
        budgetLoading = false;
        renderBudget();
        return;
      }

      const seq = ++budgetSeq;
      budgetLoading = true;
      budgetError = null;
      renderBudget();

      const update = collectUpdate();
      const spec: ScannerUniverseSpec = {
        universeSource: update.universeSource,
        universeFilter: update.universeFilter,
        subscribeBooks: update.subscribeBooks,
        subscribeTrades: update.subscribeTrades,
        excludeEntryId: entry.id || null,
      };

      try {
        const result = await estimateScannerBudget(spec);
        if (settled || seq !== budgetSeq) return;
        latestBudget = result;
        budgetError = null;
      } catch (err) {
        if (settled || seq !== budgetSeq) return;
        latestBudget = null;
        budgetError = err instanceof Error ? err.message : String(err);
      } finally {
        if (!settled && seq === budgetSeq) {
          budgetLoading = false;
          renderBudget();
        }
      }
    }

    function syncSourceVisibility(): void {
      const isCustom = normalizeSource(sourceSelect.value) === 'custom-list';
      catalogSection.hidden = isCustom;
      manualSection.hidden = !isCustom;
    }

    function finish(result: ScannerUniverseUpdate | null): void {
      if (settled) return;
      settled = true;
      document.removeEventListener('keydown', onKeyDown);
      overlay.remove();
      resolve(result);
    }

    function onKeyDown(ev: KeyboardEvent): void {
      if (ev.key === 'Escape') {
        ev.preventDefault();
        finish(null);
      }
    }

    document.addEventListener('keydown', onKeyDown);

    overlay.querySelectorAll('[data-close]').forEach((btn) => {
      btn.addEventListener('click', () => finish(null));
    });

    overlay.addEventListener('click', (ev) => {
      if (ev.target === overlay) {
        finish(null);
      }
    });

    sourceSelect.addEventListener('change', () => {
      syncSourceVisibility();
      void refreshBudget();
    });

    for (const el of [prefixesInput, minNearInput, maxFarInput, explicitInput]) {
      el.addEventListener('input', () => {
        void refreshBudget();
      });
    }

    for (const el of [spreadsOnlyInput, booksInput, tradesInput]) {
      el.addEventListener('change', () => {
        void refreshBudget();
      });
    }

    saveBtn.addEventListener('click', () => {
      if (isSaveBlocked()) return;
      finish(collectUpdate());
    });

    syncSourceVisibility();
    void refreshBudget();
  });
}
