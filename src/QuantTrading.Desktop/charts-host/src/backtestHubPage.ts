import { getJson, getText, putText, sendJson } from './settingsApi';
import { mountStrategyBacktestReportModal } from './strategyBacktestReportModal';
import { mountStrategyPortfolioReportModal } from './strategyPortfolioReportModal';
import type { ChartStrategyEntry, ChartStrategyDocument, RegisteredStrategy } from './strategyListPanel';

type Bootstrap = {
  document: ChartStrategyDocument;
  registeredStrategies: RegisteredStrategy[];
};

const BAR_OPTIONS = ['1m', '3m', '5m', '15m', '30m', '1h', '1d'] as const;

function escapeAttr(value: string): string {
  return value.replaceAll('&', '&amp;').replaceAll('"', '&quot;').replaceAll('<', '&lt;');
}

function field(label: string, id: string, value: unknown, type = 'text'): string {
  const safe = value === null || value === undefined ? '' : String(value);
  return `<label class="owl-field"><span>${label}</span><input id="${id}" type="${type}" value="${escapeAttr(safe)}" /></label>`;
}

function barTypeSelect(id: string, value: string): string {
  const opts = BAR_OPTIONS.map(
    (v) => `<option value="${v}" ${v === value ? 'selected' : ''}>${v}</option>`,
  ).join('');
  return `<label class="owl-field"><span>K 棒週期</span><select id="${id}">${opts}</select></label>`;
}

function strategyOptions(strategies: RegisteredStrategy[], selected: string): string {
  const legacy = ['limit-on-first-trade', 'noop']
    .filter((id) => !strategies.some((s) => s.id === id))
    .map((id) => `<option value="${escapeAttr(id)}">${escapeAttr(id)} (legacy)</option>`)
    .join('');
  const rows = strategies
    .map(
      (s) =>
        `<option value="${escapeAttr(s.id)}" ${s.id === selected ? 'selected' : ''}>${escapeAttr(s.displayName || s.id)}</option>`,
    )
    .join('');
  return rows + legacy;
}

export async function renderBacktestHub(root: HTMLElement, setStatus: (msg: string) => void): Promise<void> {
  root.innerHTML = `<div class="owl-panel"><div class="owl-muted">載入回測中心…</div></div>`;
  try {
    const profile = JSON.parse(await getText('/api/settings/backtest.profile')) as Record<string, unknown>;
    const bootstrap = await getJson<Bootstrap>('/api/chart/strategies');
    const strategies = bootstrap.registeredStrategies ?? [];
    const strategyId = String(profile.strategyId ?? strategies[0]?.id ?? 'limit-on-first-trade');
    const instruments = Array.isArray(profile.instruments)
      ? (profile.instruments as string[]).join(',')
      : 'TX';
  const barType = Array.isArray(profile.barTypes) ? String((profile.barTypes as string[])[0] ?? '1m') : '1m';

    root.innerHTML = `
      <div class="owl-panel owl-backtest-hub">
        <div class="owl-card">
          <h2>回測中心</h2>
          <p class="owl-muted">從 Roslyn 策略目錄執行 Bar 模式回測，並開啟績效報告。舊版 <code>/api/backtest/run</code> 仍保留於進階區。</p>
          <div class="owl-grid">
            <label class="owl-field"><span>策略</span>
              <select id="hub-strategy">${strategyOptions(strategies, strategyId)}</select>
            </label>
            ${field('商品', 'hub-instrument', instruments.split(',')[0] ?? 'TX')}
            ${barTypeSelect('hub-bartype', barType)}
            ${field('開始日期（台北）', 'hub-start', profile.startDateTaipei, 'date')}
            ${field('結束日期（台北）', 'hub-end', profile.endDateTaipei, 'date')}
            ${field('初始資金', 'hub-capital', profile.initialCapital)}
            ${field('手續費 / 口', 'hub-commission', profile.commissionPerUnit ?? '20')}
            ${field('滑價 / 口', 'hub-slippage', profile.slippagePerUnit ?? '0')}
            <label class="owl-field"><span>盤別</span>
              <select id="hub-session">
                <option value="regular">日盤</option>
                <option value="afterhours">夜盤</option>
                <option value="both">全盤</option>
              </select>
            </label>
          </div>
          <div class="owl-actions">
            <button type="button" class="oac-btn" id="hub-run">執行 Bar 回測</button>
            <button type="button" class="oac-btn" id="hub-report">開啟績效報告</button>
            <button type="button" class="oac-btn" id="hub-portfolio-report">投資組合報告</button>
            <button type="button" class="oac-btn" id="hub-save-profile">同步至 backtest.profile</button>
          </div>
          <pre id="hub-result" class="owl-muted"></pre>
        </div>
        <details class="owl-card owl-legacy-backtest">
          <summary>進階：Legacy tick 回測 JSON</summary>
          <label class="owl-field"><span>strategyParameters.limit</span><input id="hub-legacy-limit" type="text" value="20000" /></label>
          <div class="owl-actions">
            <button type="button" class="oac-btn" id="hub-legacy-run">執行 legacy /api/backtest/run</button>
          </div>
        </details>
      </div>`;

    const reportModal = mountStrategyBacktestReportModal(root);
    const portfolioModal = mountStrategyPortfolioReportModal(root);

    const inputValue = (id: string): string =>
      (document.getElementById(id) as HTMLInputElement | HTMLSelectElement | null)?.value ?? '';

    const buildEntry = (): ChartStrategyEntry => {
      const sid = inputValue('hub-strategy');
      const reg = strategies.find((s) => s.id === sid);
      return {
        id: `hub-${sid}`,
        displayName: reg?.displayName ?? sid,
        strategyId: sid,
        strategyParameters: {},
        instrumentId: inputValue('hub-instrument').trim() || 'TX',
        barType: inputValue('hub-bartype') || '1m',
        session: inputValue('hub-session') || 'regular',
        dataLoadMode: 'bars',
        maxBarsBack: 5000,
        liveTradingEnabled: false,
        lotSize: 1,
        startDateTaipei: inputValue('hub-start'),
        endDateTaipei: inputValue('hub-end'),
        initialCapital: inputValue('hub-capital'),
        accountCurrency: String(profile.accountCurrency ?? 'TWD'),
        commissionPerUnit: Number(inputValue('hub-commission')) || 0,
        slippagePerUnit: Number(inputValue('hub-slippage')) || 0,
        feeModelConfiguration: String(profile.feeModelConfiguration ?? 'default'),
        slippageModelConfiguration: String(profile.slippageModelConfiguration ?? 'default'),
        fillModelConfiguration: String(profile.fillModelConfiguration ?? 'default'),
        dataManifestVersion: String(profile.dataManifestVersion ?? '1'),
        randomSeed: null,
      };
    };

    const syncProfile = async (): Promise<void> => {
      const entry = buildEntry();
      const next = {
        ...profile,
        strategyId: entry.strategyId,
        instruments: [entry.instrumentId],
        barTypes: [entry.barType],
        startDateTaipei: entry.startDateTaipei,
        endDateTaipei: entry.endDateTaipei,
        initialCapital: entry.initialCapital,
        commissionPerUnit: entry.commissionPerUnit,
        slippagePerUnit: entry.slippagePerUnit,
      };
      await putText('/api/settings/backtest.profile', JSON.stringify(next, null, 2));
    };

    document.getElementById('hub-save-profile')?.addEventListener('click', () => {
      void syncProfile().then(() => setStatus('已同步 backtest.profile'));
    });

    document.getElementById('hub-run')?.addEventListener('click', async () => {
      const resultEl = document.getElementById('hub-result');
      try {
        await syncProfile();
        const entry = buildEntry();
        let doc = bootstrap.document;
        const existing = doc.entries.find((e) => e.strategyId === entry.strategyId && e.instrumentId === entry.instrumentId);
        if (existing) {
          entry.id = existing.id;
        }
        doc = {
          ...doc,
          entries: existing
            ? doc.entries.map((e) => (e.id === existing.id ? { ...e, ...entry, id: e.id } : e))
            : [...doc.entries, entry],
          selectedEntryId: existing?.id ?? entry.id,
        };
        await sendJson<ChartStrategyDocument>('/api/chart/strategies', 'PUT', doc);
        const targetId = existing?.id ?? entry.id;
        const result = await sendJson<Record<string, unknown>>(
          `/api/chart/strategies/${encodeURIComponent(targetId)}/backtest`,
          'POST',
        );
        if (resultEl) resultEl.textContent = JSON.stringify(result, null, 2);
        setStatus('Bar 回測完成');
      } catch (err) {
        if (resultEl) resultEl.textContent = String(err);
        setStatus(String(err));
      }
    });

    document.getElementById('hub-report')?.addEventListener('click', async () => {
      const entry = buildEntry();
      const saved = bootstrap.document.entries.find(
        (e) => e.strategyId === entry.strategyId && e.instrumentId === entry.instrumentId,
      );
      await reportModal.open(saved ?? entry);
    });

    document.getElementById('hub-portfolio-report')?.addEventListener('click', () => {
      const legs = bootstrap.document.entries ?? [];
      if (legs.length === 0) {
        setStatus('策略文件中尚無項目；請先在圖表策略面板新增策略。');
        return;
      }
      portfolioModal.open(legs);
    });

    document.getElementById('hub-legacy-run')?.addEventListener('click', async () => {
      const resultEl = document.getElementById('hub-result');
      const legacy = {
        strategyId: inputValue('hub-strategy'),
        strategyParameters: { limit: inputValue('hub-legacy-limit') },
        instruments: [inputValue('hub-instrument')],
        barTypes: [inputValue('hub-bartype')],
        startDateTaipei: inputValue('hub-start'),
        endDateTaipei: inputValue('hub-end'),
        initialCapital: inputValue('hub-capital'),
        accountCurrency: profile.accountCurrency,
        feeModelConfiguration: profile.feeModelConfiguration,
        slippageModelConfiguration: profile.slippageModelConfiguration,
        fillModelConfiguration: profile.fillModelConfiguration,
        dataManifestVersion: profile.dataManifestVersion,
        randomSeed: null,
      };
      try {
        await putText('/api/settings/backtest.profile', JSON.stringify(legacy, null, 2));
        const result = await sendJson<Record<string, unknown>>('/api/backtest/run', 'POST', legacy);
        if (resultEl) resultEl.textContent = JSON.stringify(result, null, 2);
        setStatus('Legacy 回測完成');
      } catch (err) {
        if (resultEl) resultEl.textContent = String(err);
        setStatus(String(err));
      }
    });
  } catch (err) {
    root.innerHTML = `<div class="owl-panel"><div class="owl-error">${String(err)}</div></div>`;
  }
}