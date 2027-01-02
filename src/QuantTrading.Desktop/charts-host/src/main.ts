import { darkTheme, type SeriesMarkers } from 'openalgo-charts';
import { validatePrice } from 'openalgo-charts/trade';
import {
  createWidget,
  applyTokens,
  injectWidgetStyles,
  widgetTokens,
  WIDGET_COMPONENT_CSS,
} from 'openalgo-charts/widget';
import 'openalgo-charts/indicators';
import { OrderEngine } from 'openalgo-charts/trade';
import { mountChartOnChartTrading, type ChartOnChartTradingHandle } from './chartOnChartTrading';
import { owlChartWidgetTranslator } from './chartWidgetTranslate';
import { isChartTradingArmed, requireChartTradingArmed } from './chartTradingArmed';
import { showChartTradingToast } from './chartTradingToast';
import type { ChartOrderDefaults } from './chartOnChartTrading';
import { OwlTraderDataFeed } from './owlTraderDataFeed';
import { OwlTraderOrderFeed } from './owlTraderOrderFeed';
import type { TradingSnapshot } from './tradingSnapshot';
import { mountChartTradingUi, type ChartTradingUiHandle } from './chartTradingUi';
import type { ChartStrategyEntry, TradePointDto } from './strategyListPanel';
import { tradePointsToMarkers } from './chartStrategyMarkers';
import { apiBase, getJson, getText, putText, sendJson } from './settingsApi';
import { openBrokerProfilesDialog } from './brokerProfilesDialog';
import {
  populateAccountSelect,
  type RuntimeAccountItem,
} from './accountSelectorLabel';
import { openSymbolMappingDialog } from './symbolMappingDialog';
import { renderBacktestHub } from './backtestHubPage';
import { renderScannerHub, teardownScannerHub } from './scannerHubPage';
import { renderSymbolSettingsPage } from './symbolSettingsPage';
import {
  chartLegendOffsetPx,
  mergeDisplayNameHint,
  mountChartSymbolDisplay,
  resolveChartSymbolMeta,
  type ChartSymbolDisplayHandle,
} from './chartSymbolDisplay';

type PageId = 'chart' | 'scanner' | 'login' | 'backtest' | 'instruments' | 'symbols' | 'system';

type Manifest = {
  rootDirectory: string;
  liveReady: boolean;
  liveErrors: string[];
};

type BrokerDoc = {
  brokers: Array<Record<string, unknown>>;
};

type AccountDoc = {
  accounts: Array<Record<string, unknown>>;
};

type InstrumentsDoc = {
  products: Array<Record<string, unknown>>;
  [key: string]: unknown;
};

let chartShellMounted = false;
let chartWidgetTeardown: (() => void) | undefined;
let chartDestroy: (() => void) | undefined;
let chartTradingUi: ChartTradingUiHandle | undefined;
let chartTickSize = 1;
let syncTradingSnapshot: ((snapshot: TradingSnapshot) => void) | undefined;
let chartOnChartTrading: ChartOnChartTradingHandle | undefined;
let selectedProductIndex = 0;
let selectedRemoteIndex = 0;
let selectedLocalIndex = 0;
let remoteAssetClass: 'future' | 'option' | 'stock' = 'future';
let chartSymbol = 'TX';
let chartExchange = 'TAIFEX';
let chartDisplayName = '';
let chartSymbolDisplayUi: ChartSymbolDisplayHandle | undefined;
const CHART_INTERVALS = ['1m', '3m', '5m', '15m', '30m', '1h', '1d', '1w'] as const;
let chartInterval = '1m';
let chartSession = 'regular';
let selectedBrokerIndex = 0;
let selectedAccountIndex = 0;
let chartStrategyMarkers: SeriesMarkers | undefined;
let pendingStrategyTradePoints: TradePointDto[] | null = null;
let chartWidgetReady = false;
let chartWidgetMountChain: Promise<void> = Promise.resolve();

function setStatus(text: string): void {
  const el = document.getElementById('shell-status');
  if (el) el.textContent = text;
}

function showPage(page: PageId): void {
  if (page !== 'scanner') {
    teardownScannerHub();
  }
  document.querySelectorAll<HTMLElement>('.owl-page').forEach((section) => {
    section.classList.toggle('owl-hidden', section.dataset.page !== page);
  });
  document.querySelectorAll<HTMLButtonElement>('.owl-nav-btn').forEach((btn) => {
    btn.setAttribute('aria-pressed', btn.dataset.page === page ? 'true' : 'false');
  });
  if (page === 'chart') void mountChart();
  if (page === 'scanner') void renderScanner();
  if (page === 'login') void renderLogin();
  if (page === 'backtest') void renderBacktest();
  if (page === 'instruments') void renderInstruments();
  if (page === 'symbols') void renderSymbolSettings();
  if (page === 'system') void renderSystem();
}

async function renderScanner(): Promise<void> {
  const root = document.getElementById('page-scanner');
  if (!root) return;
  await renderScannerHub(root, {
    getAccountId: accountId,
    setStatus,
  });
}

async function renderSymbolSettings(): Promise<void> {
  const root = document.getElementById('page-symbols');
  if (!root) return;
  await renderSymbolSettingsPage(root);
}

function field(label: string, id: string, value: unknown, type = 'text'): string {
  const safe = value === null || value === undefined ? '' : String(value);
  return `<label class="owl-field"><span>${label}</span><input id="${id}" type="${type}" value="${escapeAttr(safe)}" /></label>`;
}

function escapeAttr(value: string): string {
  return value.replaceAll('&', '&amp;').replaceAll('"', '&quot;').replaceAll('<', '&lt;');
}

function inputValue(id: string): string {
  return (document.getElementById(id) as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement | null)?.value ?? '';
}

function checked(id: string): boolean {
  return (document.getElementById(id) as HTMLInputElement | null)?.checked === true;
}

type FubonUiLoginMode = 'password' | 'apiKey';

function normalizeFubonUiLoginMode(raw: unknown): FubonUiLoginMode {
  return raw === 'apiKey' ? 'apiKey' : 'password';
}

function syncFubonLoginFieldVisibility(): void {
  const mode = normalizeFubonUiLoginMode(inputValue('fubon-mode'));
  document.getElementById('fubon-row-password')?.classList.toggle('owl-hidden', mode === 'apiKey');
  document.getElementById('fubon-row-apiKey')?.classList.toggle('owl-hidden', mode === 'password');
}

async function renderLogin(): Promise<void> {
  const root = document.getElementById('page-login');
  if (!root) return;
  root.innerHTML = `<div class="owl-panel"><div class="owl-muted">載入登入設定…</div></div>`;
  try {
    const brokers = JSON.parse(await getText('/api/settings/brokers')) as BrokerDoc;
    const accounts = JSON.parse(await getText('/api/settings/accounts')) as AccountDoc;
    const manifest = await getJson<Manifest>('/api/settings/manifest');
    if (selectedBrokerIndex >= brokers.brokers.length) selectedBrokerIndex = 0;
    if (selectedAccountIndex >= accounts.accounts.length) selectedAccountIndex = 0;
    const broker = brokers.brokers[selectedBrokerIndex] ?? {};
    const account = accounts.accounts[selectedAccountIndex] ?? {};
    const brokerSelect = brokers.brokers
      .map(
        (b, i) =>
          `<option value="${i}" ${i === selectedBrokerIndex ? 'selected' : ''}>${escapeAttr(String(b.clientId ?? b.adapter ?? `broker-${i + 1}`))}</option>`,
      )
      .join('');
    const accountSelect = accounts.accounts
      .map(
        (a, i) =>
          `<option value="${i}" ${i === selectedAccountIndex ? 'selected' : ''}>${escapeAttr(String(a.displayName ?? a.accountId ?? `account-${i + 1}`))}</option>`,
      )
      .join('');
    const fubon = (broker.fubonAccount as Record<string, unknown> | undefined) ?? {};
    const fubonLoginMode = normalizeFubonUiLoginMode(fubon.loginMode);
    const connectionRef = String(broker.connectionRef ?? '');
    const secrets = connectionRef
      ? await getJson<Record<string, unknown>>(`/api/settings/secrets/${encodeURIComponent(connectionRef)}`)
      : {};
    root.innerHTML = `
      <div class="owl-panel">
        <div class="owl-card owl-login-banner">
          <p class="owl-muted">連線與券商設定建議使用工具列 <strong>經紀商</strong> 對話框（MultiCharts 風格）。下方為進階 JSON 設定。</p>
          <button type="button" class="oac-btn oac-btn--secondary" id="login-open-broker-profiles">開啟經紀商</button>
        </div>
        <div class="owl-card">
          <h2>券商與帳號</h2>
          <div class="owl-grid">
            <label class="owl-field"><span>Broker</span>
              <select id="login-broker-select">${brokerSelect}</select>
            </label>
            <label class="owl-field"><span>帳號</span>
              <select id="login-account-select">${accountSelect}</select>
            </label>
          </div>
          <div class="owl-actions">
            <button type="button" class="oac-btn" id="btn-add-broker">新增 Broker</button>
            <button type="button" class="oac-btn" id="btn-add-account">新增帳號</button>
          </div>
        </div>
        <div class="owl-card">
          <h2>Broker</h2>
          <div class="owl-grid">
            ${field('clientId', 'broker-clientId', broker.clientId)}
            ${field('adapter', 'broker-adapter', broker.adapter)}
            ${field('venue', 'broker-venue', broker.venue)}
            ${field('connectionRef', 'broker-connectionRef', broker.connectionRef)}
            ${field('filledHistoryMaxDays', 'broker-filledHistoryMaxDays', broker.filledHistoryMaxDays, 'number')}
            ${field('reportedOrderRatePerSecond', 'broker-orderRate', broker.reportedOrderRatePerSecond, 'number')}
            ${field('reportedAccountQueryRatePerSecond', 'broker-accountRate', broker.reportedAccountQueryRatePerSecond, 'number')}
          </div>
          <label class="owl-check"><input id="broker-margin" type="checkbox" ${broker.supportsMarginQuery === true ? 'checked' : ''}/> supportsMarginQuery</label>
          <label class="owl-check"><input id="broker-gap" type="checkbox" ${broker.supportsSequenceGapDetection === true ? 'checked' : ''}/> supportsSequenceGapDetection</label>
        </div>
        <div class="owl-card">
          <h2>帳號綁定</h2>
          <div class="owl-grid">
            ${field('accountId', 'acct-accountId', account.accountId)}
            ${field('displayName', 'acct-displayName', account.displayName)}
            ${field('executionClientId', 'acct-executionClientId', account.executionClientId)}
            ${field('dataClientId', 'acct-dataClientId', account.dataClientId)}
            ${field('riskLimitsRef', 'acct-riskLimitsRef', account.riskLimitsRef)}
          </div>
          <label class="owl-check"><input id="acct-live" type="checkbox" ${account.liveTradingEnabled === true ? 'checked' : ''}/> liveTradingEnabled</label>
        </div>
        <div class="owl-card">
          <h2>Fubon 連線</h2>
          <div class="owl-grid">
            <label class="owl-field"><span>登入模式</span>
              <select id="fubon-mode">
                <option value="password" ${fubonLoginMode === 'password' ? 'selected' : ''}>密碼登入</option>
                <option value="apiKey" ${fubonLoginMode === 'apiKey' ? 'selected' : ''}>API Key 登入</option>
              </select>
            </label>
            ${field('帳號', 'fubon-userId', '')}
            <div id="fubon-row-password" class="${fubonLoginMode === 'apiKey' ? 'owl-hidden' : ''}">${field('密碼', 'fubon-password', '', 'password')}</div>
            <div id="fubon-row-apiKey" class="${fubonLoginMode === 'password' ? 'owl-hidden' : ''}">${field('API Key', 'fubon-apiKey', '', 'password')}</div>
            ${field('憑證', 'fubon-certPath', secrets.certPath ?? '')}
            ${field('憑證密碼', 'fubon-certPassword', '', 'password')}
          </div>
          <div class="owl-muted">密鑰已存：帳號 ${secrets.hasUserId ? '是' : '否'} · 密碼 ${secrets.hasPassword ? '是' : '否'} · 憑證密碼 ${secrets.hasCertPassword ? '是' : '否'} · API Key ${secrets.hasApiKey ? '是' : '否'}。空白欄位不會覆寫既有密鑰。</div>
          <div class="owl-actions">
            <button type="button" class="oac-btn" id="btn-browse-cert">選擇憑證檔</button>
            <button type="button" class="oac-btn" id="btn-save-login">儲存登入設定</button>
            <button type="button" class="oac-btn" id="btn-test-conn">測試連線</button>
            <button type="button" class="oac-btn" id="btn-start-live">啟動 Live</button>
            <button type="button" class="oac-btn" id="btn-stop-live">停止</button>
            <button type="button" class="oac-btn" id="btn-start-demo">啟動多帳 demo</button>
          </div>
          <div id="login-msg" class="${manifest.liveReady ? 'owl-ok' : 'owl-error'}">${manifest.liveReady ? 'Live 閘門通過' : manifest.liveErrors.join('\n')}</div>
        </div>
      </div>`;
    const persistLoginFormToDocs = (): void => {
      const bi = Number(inputValue('login-broker-select'));
      const ai = Number(inputValue('login-account-select'));
      if (Number.isFinite(bi)) selectedBrokerIndex = bi;
      if (Number.isFinite(ai)) selectedAccountIndex = ai;
      saveLogin(brokers, accounts, { persistRemote: false });
    };
    document.getElementById('login-broker-select')?.addEventListener('change', () => {
      persistLoginFormToDocs();
      void renderLogin();
    });
    document.getElementById('login-account-select')?.addEventListener('change', () => {
      persistLoginFormToDocs();
      void renderLogin();
    });
    document.getElementById('btn-add-broker')?.addEventListener('click', () => {
      persistLoginFormToDocs();
      brokers.brokers.push({ clientId: `broker-${brokers.brokers.length + 1}` });
      selectedBrokerIndex = brokers.brokers.length - 1;
      void renderLogin();
    });
    document.getElementById('btn-add-account')?.addEventListener('click', () => {
      persistLoginFormToDocs();
      accounts.accounts.push({ accountId: `acct-${accounts.accounts.length + 1}` });
      selectedAccountIndex = accounts.accounts.length - 1;
      void renderLogin();
    });
    document.getElementById('login-open-broker-profiles')?.addEventListener('click', () => {
      void openBrokerProfilesDialog().then(() => refreshAccounts());
    });
    document.getElementById('fubon-mode')?.addEventListener('change', () => syncFubonLoginFieldVisibility());
    syncFubonLoginFieldVisibility();
    document.getElementById('btn-browse-cert')?.addEventListener('click', () => void browseCert());
    document.getElementById('btn-save-login')?.addEventListener('click', () => void saveLogin(brokers, accounts));
    document.getElementById('btn-test-conn')?.addEventListener('click', () => void testConnection());
    document.getElementById('btn-start-live')?.addEventListener('click', () => void startLive(false));
    document.getElementById('btn-stop-live')?.addEventListener('click', () => void stopRuntime());
    document.getElementById('btn-start-demo')?.addEventListener('click', () => void startDemo());
  } catch (err) {
    root.innerHTML = `<div class="owl-panel"><div class="owl-error">${String(err)}</div></div>`;
  }
}

async function browseCert(): Promise<void> {
  const result = await sendJson<{ path?: string | null }>('/api/dialog/open-file', 'POST', {
    title: '選擇 Fubon 憑證',
    filter: 'Certificate (*.pfx;*.p12)|*.pfx;*.p12|All files (*.*)|*.*',
  });
  if (result.path) {
    const input = document.getElementById('fubon-certPath') as HTMLInputElement | null;
    if (input) input.value = result.path;
  }
}

async function saveLogin(
  brokers: BrokerDoc,
  accounts: AccountDoc,
  options?: { persistRemote?: boolean },
): Promise<void> {
  const persistRemote = options?.persistRemote !== false;
  const msg = document.getElementById('login-msg');
  try {
    const bi = Number(inputValue('login-broker-select'));
    const ai = Number(inputValue('login-account-select'));
    if (Number.isFinite(bi)) selectedBrokerIndex = bi;
    if (Number.isFinite(ai)) selectedAccountIndex = ai;
    const broker = { ...(brokers.brokers[selectedBrokerIndex] ?? {}) };
    broker.clientId = inputValue('broker-clientId') || null;
    broker.adapter = inputValue('broker-adapter') || null;
    broker.venue = inputValue('broker-venue') || null;
    broker.connectionRef = inputValue('broker-connectionRef') || null;
    broker.filledHistoryMaxDays = numberOrNull(inputValue('broker-filledHistoryMaxDays'));
    broker.reportedOrderRatePerSecond = numberOrNull(inputValue('broker-orderRate'));
    broker.reportedAccountQueryRatePerSecond = numberOrNull(inputValue('broker-accountRate'));
    broker.supportsMarginQuery = checked('broker-margin');
    broker.supportsSequenceGapDetection = checked('broker-gap');
    const loginMode = normalizeFubonUiLoginMode(inputValue('fubon-mode'));
    broker.fubonAccount = {
      loginMode,
    };
    if (!brokers.brokers[selectedBrokerIndex]) {
      brokers.brokers[selectedBrokerIndex] = broker;
    } else {
      brokers.brokers[selectedBrokerIndex] = broker;
    }
    const account = { ...(accounts.accounts[selectedAccountIndex] ?? {}) };
    account.accountId = inputValue('acct-accountId') || null;
    account.displayName = inputValue('acct-displayName') || null;
    account.executionClientId = inputValue('acct-executionClientId') || null;
    account.dataClientId = inputValue('acct-dataClientId') || null;
    account.riskLimitsRef = inputValue('acct-riskLimitsRef') || null;
    account.liveTradingEnabled = checked('acct-live');
    accounts.accounts[selectedAccountIndex] = account;
    if (!persistRemote) {
      return;
    }
    await putText('/api/settings/brokers', JSON.stringify(brokers, null, 2));
    await putText('/api/settings/accounts', JSON.stringify(accounts, null, 2));
    const connectionRef = String(broker.connectionRef ?? '');
    if (connectionRef) {
      const secrets: Record<string, string> = {};
      assignIfPresent(secrets, 'userId', inputValue('fubon-userId'));
      assignIfPresent(secrets, 'certPath', inputValue('fubon-certPath'));
      assignIfPresent(secrets, 'certPassword', inputValue('fubon-certPassword'));
      if (loginMode === 'password') {
        assignIfPresent(secrets, 'password', inputValue('fubon-password'));
      } else {
        assignIfPresent(secrets, 'apiKey', inputValue('fubon-apiKey'));
      }
      if (Object.keys(secrets).length > 0) {
        await sendJson(`/api/settings/secrets/${encodeURIComponent(connectionRef)}`, 'PUT', secrets);
      }
    }
    if (msg) {
      msg.className = 'owl-ok';
      msg.textContent = '登入設定已儲存';
    }
    setStatus('登入設定已儲存');
    await refreshAccounts();
  } catch (err) {
    if (msg) {
      msg.className = 'owl-error';
      msg.textContent = String(err);
    }
  }
}

function assignIfPresent(target: Record<string, string>, key: string, value: string): void {
  if (value) target[key] = value;
}

function numberOrNull(value: string): number | null {
  if (!value) return null;
  const n = Number(value);
  return Number.isFinite(n) ? n : null;
}

async function testConnection(): Promise<void> {
  const msg = document.getElementById('login-msg');
  try {
    const res = await sendJson<{ ok: boolean, accounts?: { displaySummary: string }[] }>('/api/runtime/live/test-connection', 'POST', { connectionRef: inputValue('broker-connectionRef') });
    if (msg) {
      msg.className = 'owl-ok';
      const summaries = res.accounts?.map(a => a.displaySummary).join(', ') ?? '';
      msg.textContent = summaries ? `測試連線成功 (Accounts: ${summaries})` : '測試連線成功';
    }
    await refreshAccounts();
  } catch (err) {
    if (msg) {
      msg.className = 'owl-error';
      msg.textContent = String(err);
    }
  }
}

async function startLive(useSamplePaths: boolean): Promise<void> {
  const msg = document.getElementById('login-msg') ?? document.getElementById('system-msg');
  try {
    await sendJson('/api/runtime/live/start', 'POST', { useSamplePaths });
    setStatus('Live 已啟動');
    await refreshAccounts();
    if (msg) {
      msg.className = 'owl-ok';
      msg.textContent = 'Live 已啟動';
    }
  } catch (err) {
    if (msg) {
      msg.className = 'owl-error';
      msg.textContent = String(err);
    }
    setStatus(String(err));
  }
}

async function startDemo(): Promise<void> {
  try {
    await sendJson('/api/runtime/demo/start', 'POST', {});
    setStatus('多帳 demo 已啟動');
    await refreshAccounts();
  } catch (err) {
    setStatus(String(err));
  }
}

async function stopRuntime(): Promise<void> {
  try {
    await sendJson('/api/runtime/stop', 'POST', {});
    setStatus('Runtime 已停止');
    await refreshAccounts();
  } catch (err) {
    setStatus(String(err));
  }
}

async function renderBacktest(): Promise<void> {
  const root = document.getElementById('page-backtest');
  if (!root) return;
  await renderBacktestHub(root, setStatus);
}

type DirectoryRow = {
  instrumentId: string;
  assetClass: string | number;
  brokerSymbol: string;
  name: string;
  product?: string | null;
  contractMonth?: string | null;
  strikePrice?: number | null;
  callPut?: string | null;
  exchange?: string | null;
  endDate?: string | null;
  continuous?: boolean;
};

type LocalRow = DirectoryRow & {
  verified?: boolean;
  tick?: { coveredDayCount?: number; minDay?: string | null; maxDay?: string | null };
  oneMinute?: { coveredDayCount?: number; minDay?: string | null; maxDay?: string | null };
  oneDay?: { coveredDayCount?: number; minDay?: string | null; maxDay?: string | null };
};

type QuoteStatus = {
  quoteSessionActive: boolean;
  tradingRuntimeActive: boolean;
  historyApiCalls: number;
};

function assetClassLabel(value: string | number): string {
  const raw = String(value).toLowerCase();
  if (raw === '2' || raw === 'option') return 'option';
  if (raw === '3' || raw === 'stock') return 'stock';
  return 'future';
}

function coverageText(row?: { coveredDayCount?: number; minDay?: string | null; maxDay?: string | null }): string {
  if (!row || !row.coveredDayCount) return '尚未回補';
  return `${row.coveredDayCount} 日 ${row.minDay ?? ''}–${row.maxDay ?? ''}`;
}

async function renderInstruments(): Promise<void> {
  const root = document.getElementById('page-instruments');
  if (!root) return;
  try {
    const doc = JSON.parse(await getText('/api/settings/instruments')) as InstrumentsDoc;
    const products = doc.products ?? [];
    if (selectedProductIndex >= products.length) selectedProductIndex = 0;
    const product = products[selectedProductIndex] ?? {};
    const ticks = Array.isArray(product.tickTable) ? JSON.stringify(product.tickTable, null, 2) : '[]';
    const sessions = product.sessions ? JSON.stringify(product.sessions, null, 2) : '{}';
    const brokerSymbols = (product.brokerSymbols as Record<string, unknown> | undefined) ?? {};
    const rollover = (product.rolloverRule as Record<string, unknown> | undefined) ?? {};
    const maxQty = product.maxOrderQty ? JSON.stringify(product.maxOrderQty, null, 2) : '{}';
    const brokers = JSON.parse(await getText('/api/settings/brokers')) as BrokerDoc;
    const connectionRef = String(brokers.brokers[0]?.connectionRef ?? '');
    let quote: QuoteStatus = { quoteSessionActive: false, tradingRuntimeActive: false, historyApiCalls: 0 };
    try {
      quote = await getJson<QuoteStatus>('/api/marketdata/status');
    } catch {
      // Desktop market-data API is unavailable on non-desktop hosts.
    }
    const local = await getJson<{ instruments: LocalRow[] }>('/api/instruments/local').catch(() => ({ instruments: [] as LocalRow[] }));
    if (selectedLocalIndex >= local.instruments.length) selectedLocalIndex = 0;
    const selectedLocal = local.instruments[selectedLocalIndex];
    root.innerHTML = `
      <div class="owl-panel">
        <div class="owl-card">
          <h2>看盤連線</h2>
          <div class="owl-muted">只登入富邦行情，不會啟動 Live。connectionRef：${escapeAttr(connectionRef || '未設定')}</div>
          <div class="owl-muted">行情 session：${quote.quoteSessionActive ? '已連線' : '未連線'} · Live：${quote.tradingRuntimeActive ? '執行中' : '未啟動'} · 歷史 API：${quote.historyApiCalls}</div>
          <div class="owl-actions">
            <button type="button" class="oac-btn" id="btn-quote-start">啟動看盤</button>
            <button type="button" class="oac-btn" id="btn-quote-stop">停止看盤</button>
          </div>
          <div id="quote-msg" class="owl-muted"></div>
        </div>
        <div class="owl-card">
          <h2>富邦商品目錄</h2>
          <div class="owl-grid">
            <label class="owl-field"><span>資產類別</span>
              <select id="remote-asset">
                <option value="future" ${remoteAssetClass === 'future' ? 'selected' : ''}>期貨</option>
                <option value="option" ${remoteAssetClass === 'option' ? 'selected' : ''}>選擇權</option>
                <option value="stock" ${remoteAssetClass === 'stock' ? 'selected' : ''}>證券</option>
              </select>
            </label>
            ${field('搜尋', 'remote-q', '')}
          </div>
          <div class="owl-actions">
            <button type="button" class="oac-btn" id="btn-remote-load">抓取商品列表</button>
            <button type="button" class="oac-btn" id="btn-remote-adopt">加入本機</button>
          </div>
          <div id="remote-list" class="owl-muted">尚未載入遠端目錄。</div>
        </div>
        <div class="owl-card">
          <h2>本機商品與回補</h2>
          <table class="owl-table">
            <thead><tr><th>代碼</th><th>名稱</th><th>類別</th><th>Tick</th><th>1分K</th><th>日K</th></tr></thead>
            <tbody>
              ${local.instruments.map((row, i) => `
                <tr data-local-idx="${i}" class="${i === selectedLocalIndex ? 'is-selected' : ''}">
                  <td>${escapeAttr(row.instrumentId)}</td>
                  <td>${escapeAttr(row.name)}</td>
                  <td>${escapeAttr(assetClassLabel(row.assetClass))}</td>
                  <td>${coverageText(row.tick)}</td>
                  <td>${coverageText(row.oneMinute)}</td>
                  <td>${coverageText(row.oneDay)}</td>
                </tr>`).join('')}
            </tbody>
          </table>
          <div class="owl-grid">
            ${field('商品', 'bf-instrument', selectedLocal?.instrumentId ?? '')}
            <label class="owl-field"><span>種類</span>
              <select id="bf-kind">
                <option value="1m">1分K</option>
                <option value="1d">日K</option>
                <option value="tick">Tick</option>
              </select>
            </label>
            ${field('起日', 'bf-from', '', 'date')}
            ${field('迄日', 'bf-to', '', 'date')}
            <label class="owl-field"><span>盤別</span>
              <select id="bf-session">
                <option value="regular">日盤</option>
                <option value="afterhours">夜盤</option>
              </select>
            </label>
          </div>
          <div class="owl-actions">
            <button type="button" class="oac-btn" id="btn-backfill">回補並存 parquet</button>
            <button type="button" class="oac-btn" id="btn-open-chart">開啟線圖</button>
          </div>
          <div class="owl-muted">證券與選擇權可看盤與存檔；下單須等 REQ-013 核准。連續月不會寫入回測權威 parquet。</div>
          <div id="backfill-msg" class="owl-muted"></div>
        </div>
        <div class="owl-card">
          <h2>商品 overlay</h2>
          <div class="owl-muted">只寫入本機設定目錄，不會覆寫 repo 內 instruments.taifex.json。</div>
          <div class="owl-actions">
            <button type="button" class="oac-btn" id="btn-import-template">匯入範本</button>
            <button type="button" class="oac-btn" id="btn-save-inst">儲存商品</button>
          </div>
          <div class="owl-list" id="product-list">
            ${products.map((p, i) => `<button type="button" class="oac-btn" data-idx="${i}">${String(p.productCode ?? i)} ${String(p.name ?? '')}</button>`).join('')}
          </div>
        </div>
        <div class="owl-card">
          <h2>產品 ${String(product.productCode ?? '')}</h2>
          <div class="owl-grid">
            ${field('productCode', 'p-code', product.productCode)}
            ${field('name', 'p-name', product.name)}
            ${field('multiplier', 'p-mult', product.multiplier, 'number')}
            ${field('currency', 'p-ccy', product.currency)}
            ${field('effectiveDate', 'p-effective', product.effectiveDate)}
            ${field('rollover kind', 'p-roll-kind', rollover.kind)}
            ${field('tradingDaysBeforeExpiry', 'p-roll-days', rollover.tradingDaysBeforeExpiry, 'number')}
            ${field('brokerSymbols.order', 'p-sym-order', brokerSymbols.order)}
            ${field('brokerSymbols.marketData', 'p-sym-md', brokerSymbols.marketData)}
            ${field('brokerSymbols.position', 'p-sym-pos', brokerSymbols.position)}
            ${field('brokerSymbols.report', 'p-sym-rpt', brokerSymbols.report)}
          </div>
          <label class="owl-check"><input id="p-verified" type="checkbox" ${product.verified === true ? 'checked' : ''}/> verified</label>
          <div id="verified-warn" class="owl-warn ${product.verified === true ? '' : 'owl-hidden'}">將 verified 設為 true 前，需有紙上測試證據（REQ-000）。</div>
          <label class="owl-field"><span>tickTable JSON</span><textarea id="p-ticks">${escapeAttr(ticks)}</textarea></label>
          <label class="owl-field"><span>sessions JSON</span><textarea id="p-sessions">${escapeAttr(sessions)}</textarea></label>
          <label class="owl-field"><span>maxOrderQty JSON</span><textarea id="p-maxqty">${escapeAttr(maxQty)}</textarea></label>
          <label class="owl-field"><span>進階 JSON（完整檔）</span><textarea id="p-advanced">${escapeAttr(JSON.stringify(doc, null, 2))}</textarea></label>
          <div id="inst-msg" class="owl-muted"></div>
        </div>
      </div>`;
    document.getElementById('btn-quote-start')?.addEventListener('click', () => void startQuoteSession(connectionRef));
    document.getElementById('btn-quote-stop')?.addEventListener('click', () => void stopQuoteSession());
    document.getElementById('btn-remote-load')?.addEventListener('click', () => void loadRemoteDirectory());
    document.getElementById('btn-remote-adopt')?.addEventListener('click', () => void adoptRemote());
    document.getElementById('btn-backfill')?.addEventListener('click', () => void runBackfill());
    document.getElementById('btn-open-chart')?.addEventListener('click', () => openSelectedChart(selectedLocal));
    document.querySelectorAll<HTMLTableRowElement>('[data-local-idx]').forEach((row) => {
      row.addEventListener('click', () => {
        selectedLocalIndex = Number(row.dataset.localIdx ?? '0');
        void renderInstruments();
      });
    });
    document.getElementById('btn-import-template')?.addEventListener('click', () => void importTemplate());
    document.getElementById('btn-save-inst')?.addEventListener('click', () => void saveInstruments(doc));
    document.getElementById('p-verified')?.addEventListener('change', () => {
      document.getElementById('verified-warn')?.classList.toggle('owl-hidden', !checked('p-verified'));
    });
    document.querySelectorAll<HTMLButtonElement>('#product-list button').forEach((btn) => {
      btn.addEventListener('click', () => {
        selectedProductIndex = Number(btn.dataset.idx ?? '0');
        void renderInstruments();
      });
    });
  } catch (err) {
    root.innerHTML = `<div class="owl-panel"><div class="owl-error">${String(err)}</div></div>`;
  }
}

let remoteRows: DirectoryRow[] = [];

async function startQuoteSession(connectionRef: string): Promise<void> {
  const msg = document.getElementById('quote-msg');
  try {
    if (!connectionRef) throw new Error('請先在登入頁設定 connectionRef');
    await sendJson('/api/marketdata/session/start', 'POST', { connectionRef });
    await renderInstruments();
  } catch (err) {
    if (msg) {
      msg.className = 'owl-error';
      msg.textContent = String(err);
    }
  }
}

async function stopQuoteSession(): Promise<void> {
  await sendJson('/api/marketdata/session/stop', 'POST', {});
  await renderInstruments();
}

async function loadRemoteDirectory(): Promise<void> {
  const list = document.getElementById('remote-list');
  try {
    remoteAssetClass = (inputValue('remote-asset') as 'future' | 'option' | 'stock') || 'future';
    const params = new URLSearchParams({ assetClass: remoteAssetClass, q: inputValue('remote-q') });
    const payload = await getJson<{ instruments: DirectoryRow[] }>(`/api/instruments/remote?${params.toString()}`);
    remoteRows = payload.instruments ?? [];
    if (selectedRemoteIndex >= remoteRows.length) selectedRemoteIndex = 0;
    if (list) {
      list.className = '';
      list.innerHTML = `
        <table class="owl-table">
          <thead><tr><th>代碼</th><th>名稱</th><th>商品</th><th>月份</th><th>交易所</th></tr></thead>
          <tbody>
            ${remoteRows.map((row, i) => `
              <tr data-remote-idx="${i}" class="${i === selectedRemoteIndex ? 'is-selected' : ''}">
                <td>${escapeAttr(row.instrumentId)}</td>
                <td>${escapeAttr(row.name)}</td>
                <td>${escapeAttr(row.product ?? '')}</td>
                <td>${escapeAttr(row.contractMonth ?? '')}</td>
                <td>${escapeAttr(row.exchange ?? '')}</td>
              </tr>`).join('')}
          </tbody>
        </table>`;
      list.querySelectorAll<HTMLTableRowElement>('[data-remote-idx]').forEach((row) => {
        row.addEventListener('click', () => {
          selectedRemoteIndex = Number(row.dataset.remoteIdx ?? '0');
          list.querySelectorAll('tr').forEach((tr) => tr.classList.remove('is-selected'));
          row.classList.add('is-selected');
        });
      });
    }
  } catch (err) {
    if (list) {
      list.className = 'owl-error';
      list.textContent = String(err);
    }
  }
}

async function adoptRemote(): Promise<void> {
  const row = remoteRows[selectedRemoteIndex];
  if (!row) throw new Error('請先選擇遠端商品');
  await sendJson('/api/instruments/adopt', 'POST', row);
  await renderInstruments();
}

async function runBackfill(): Promise<void> {
  const msg = document.getElementById('backfill-msg');
  try {
    const status = await sendJson<Record<string, unknown>>('/api/marketdata/backfill', 'POST', {
      instrumentId: inputValue('bf-instrument'),
      kind: inputValue('bf-kind'),
      fromTaipei: inputValue('bf-from'),
      toTaipei: inputValue('bf-to'),
      session: inputValue('bf-session'),
    });
    if (msg) {
      msg.className = 'owl-ok';
      msg.textContent = JSON.stringify(status);
    }
    await renderInstruments();
  } catch (err) {
    if (msg) {
      msg.className = 'owl-error';
      msg.textContent = String(err);
    }
  }
}

function openSelectedChart(row?: LocalRow): void {
  if (!row) return;
  chartSymbol = row.instrumentId;
  chartExchange = row.exchange || (assetClassLabel(row.assetClass) === 'stock' ? 'TWSE' : 'TAIFEX');
  chartInterval = '1m';
  chartSession = 'regular';
  applyChartSessionGlobal();
  chartDisplayName = (row.name ?? '').trim();
  if (chartDestroy) chartDestroy();
  showPage('chart');
  void refreshChartSymbolMeta(row.name);
}

function chartOrderQty(): number {
  const raw = (document.getElementById('oe-qty') as HTMLInputElement | null)?.value;
  const n = Number(raw);
  return Number.isFinite(n) && n > 0 ? Math.floor(n) : 1;
}

function setChartOrderQty(qty: number): void {
  const input = document.getElementById('oe-qty') as HTMLInputElement | null;
  if (input) input.value = String(qty);
}

function readOrderDefaults(): ChartOrderDefaults {
  const tif = (document.getElementById('oe-tif') as HTMLSelectElement | null)?.value ?? 'DAY';
  return {
    sessionOverride: (document.getElementById('oe-session') as HTMLSelectElement | null)?.value,
    futOptOrderType: (document.getElementById('oe-ordertype') as HTMLSelectElement | null)?.value,
    timeInForce: tif === 'DAY' ? 'DAY' : tif === 'IOC' ? 'IOC' : 'FOK',
    stockLotKind: (document.getElementById('oe-stock-lot') as HTMLSelectElement | null)?.value,
  };
}

function chartWorkspaceRoot(): HTMLElement {
  return (document.getElementById('chart-workspace') as HTMLElement | null) ?? document.body;
}

function applyChartSessionGlobal(): void {
  (globalThis as { __OWL_CHART_SESSION__?: string }).__OWL_CHART_SESSION__ = chartSession;
}

async function refreshChartSymbolMeta(displayNameHint?: string | null): Promise<void> {
  const meta = await resolveChartSymbolMeta(chartSymbol, chartExchange);
  chartSymbol = meta.symbol || chartSymbol;
  chartExchange = meta.exchange || chartExchange;
  chartDisplayName = mergeDisplayNameHint(meta.displayName, displayNameHint);
  chartSymbolDisplayUi?.update();
  chartTradingUi?.syncSymbolMeta();
}

async function importTemplate(): Promise<void> {
  if (!globalThis.confirm('以 repo 範本覆蓋本機商品草稿？')) return;
  await sendJson('/api/settings/instruments/import-template', 'POST', {});
  await renderInstruments();
}

async function saveInstruments(doc: InstrumentsDoc): Promise<void> {
  const msg = document.getElementById('inst-msg');
  try {
    const advanced = inputValue('p-advanced').trim();
    let next = doc;
    if (advanced) {
      next = JSON.parse(advanced) as InstrumentsDoc;
    }
    const products = next.products ?? [];
    const product = { ...(products[selectedProductIndex] ?? {}) };
    product.productCode = inputValue('p-code');
    product.name = inputValue('p-name');
    product.multiplier = Number(inputValue('p-mult'));
    product.currency = inputValue('p-ccy');
    product.effectiveDate = inputValue('p-effective');
    product.verified = checked('p-verified');
    product.tickTable = JSON.parse(inputValue('p-ticks') || '[]');
    product.sessions = JSON.parse(inputValue('p-sessions') || '{}');
    product.maxOrderQty = JSON.parse(inputValue('p-maxqty') || '{}');
    product.rolloverRule = {
      kind: inputValue('p-roll-kind'),
      tradingDaysBeforeExpiry: Number(inputValue('p-roll-days')),
    };
    product.brokerSymbols = {
      order: inputValue('p-sym-order') || null,
      marketData: inputValue('p-sym-md') || null,
      position: inputValue('p-sym-pos') || null,
      report: inputValue('p-sym-rpt') || null,
    };
    products[selectedProductIndex] = product;
    next.products = products;
    await putText('/api/settings/instruments', JSON.stringify(next, null, 2));
    if (msg) {
      msg.className = 'owl-ok';
      msg.textContent = '商品 overlay 已儲存';
    }
  } catch (err) {
    if (msg) {
      msg.className = 'owl-error';
      msg.textContent = String(err);
    }
  }
}

async function refreshKillSwitchBanner(): Promise<void> {
  const stateEl = document.getElementById('kill-switch-state');
  const btn = document.getElementById('btn-kill-switch');
  try {
    const risk = await getJson<{ killSwitch?: { tripped?: boolean; reason?: string } }>('/api/risk/status');
    const tripped = risk.killSwitch?.tripped === true;
    if (stateEl) {
      stateEl.textContent = tripped ? `Kill Switch：已觸發 — ${risk.killSwitch?.reason ?? ''}` : 'Kill Switch：待命中';
    }
    btn?.classList.toggle('owl-armed', tripped);
  } catch {
    if (stateEl) stateEl.textContent = '';
  }
}

async function triggerKillSwitchAction(): Promise<void> {
  try {
    const risk = await getJson<{ killSwitch?: { tripped?: boolean } }>('/api/risk/status');
    const tripped = risk.killSwitch?.tripped === true;
  const ok = tripped
    ? globalThis.confirm('確定要重置 Kill Switch 並恢復允許下單？')
    : globalThis.confirm('確定觸發緊急全平？將取消掛單並依風控設定送出平倉 IOC 單。');
    if (!ok) return;
    await sendJson('/api/risk/kill-switch', 'POST', {
      action: tripped ? 'reset' : 'trip',
      reason: 'Desktop manual kill switch',
    });
    await refreshKillSwitchBanner();
    setStatus(tripped ? 'Kill Switch 已重置' : 'Kill Switch 已觸發');
  } catch (err) {
    setStatus(String(err));
  }
}

async function renderSystem(): Promise<void> {
  const root = document.getElementById('page-system');
  if (!root) return;
  try {
    const alerts = await getJson<Record<string, unknown>>('/api/alerts/settings').catch(() => ({}));
    const runtime = await getText('/api/settings/runtime');
    const catalog = await getText('/api/settings/catalog');
    const risk = await getText('/api/settings/risk');
    const recon = await getText('/api/settings/reconciliation');
    const manifest = await getJson<Manifest>('/api/settings/manifest');
    const status = await getJson<Record<string, unknown>>('/api/runtime/status');
    const profiles = await getJson<{ profiles: Array<{ profileId: string }> }>('/api/catalog/import-profiles');
    const runtimeDoc = JSON.parse(runtime) as Record<string, unknown>;
    const catalogDoc = JSON.parse(catalog) as Record<string, unknown>;
    const riskDoc = JSON.parse(risk) as Record<string, unknown>;
    root.innerHTML = `
      <div class="owl-panel">
        <div class="owl-card">
          <h2>系統設定</h2>
          <div class="owl-muted">本機目錄：${manifest.rootDirectory}</div>
          <div class="owl-muted">Runtime：${String(status.statusText ?? '')} · active=${String(status.runtimeActive)}</div>
          <div class="owl-sys-tabs">
            <button type="button" class="oac-btn owl-sys-tab" data-sys-tab="form" aria-pressed="true">結構化表單</button>
            <button type="button" class="oac-btn owl-sys-tab" data-sys-tab="json" aria-pressed="false">進階 JSON 檢視</button>
          </div>
          <div id="sys-form-panel" class="owl-sys-form">
            <div class="owl-grid">
              ${field('資料目錄 (catalog.rootDirectory)', 'sys-data-dir', catalogDoc.rootDirectory)}
              ${field('商品設定路徑', 'sys-instruments-path', catalogDoc.instrumentsConfigPath)}
              ${field('最大日損 TWD (risk.maxDailyLossTwd)', 'sys-max-daily-loss', riskDoc.maxDailyLossTwd)}
              ${field('單筆最大口數 (maxOrderLots)', 'sys-max-order', riskDoc.maxOrderLots)}
              ${field('最大淨部位口數 (maxNetPositionLots)', 'sys-max-net', riskDoc.maxNetPositionLots)}
              <label class="owl-field"><span>預設圖表盤別</span>
                <select id="sys-default-session">
                  <option value="regular">日盤</option>
                  <option value="afterhours">夜盤</option>
                  <option value="both">全盤</option>
                </select>
              </label>
              ${field('Bar 時間戳慣例', 'sys-bar-ts', runtimeDoc.barTimestampConvention)}
            </div>
          </div>
          <div id="sys-json-panel" class="owl-hidden">
            <label class="owl-field"><span>runtime.json</span><textarea id="sys-runtime">${escapeAttr(runtime)}</textarea></label>
            <label class="owl-field"><span>catalog.json</span><textarea id="sys-catalog">${escapeAttr(catalog)}</textarea></label>
            <label class="owl-field"><span>risk.limits.json</span><textarea id="sys-risk">${escapeAttr(risk)}</textarea></label>
            <label class="owl-field"><span>execution-reconciliation.json</span><textarea id="sys-recon">${escapeAttr(recon)}</textarea></label>
          </div>
          <div class="owl-actions">
            <button type="button" class="oac-btn" id="btn-browse-catalog">瀏覽 data 目錄</button>
            <button type="button" class="oac-btn" id="btn-save-sys">儲存系統設定</button>
            <button type="button" class="oac-btn" id="btn-sample-live">使用 sample 啟動 Fubon Live</button>
            <button type="button" class="oac-btn" id="btn-local-live">使用本機設定啟動 Live</button>
            <button type="button" class="oac-btn" id="btn-sys-demo">啟動多帳 demo</button>
            <button type="button" class="oac-btn" id="btn-sys-stop">停止 runtime</button>
          </div>
          <div id="system-msg" class="${manifest.liveReady ? 'owl-ok' : 'owl-error'}">${manifest.liveReady ? 'Live 閘門通過' : manifest.liveErrors.join('\n')}</div>
        </div>
        <div class="owl-card">
          <h2>告警通知設定</h2>
          <p class="owl-muted">設定 Telegram／LINE／Email 告警（交易執行緒不會等待通知送達）。</p>
          <div class="owl-grid">
            <label class="owl-check"><input type="checkbox" id="alert-tg-enabled" ${alerts.telegram && (alerts.telegram as { enabled?: boolean }).enabled ? 'checked' : ''}/> Telegram</label>
            ${field('Telegram Bot Token', 'alert-tg-token', (alerts.telegram as { botToken?: string } | undefined)?.botToken ?? '')}
            ${field('Telegram Chat ID', 'alert-tg-chat', (alerts.telegram as { chatId?: string } | undefined)?.chatId ?? '')}
            <label class="owl-check"><input type="checkbox" id="alert-line-enabled" ${alerts.line && (alerts.line as { enabled?: boolean }).enabled ? 'checked' : ''}/> LINE</label>
            ${field('LINE Channel Access Token', 'alert-line-token', (alerts.line as { channelAccessToken?: string } | undefined)?.channelAccessToken ?? '')}
            ${field('LINE Target ID', 'alert-line-target', (alerts.line as { targetId?: string } | undefined)?.targetId ?? '')}
            <label class="owl-check"><input type="checkbox" id="alert-email-enabled" ${alerts.email && (alerts.email as { enabled?: boolean }).enabled ? 'checked' : ''}/> Email SMTP</label>
            ${field('SMTP Host', 'alert-smtp-host', (alerts.email as { host?: string } | undefined)?.host ?? '')}
            ${field('SMTP Port', 'alert-smtp-port', (alerts.email as { port?: number } | undefined)?.port ?? 587)}
            ${field('SMTP From', 'alert-smtp-from', (alerts.email as { from?: string } | undefined)?.from ?? '')}
            ${field('SMTP To', 'alert-smtp-to', (alerts.email as { to?: string } | undefined)?.to ?? '')}
          </div>
          <div class="owl-actions">
            <button type="button" class="oac-btn" id="btn-save-alerts">儲存告警設定</button>
            <button type="button" class="oac-btn" id="btn-test-alert">發送測試告警</button>
          </div>
        </div>
        <div class="owl-card">
          <h2>Catalog 匯入</h2>
          <div class="owl-grid">
            <label class="owl-field"><span>Profile</span>
              <select id="imp-profile">${profiles.profiles.map((p) => `<option value="${escapeAttr(p.profileId)}">${escapeAttr(p.profileId)}</option>`).join('')}</select>
            </label>
            ${field('Instrument', 'imp-instrument', 'TX')}
            ${field('來源檔', 'imp-source', '')}
          </div>
          <div class="owl-actions">
            <button type="button" class="oac-btn" id="btn-browse-import">選擇來源檔</button>
            <button type="button" class="oac-btn" id="btn-run-import">執行匯入</button>
          </div>
          <pre id="imp-result" class="owl-muted"></pre>
        </div>
      </div>`;
    const sessionSelect = document.getElementById('sys-default-session') as HTMLSelectElement | null;
    if (sessionSelect) sessionSelect.value = chartSession;
    document.querySelectorAll<HTMLButtonElement>('.owl-sys-tab').forEach((btn) => {
      btn.addEventListener('click', () => {
        const tab = btn.dataset.sysTab ?? 'form';
        document.querySelectorAll<HTMLButtonElement>('.owl-sys-tab').forEach((b) => {
          b.setAttribute('aria-pressed', b.dataset.sysTab === tab ? 'true' : 'false');
        });
        document.getElementById('sys-form-panel')?.classList.toggle('owl-hidden', tab !== 'form');
        document.getElementById('sys-json-panel')?.classList.toggle('owl-hidden', tab !== 'json');
      });
    });
    document.getElementById('btn-save-sys')?.addEventListener('click', () => void saveSystem());
    document.getElementById('btn-browse-catalog')?.addEventListener('click', () => void browseCatalogDir());
    document.getElementById('btn-sample-live')?.addEventListener('click', () => void startLive(true));
    document.getElementById('btn-local-live')?.addEventListener('click', () => void startLive(false));
    document.getElementById('btn-sys-demo')?.addEventListener('click', () => void startDemo());
    document.getElementById('btn-sys-stop')?.addEventListener('click', () => void stopRuntime());
    document.getElementById('btn-browse-import')?.addEventListener('click', () => void browseImport());
    document.getElementById('btn-run-import')?.addEventListener('click', () => void runImport());
    document.getElementById('btn-save-alerts')?.addEventListener('click', () => void saveAlertSettings());
    document.getElementById('btn-test-alert')?.addEventListener('click', () => void sendJson('/api/alerts/test', 'POST', {}));
  } catch (err) {
    root.innerHTML = `<div class="owl-panel"><div class="owl-error">${String(err)}</div></div>`;
  }
}

async function saveAlertSettings(): Promise<void> {
  const body = {
    version: '1',
    minimumSeverity: 'Warning',
    telegram: {
      enabled: checked('alert-tg-enabled'),
      botToken: inputValue('alert-tg-token'),
      chatId: inputValue('alert-tg-chat'),
    },
    line: {
      enabled: checked('alert-line-enabled'),
      channelAccessToken: inputValue('alert-line-token'),
      targetId: inputValue('alert-line-target'),
    },
    email: {
      enabled: checked('alert-email-enabled'),
      host: inputValue('alert-smtp-host'),
      port: Number(inputValue('alert-smtp-port')) || 587,
      from: inputValue('alert-smtp-from'),
      to: inputValue('alert-smtp-to'),
      enableSsl: true,
    },
  };
  await sendJson('/api/alerts/settings', 'PUT', body);
  setStatus('告警設定已儲存');
}

async function saveSystem(): Promise<void> {
  const msg = document.getElementById('system-msg');
  try {
    const runtimeDoc = JSON.parse(inputValue('sys-runtime') || '{}') as Record<string, unknown>;
    const catalogDoc = JSON.parse(inputValue('sys-catalog') || '{}') as Record<string, unknown>;
    const riskDoc = JSON.parse(inputValue('sys-risk') || '{}') as Record<string, unknown>;
    runtimeDoc.barTimestampConvention = inputValue('sys-bar-ts') || runtimeDoc.barTimestampConvention;
    catalogDoc.rootDirectory = inputValue('sys-data-dir') || catalogDoc.rootDirectory;
    catalogDoc.instrumentsConfigPath = inputValue('sys-instruments-path') || catalogDoc.instrumentsConfigPath;
    riskDoc.maxDailyLossTwd = numberOrNull(inputValue('sys-max-daily-loss')) ?? riskDoc.maxDailyLossTwd;
    riskDoc.maxOrderLots = numberOrNull(inputValue('sys-max-order')) ?? riskDoc.maxOrderLots;
    riskDoc.maxNetPositionLots = numberOrNull(inputValue('sys-max-net')) ?? riskDoc.maxNetPositionLots;
    chartSession = inputValue('sys-default-session') || chartSession;
    applyChartSessionGlobal();
    await putText('/api/settings/runtime', JSON.stringify(runtimeDoc, null, 2));
    await putText('/api/settings/catalog', JSON.stringify(catalogDoc, null, 2));
    await putText('/api/settings/risk', JSON.stringify(riskDoc, null, 2));
    await putText('/api/settings/reconciliation', inputValue('sys-recon'));
    if (msg) {
      msg.className = 'owl-ok';
      msg.textContent = '系統設定已儲存';
    }
  } catch (err) {
    if (msg) {
      msg.className = 'owl-error';
      msg.textContent = String(err);
    }
  }
}

async function browseCatalogDir(): Promise<void> {
  const result = await sendJson<{ path?: string | null }>('/api/dialog/open-file', 'POST', {
    title: '選擇 catalog 目錄',
    kind: 'folder',
  });
  if (!result.path) return;
  const catalog = JSON.parse(inputValue('sys-catalog')) as Record<string, unknown>;
  catalog.rootDirectory = result.path;
  const area = document.getElementById('sys-catalog') as HTMLTextAreaElement | null;
  if (area) area.value = JSON.stringify(catalog, null, 2);
}

async function browseImport(): Promise<void> {
  const result = await sendJson<{ path?: string | null }>('/api/dialog/open-file', 'POST', {
    title: '選擇匯入來源',
    filter: 'Text and CSV files (*.csv;*.txt)|*.csv;*.txt|All files (*.*)|*.*',
  });
  if (result.path) {
    const input = document.getElementById('imp-source') as HTMLInputElement | null;
    if (input) input.value = result.path;
  }
}

async function runImport(): Promise<void> {
  const resultEl = document.getElementById('imp-result');
  try {
    const result = await sendJson('/api/catalog/import', 'POST', {
      profileId: inputValue('imp-profile'),
      instrumentId: inputValue('imp-instrument'),
      sourceFilePath: inputValue('imp-source'),
    });
    if (resultEl) resultEl.textContent = JSON.stringify(result, null, 2);
  } catch (err) {
    if (resultEl) resultEl.textContent = String(err);
  }
}

async function refreshAccounts(): Promise<void> {
  const select = document.getElementById('chart-account') as HTMLSelectElement | null;
  if (!select) return;
  const status = await getJson<{ selectedAccountId?: string | null }>('/api/runtime/status');
  const payload = await getJson<{ accounts: RuntimeAccountItem[] }>('/api/runtime/accounts');
  const previous = (globalThis as { __OWL_CHART_ACCOUNT__?: string }).__OWL_CHART_ACCOUNT__ ?? '';
  const selected = populateAccountSelect(select, payload.accounts, status.selectedAccountId);
  (globalThis as { __OWL_CHART_ACCOUNT__?: string }).__OWL_CHART_ACCOUNT__ = selected;
  if (selected) {
    await sendJson('/api/runtime/selected-account', 'PUT', { accountId: selected });
  }
  if (selected !== previous) {
    void chartTradingUi?.refreshSnapshot();
  }
}

function accountId(): string | undefined {
  const fromSelect = (document.getElementById('chart-account') as HTMLSelectElement | null)?.value;
  if (fromSelect) return fromSelect;
  return (globalThis as { __OWL_CHART_ACCOUNT__?: string }).__OWL_CHART_ACCOUNT__;
}

async function loadConfig(): Promise<{ tickSize: number; symbol: string; exchange: string }> {
  try {
    const cfg = await fetch(`${apiBase()}/api/config`).then((r) => r.json());
    return {
      tickSize: typeof cfg.tickSize === 'number' ? cfg.tickSize : 1,
      symbol: cfg.defaultSymbol ?? 'TX',
      exchange: cfg.defaultExchange ?? 'TAIFEX',
    };
  } catch {
    return { tickSize: 1, symbol: 'TX', exchange: 'TAIFEX' };
  }
}

function applyStrategyMarkers(points: TradePointDto[] | null): void {
  pendingStrategyTradePoints = points;
  if (!chartStrategyMarkers) return;
  try {
    chartStrategyMarkers.setMarkers(tradePointsToMarkers(points, chartInterval));
  } catch (err) {
    console.error('Failed to apply strategy markers', err);
    chartStrategyMarkers.setMarkers([]);
  }
}

function syncChartFromStrategy(entry: ChartStrategyEntry | null): void {
  if (!entry) {
    applyStrategyMarkers(null);
    return;
  }

  chartSymbol = entry.instrumentId || chartSymbol;
  chartInterval = entry.barType || chartInterval;
  chartSession = entry.session === 'afterhours' ? 'afterhours' : entry.session === 'both' ? 'regular' : entry.session || chartSession;
  applyChartSessionGlobal();
  void refreshChartSymbolMeta();
  if (!chartShellMounted || !chartWidgetReady) {
    return;
  }
  const container = document.getElementById('terminal');
  if (container) void enqueueMountChartWidget(container);
}

function enqueueMountChartWidget(container: HTMLElement): Promise<void> {
  chartWidgetMountChain = chartWidgetMountChain.then(() => mountChartWidget(container));
  return chartWidgetMountChain;
}

async function mountChartWidget(container: HTMLElement): Promise<void> {
  chartWidgetReady = false;
  chartWidgetTeardown?.();
  chartWidgetTeardown = undefined;
  chartSymbolDisplayUi?.destroy();
  chartSymbolDisplayUi = undefined;
  chartOnChartTrading?.destroy();
  chartOnChartTrading = undefined;
  syncTradingSnapshot = undefined;
  chartStrategyMarkers = undefined;

  const cfg = await loadConfig();
  chartTickSize = cfg.tickSize;
  const feed = new OwlTraderDataFeed();
  const orderFeed = new OwlTraderOrderFeed();
  const mode =
    (globalThis as { __OWL_CHART_TRADE_MODE__?: 'live' | 'analyzer' }).__OWL_CHART_TRADE_MODE__ ?? 'analyzer';

  const engine = new OrderEngine({
    feed: orderFeed,
    mode,
    armed: isChartTradingArmed(),
    constraints: { tickSize: cfg.tickSize },
    gate: async () => requireChartTradingArmed(chartWorkspaceRoot()),
    features: {
      modify: () => true,
      bracket: () => false,
    },
  });

  let detachIntervalSync: (() => void) | undefined;
  let detachSymbolSync: (() => void) | undefined;
  applyChartSessionGlobal();
  const widget = createWidget(container, {
    feed,
    symbol: chartSymbol,
    exchange: chartExchange,
    interval: chartInterval,
    intervals: [...CHART_INTERVALS],
    timezone: 'Asia/Taipei',
    theme: 'dark',
    persist: 'owltrader',
    branding: false,
    statusline: false,
    legendOffset: chartLegendOffsetPx(),
    tradingMode: mode,
    tradingLocked: () => !isChartTradingArmed(),
    translate: owlChartWidgetTranslator(),
    onOrder: (request) => {
      const workspace = chartWorkspaceRoot();
      if (!requireChartTradingArmed(workspace)) return;
      const qty = chartOrderQty();
      const defaults = readOrderDefaults();
      const duration = (defaults.timeInForce ?? 'DAY').toLowerCase() as 'day' | 'ioc' | 'fok';
      if (request.type === 'SL') {
        showChartTradingToast(workspace, '停損單尚未支援，請使用限價或市價', 'error');
        return;
      }
      const place = (type: 'MARKET' | 'LIMIT', price?: number) =>
        orderFeed
          .place({
            symbol: chartSymbol,
            exchange: chartExchange,
            side: request.side,
            type,
            qty,
            price,
            product: 'NRML',
            duration,
            mode,
            sessionOverride: defaults.sessionOverride,
            futOptOrderType: defaults.futOptOrderType,
            stockLotKind: /^\d+$/.test(chartSymbol) ? defaults.stockLotKind : undefined,
          })
          .then(() => {
            showChartTradingToast(workspace, '委託已送出', 'ok');
            return chartTradingUi?.refreshSnapshot();
          })
          .catch((err) => showChartTradingToast(workspace, String(err), 'error'));

      if (request.type === 'MARKET') {
        void place('MARKET');
        return;
      }

      if (request.type === 'LIMIT' && request.price !== null) {
        const snapped = validatePrice(request.price, { tickSize: chartTickSize });
        void place('LIMIT', snapped.price ?? request.price);
      }
    },
  });

  await widget.ready;
  await refreshChartSymbolMeta();
  chartSymbolDisplayUi = mountChartSymbolDisplay(widget.root, () => ({
    symbol: chartSymbol,
    displayName: chartDisplayName,
    exchange: chartExchange,
    interval: chartInterval,
  }));
  detachIntervalSync = widget.on('interval', ({ interval }) => {
    if ((CHART_INTERVALS as readonly string[]).includes(interval)) {
      chartInterval = interval;
      chartSymbolDisplayUi?.update();
    }
  });
  detachSymbolSync = widget.on('symbol', ({ symbol, exchange }) => {
    chartSymbol = symbol;
    if (exchange) chartExchange = exchange;
    void refreshChartSymbolMeta().then(() => {
      chartOnChartTrading?.refreshDepthSubscription();
      return chartTradingUi?.refreshSnapshot();
    });
  });
  const chart = widget.chart;
  chart.setTimezone('Asia/Taipei');
  chartStrategyMarkers = chart.primarySeries()?.createMarkers(() => chart.primaryBars()) ?? undefined;
  applyStrategyMarkers(pendingStrategyTradePoints);

  chartOnChartTrading = mountChartOnChartTrading({
    chart,
    chartRoot: chartWorkspaceRoot(),
    orderEngine: engine,
    orderFeed,
    getSymbol: () => chartSymbol,
    getExchange: () => chartExchange,
    getTickSize: () => chartTickSize,
    getQty: () => chartOrderQty(),
    setQty: setChartOrderQty,
    getOrderDefaults: readOrderDefaults,
    onAfterCommand: () => chartTradingUi?.refreshSnapshot(),
  });

  syncTradingSnapshot = (snapshot) => {
    chartOnChartTrading?.syncSnapshot(snapshot);
  };
  await chartTradingUi?.refreshSnapshot();

  chartWidgetTeardown = () => {
    detachIntervalSync?.();
    detachIntervalSync = undefined;
    detachSymbolSync?.();
    detachSymbolSync = undefined;
    syncTradingSnapshot = undefined;
    chartOnChartTrading?.destroy();
    chartOnChartTrading = undefined;
    chartStrategyMarkers = undefined;
    chartWidgetReady = false;
    widget.destroy();
  };
  chartWidgetReady = true;
}

async function mountChart(): Promise<void> {
  const container = document.getElementById('terminal');
  const workspace = document.getElementById('chart-workspace');
  if (!container || !workspace) throw new Error('Chart workspace not found');

  const cfg = await loadConfig();
  chartTickSize = cfg.tickSize;
  if (!chartSymbol) chartSymbol = cfg.symbol;
  if (!chartExchange) chartExchange = cfg.exchange;
  applyChartSessionGlobal();

  if (chartShellMounted) {
    await enqueueMountChartWidget(container);
    return;
  }

  chartShellMounted = true;
  await refreshChartSymbolMeta();

  chartTradingUi = mountChartTradingUi(workspace, container, {
    getSymbol: () => chartSymbol,
    getDisplayName: () => chartDisplayName,
    getExchange: () => chartExchange,
    getAccountId: accountId,
    getTickSize: () => chartTickSize,
    onSnapshotChange: (snapshot) => syncTradingSnapshot?.(snapshot),
    onStrategySelected: (entry) => syncChartFromStrategy(entry),
    onStrategySignals: (points) => applyStrategyMarkers(points),
  });

  chartDestroy = () => {
    chartWidgetTeardown?.();
    chartWidgetTeardown = undefined;
    chartTradingUi?.destroy();
    chartTradingUi = undefined;
    chartShellMounted = false;
  };

  await enqueueMountChartWidget(container);
}

async function bootstrap(): Promise<void> {
  const shell = document.getElementById('shell');
  if (!shell) throw new Error('Shell root not found');
  injectWidgetStyles(document, WIDGET_COMPONENT_CSS);
  applyTokens(shell, widgetTokens(darkTheme, 'dark'));
  document.querySelectorAll<HTMLButtonElement>('.owl-nav-btn').forEach((btn) => {
    btn.addEventListener('click', () => showPage((btn.dataset.page ?? 'chart') as PageId));
  });
  document.getElementById('btn-broker-profiles')?.addEventListener('click', () => {
    void openBrokerProfilesDialog().then(() => refreshAccounts());
  });
  document.getElementById('btn-symbol-mapping')?.addEventListener('click', () => void openSymbolMappingDialog());
  document.getElementById('btn-kill-switch')?.addEventListener('click', () => void triggerKillSwitchAction());
  document.getElementById('chart-account')?.addEventListener('change', () => {
    const el = document.getElementById('chart-account') as HTMLSelectElement;
    const value = el.value;
    el.title = el.options[el.selectedIndex]?.text ?? '';
    (globalThis as { __OWL_CHART_ACCOUNT__?: string }).__OWL_CHART_ACCOUNT__ = value;
    void sendJson('/api/runtime/selected-account', 'PUT', { accountId: value });
    void chartTradingUi?.refreshSnapshot();
  });
  try {
    const status = await getJson<{ statusText?: string }>('/api/runtime/status');
    setStatus(status.statusText ?? '就緒');
    await refreshAccounts();
    await refreshKillSwitchBanner();
    globalThis.setInterval(() => void refreshKillSwitchBanner(), 15_000);
  } catch {
    setStatus('設定 API 尚未就緒');
  }
  showPage('chart');
  globalThis.addEventListener('beforeunload', () => {
    teardownScannerHub();
    chartDestroy?.();
  });
}

void bootstrap();
