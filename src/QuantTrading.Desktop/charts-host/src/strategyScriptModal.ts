import { getJson, sendJson } from './settingsApi';

export const STRATEGY_BASE_STARTER = `using QuantTrading.Strategy;

[Strategy("my-strategy", "My Strategy", "Describe your logic.")]
public sealed class MyStrategy : StrategyBase
{
    [Parameter("FastLength", "Fast length", Default = 10, Min = 2, Max = 200)]
    public int FastLength { get; set; } = 10;

    public override int MaxBarsBack => FastLength + 5;

    protected override void OnBarUpdate()
    {
        if (Data1.CurrentBar < MaxBarsBack - 1) return;
        // Your signals here
    }
}
`;

export type StrategyScriptModalOptions = {
  onCatalogRefresh: () => Promise<void>;
};

export function mountStrategyScriptModal(
  host: HTMLElement,
  options: StrategyScriptModalOptions,
): {
  open: () => void;
  close: () => void;
  destroy: () => void;
} {
  let visible = false;
  let scripts: string[] = [];
  let selectedFile = '';
  let fileName = 'MyStrategy.cs';
  let source = STRATEGY_BASE_STARTER;
  let diagnostics: Array<{ line: number; column: number; message: string; severity?: string }> = [];
  let compileOk = false;
  let hasCompiled = false;
  let discovered: Array<{ id: string; displayName: string }> = [];

  const overlay = document.createElement('div');
  overlay.className = 'owl-modal owl-strategy-modal owl-script-modal';
  overlay.hidden = true;
  host.append(overlay);

  function escapeHtml(v: string): string {
    return v.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
  }

  async function loadScriptList(): Promise<void> {
    const payload = await getJson<{ scripts: string[] }>('/api/chart/strategies/scripts');
    scripts = payload.scripts ?? [];
  }

  async function loadScript(file: string): Promise<void> {
    const payload = await getJson<{ fileName: string; source: string }>(
      `/api/chart/strategies/scripts/${encodeURIComponent(file)}`,
    );
    selectedFile = payload.fileName;
    fileName = payload.fileName;
    source = payload.source;
    diagnostics = [];
    compileOk = false;
    hasCompiled = false;
    discovered = [];
  }

  function resetCompileState(): void {
    diagnostics = [];
    compileOk = false;
    hasCompiled = false;
    discovered = [];
  }

  function lineCount(): number {
    return source.split('\n').length;
  }

  function renderDiagnostics(): string {
    if (compileOk && hasCompiled) {
      const ids = discovered.map((d) => d.id).join(', ');
      return `<span class="owl-ok">編譯成功 · 策略 [Strategy]: ${escapeHtml(ids || '—')}</span>`;
    }
    if (!hasCompiled || diagnostics.length === 0) {
      return `<span class="owl-muted">按「編譯驗證」檢查 Roslyn 診斷。</span>`;
    }
    return diagnostics
      .map((d) => `<div class="owl-script-diag owl-error">L${d.line}:${d.column} ${escapeHtml(d.message)}</div>`)
      .join('');
  }

  function render(): void {
    if (!visible) {
      overlay.hidden = true;
      return;
    }
    overlay.hidden = false;
    const list = scripts
      .map(
        (f) =>
          `<button type="button" class="owl-script-list__item ${f === selectedFile ? 'is-active' : ''}" data-script-file="${escapeHtml(f)}">${escapeHtml(f)}</button>`,
      )
      .join('');

    overlay.innerHTML = `
      <div class="owl-modal__dialog owl-script-dialog" role="dialog" aria-modal="true">
        <header class="owl-modal__header">
          <h2 class="owl-modal__title">策略撰寫</h2>
          <button type="button" class="owl-modal__close oac-btn oac-btn--ghost" data-close>×</button>
        </header>
        <div class="owl-script-layout">
          <aside class="owl-script-sidebar">
            <div class="owl-script-sidebar__actions">
              <button type="button" class="oac-btn oac-btn--secondary" data-new>＋ 新增策略</button>
              <label class="oac-btn oac-btn--secondary owl-script-import">匯入 .cs 檔<input type="file" accept=".cs" data-import hidden/></label>
            </div>
            <div class="owl-script-list">${list || '<p class="owl-muted">尚無腳本</p>'}</div>
          </aside>
          <main class="owl-script-editor">
            <label class="owl-field"><span>檔名</span><input class="owl-modal__input" data-filename value="${escapeHtml(fileName)}"/></label>
            <textarea class="owl-script-textarea" data-source spellcheck="false">${escapeHtml(source)}</textarea>
            <div class="owl-script-meta owl-muted">${lineCount()} 行</div>
            <div class="owl-script-console">${renderDiagnostics()}</div>
            <div class="owl-script-editor__actions">
              <button type="button" class="oac-btn oac-btn--secondary" data-compile>編譯驗證</button>
              <button type="button" class="oac-btn oac-btn--primary" data-save>儲存並熱載入</button>
              <button type="button" class="oac-btn oac-btn--ghost owl-danger-btn" data-delete ${selectedFile ? '' : 'disabled'}>刪除</button>
            </div>
          </main>
        </div>
        <footer class="owl-modal__footer">
          <button type="button" class="oac-btn oac-btn--ghost" data-close>關閉</button>
        </footer>
      </div>`;
    bind();
  }

  function syncSource(): void {
    source = (overlay.querySelector('[data-source]') as HTMLTextAreaElement | null)?.value ?? source;
    fileName = (overlay.querySelector('[data-filename]') as HTMLInputElement | null)?.value ?? fileName;
  }

  async function compileOnly(): Promise<void> {
    syncSource();
    const result = await sendJson<{
      success: boolean;
      diagnostics: Array<{ line: number; column: number; message: string; severity?: string }>;
      strategies: Array<{ id: string; displayName: string }>;
    }>('/api/chart/strategies/scripts', 'POST', { fileName, source, save: false });
    compileOk = result.success;
    hasCompiled = true;
    diagnostics = result.diagnostics ?? [];
    discovered = result.strategies ?? [];
    render();
  }

  async function saveAndReload(): Promise<void> {
    syncSource();
    const result = await sendJson<{
      success: boolean;
      diagnostics: Array<{ line: number; column: number; message: string }>;
      strategies: Array<{ id: string; displayName: string }>;
    }>('/api/chart/strategies/scripts', 'POST', { fileName, source, save: true });
    compileOk = result.success;
    hasCompiled = true;
    diagnostics = result.diagnostics ?? [];
    discovered = result.strategies ?? [];
    if (result.success) {
      await loadScriptList();
      selectedFile = fileName;
      await options.onCatalogRefresh();
    }
    render();
  }

  function bind(): void {
    overlay.querySelectorAll('[data-close]').forEach((el) => el.addEventListener('click', close));
    overlay.querySelector('[data-compile]')?.addEventListener('click', () => void compileOnly());
    overlay.querySelector('[data-save]')?.addEventListener('click', () => void saveAndReload());
    overlay.querySelector('[data-new]')?.addEventListener('click', () => {
      fileName = 'MyStrategy.cs';
      selectedFile = '';
      source = STRATEGY_BASE_STARTER;
      resetCompileState();
      render();
    });
    overlay.querySelector('[data-delete]')?.addEventListener('click', () => {
      if (!selectedFile || !globalThis.confirm(`刪除 ${selectedFile}？`)) return;
      void sendJson(`/api/chart/strategies/scripts/${encodeURIComponent(selectedFile)}`, 'DELETE').then(async () => {
        await loadScriptList();
        selectedFile = scripts[0] ?? '';
        if (selectedFile) await loadScript(selectedFile);
        else {
          source = STRATEGY_BASE_STARTER;
          fileName = 'MyStrategy.cs';
        }
        await options.onCatalogRefresh();
        render();
      });
    });
    overlay.querySelectorAll('[data-script-file]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const f = (btn as HTMLElement).dataset.scriptFile;
        if (f) void loadScript(f).then(render);
      });
    });
    overlay.querySelector('[data-import]')?.addEventListener('change', async (ev) => {
      const input = ev.target as HTMLInputElement;
      const file = input.files?.[0];
      if (!file) return;
      const text = await file.text();
      fileName = file.name.endsWith('.cs') ? file.name : `${file.name}.cs`;
      source = text;
      selectedFile = '';
      resetCompileState();
      input.value = '';
      render();
    });
    const ta = overlay.querySelector('[data-source]') as HTMLTextAreaElement | null;
    ta?.addEventListener('keydown', (ev) => {
      if (ev.key === 'Tab') {
        ev.preventDefault();
        const start = ta.selectionStart;
        const end = ta.selectionEnd;
        ta.value = `${ta.value.slice(0, start)}  ${ta.value.slice(end)}`;
        ta.selectionStart = ta.selectionEnd = start + 2;
      }
    });
    overlay.addEventListener('click', (ev) => {
      if (ev.target === overlay) close();
    });
  }

  function open(): void {
    visible = true;
    void loadScriptList()
      .then(async () => {
        if (scripts.length > 0 && !selectedFile) {
          await loadScript(scripts[0]);
        }
        render();
      })
      .catch(() => render());
  }

  function close(): void {
    visible = false;
    overlay.hidden = true;
  }

  function destroy(): void {
    overlay.remove();
  }

  return { open, close, destroy };
}