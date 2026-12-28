import { bringModalToFront } from './modalStack';
import { getJson } from './settingsApi';
import {
  clearSymbolMappings,
  exportSymbolMappings,
  fetchSymbolMappingsCatalog,
  importSymbolMappings,
  replaceSymbolMappings,
  type SymbolMappingBrokerBlock,
  type SymbolMappingExportDto,
  type SymbolMappingRow,
} from './symbolMappingApi';

function escapeHtml(value: string): string {
  return value.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
}

function cloneRows(rows: SymbolMappingRow[]): SymbolMappingRow[] {
  return rows.map((r) => ({
    chartSymbol: r.chartSymbol,
    mode: r.mode,
    orderSymbol: r.orderSymbol ?? null,
  }));
}

async function pickChartSymbol(current: string): Promise<string | null> {
  const q = globalThis.prompt('圖表代碼搜尋（呼叫 /api/symbols/search）', current);
  if (q === null) return null;
  const query = q.trim();
  if (!query) return '';
  try {
    const payload = await getJson<{ matches?: Array<{ symbol?: string; displayName?: string }> }>(
      `/api/symbols/search?q=${encodeURIComponent(query)}`,
    );
    const matches = payload.matches ?? [];
    if (matches.length === 0) {
      globalThis.alert('找不到商品');
      return current;
    }
    const first = matches[0];
    const sym = String(first.symbol ?? query).trim();
    if (matches.length > 1) {
      const listing = matches
        .slice(0, 8)
        .map((m, i) => `${i + 1}. ${m.symbol ?? ''} ${m.displayName ?? ''}`)
        .join('\n');
      globalThis.alert(`使用第一筆結果：${sym}\n\n${listing}`);
    }
    return sym;
  } catch (err) {
    globalThis.alert(err instanceof Error ? err.message : String(err));
    return current;
  }
}

async function pickBrokerSymbol(current: string): Promise<string | null> {
  const v = globalThis.prompt('下單代碼（經紀商商品選擇器預留）', current);
  if (v === null) return null;
  return v.trim();
}

export function openSymbolMappingDialog(root?: HTMLElement): Promise<void> {
  return new Promise((resolve) => {
    const host = root ?? document.body;
    const overlay = document.createElement('div');
    overlay.className = 'owl-modal owl-mc-dialog owl-mc-dialog--wide';
    host.append(overlay);
    bringModalToFront(overlay);

    let brokers: SymbolMappingBrokerBlock[] = [];
    let clientId: string | null = null;
    let rows: SymbolMappingRow[] = [];
    let selectedIndex: number | null = null;
    let busy = false;
    let errorText = '';

    const currentBroker = (): SymbolMappingBrokerBlock | undefined =>
      brokers.find((b) => b.clientId === clientId);

    const finish = (): void => {
      overlay.remove();
      resolve();
    };

    const setRowsFromBroker = (): void => {
      const b = currentBroker();
      rows = cloneRows(b?.mappings ?? []);
      selectedIndex = rows.length > 0 ? 0 : null;
    };

    const load = async (): Promise<void> => {
      busy = true;
      errorText = '';
      render();
      try {
        brokers = await fetchSymbolMappingsCatalog();
        if (!clientId && brokers.length > 0) {
          clientId = brokers[0].clientId;
        }
        if (clientId && !brokers.some((b) => b.clientId === clientId)) {
          clientId = brokers[0]?.clientId ?? null;
        }
        setRowsFromBroker();
      } catch (err) {
        errorText = err instanceof Error ? err.message : String(err);
      } finally {
        busy = false;
        render();
      }
    };

    const persist = async (): Promise<void> => {
      if (!clientId) return;
      busy = true;
      errorText = '';
      render();
      try {
        const saved = await replaceSymbolMappings(clientId, rows);
        rows = cloneRows(saved);
        const b = currentBroker();
        if (b) b.mappings = cloneRows(saved);
      } catch (err) {
        errorText = err instanceof Error ? err.message : String(err);
      } finally {
        busy = false;
        render();
      }
    };

    const renderTable = (): string => {
      if (rows.length === 0) {
        return '<p class="owl-muted">此經紀商尚無商品轉換列。</p>';
      }
      const body = rows
        .map((r, idx) => {
          const sel = idx === selectedIndex ? ' is-selected' : '';
          const order = r.mode === 'auto' ? '（自動）' : escapeHtml(r.orderSymbol ?? '');
          return `<tr class="owl-mc-dialog__row${sel}" data-row-index="${idx}">
            <td class="owl-mc-dialog__symbol-cell">
              <span>${escapeHtml(r.chartSymbol)}</span>
              <button type="button" class="oac-btn oac-btn--ghost owl-mc-dialog__picker" data-pick-chart="${idx}" title="圖表代碼">…</button>
            </td>
            <td class="owl-mc-dialog__symbol-cell">
              <span>${order}</span>
              <button type="button" class="oac-btn oac-btn--ghost owl-mc-dialog__picker" data-pick-order="${idx}" title="下單代碼" ${r.mode === 'auto' ? 'disabled' : ''}>…</button>
              <button type="button" class="oac-btn oac-btn--ghost owl-mc-dialog__picker" data-edit-order="${idx}" title="編輯">編輯</button>
              <button type="button" class="oac-btn oac-btn--ghost owl-mc-dialog__picker" data-auto-order="${idx}" title="自動">自動</button>
            </td>
          </tr>`;
        })
        .join('');
      return `<table class="owl-mc-dialog__table owl-mc-dialog__table--mapping">
        <thead><tr><th>圖表代碼</th><th>下單代碼</th></tr></thead>
        <tbody>${body}</tbody>
      </table>`;
    };

    const brokerOptions = (): string =>
      brokers
        .map(
          (b) =>
            `<option value="${escapeHtml(b.clientId)}" ${b.clientId === clientId ? 'selected' : ''}>${escapeHtml(b.displayName)}</option>`,
        )
        .join('');

    const bind = (): void => {
      overlay.querySelector('[data-broker-select]')?.addEventListener('change', (ev) => {
        clientId = (ev.target as HTMLSelectElement).value;
        setRowsFromBroker();
        render();
      });

      overlay.querySelectorAll('[data-row-index]').forEach((tr) => {
        tr.addEventListener('click', (ev) => {
          if ((ev.target as HTMLElement).closest('button')) return;
          selectedIndex = Number((tr as HTMLElement).dataset.rowIndex);
          render();
        });
      });

      overlay.querySelectorAll('[data-pick-chart]').forEach((btn) => {
        btn.addEventListener('click', () => {
          const idx = Number((btn as HTMLElement).dataset.pickChart);
          const row = rows[idx];
          if (!row) return;
          void (async () => {
            const picked = await pickChartSymbol(row.chartSymbol);
            if (picked === null) return;
            row.chartSymbol = picked;
            void persist();
          })();
        });
      });

      overlay.querySelectorAll('[data-pick-order]').forEach((btn) => {
        btn.addEventListener('click', () => {
          const idx = Number((btn as HTMLElement).dataset.pickOrder);
          const row = rows[idx];
          if (!row || row.mode === 'auto') return;
          void (async () => {
            const picked = await pickBrokerSymbol(row.orderSymbol ?? '');
            if (picked === null) return;
            row.orderSymbol = picked;
            row.mode = 'manual';
            void persist();
          })();
        });
      });

      overlay.querySelectorAll('[data-edit-order]').forEach((btn) => {
        btn.addEventListener('click', () => {
          const idx = Number((btn as HTMLElement).dataset.editOrder);
          const row = rows[idx];
          if (!row) return;
          const v = globalThis.prompt('下單代碼', row.orderSymbol ?? '');
          if (v === null) return;
          row.orderSymbol = v.trim();
          row.mode = 'manual';
          void persist();
        });
      });

      overlay.querySelectorAll('[data-auto-order]').forEach((btn) => {
        btn.addEventListener('click', () => {
          const idx = Number((btn as HTMLElement).dataset.autoOrder);
          const row = rows[idx];
          if (!row) return;
          row.mode = 'auto';
          row.orderSymbol = null;
          void persist();
        });
      });

      overlay.querySelector('[data-action="add"]')?.addEventListener('click', () => {
        const chart = globalThis.prompt('圖表代碼', '');
        if (!chart?.trim()) return;
        rows.push({ chartSymbol: chart.trim(), mode: 'manual', orderSymbol: '' });
        selectedIndex = rows.length - 1;
        void persist();
      });

      overlay.querySelector('[data-action="remove"]')?.addEventListener('click', () => {
        if (selectedIndex === null) return;
        rows.splice(selectedIndex, 1);
        selectedIndex = rows.length > 0 ? Math.min(selectedIndex, rows.length - 1) : null;
        void persist();
      });

      overlay.querySelector('[data-action="remove-all"]')?.addEventListener('click', () => {
        if (rows.length === 0) return;
        if (!globalThis.confirm('移除所有轉換列？')) return;
        void (async () => {
          if (!clientId) return;
          busy = true;
          render();
          try {
            await clearSymbolMappings(clientId);
            rows = [];
            selectedIndex = null;
            const b = currentBroker();
            if (b) b.mappings = [];
          } catch (err) {
            errorText = err instanceof Error ? err.message : String(err);
          } finally {
            busy = false;
            render();
          }
        })();
      });

      overlay.querySelector('[data-action="export"]')?.addEventListener('click', () => {
        if (!clientId) return;
        void (async () => {
          try {
            const data = await exportSymbolMappings(clientId);
            const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
            const url = URL.createObjectURL(blob);
            const a = document.createElement('a');
            a.href = url;
            a.download = `symbol-mappings-${clientId}.json`;
            a.click();
            URL.revokeObjectURL(url);
          } catch (err) {
            errorText = err instanceof Error ? err.message : String(err);
            render();
          }
        })();
      });

      overlay.querySelector('[data-action="import"]')?.addEventListener('click', () => {
        if (!clientId) return;
        const input = document.createElement('input');
        input.type = 'file';
        input.accept = 'application/json,.json';
        input.addEventListener('change', () => {
          const file = input.files?.[0];
          if (!file) return;
          void (async () => {
            busy = true;
            render();
            try {
              const text = await file.text();
              const payload = JSON.parse(text) as SymbolMappingExportDto;
              const saved = await importSymbolMappings(clientId!, payload);
              rows = cloneRows(saved);
              const b = currentBroker();
              if (b) b.mappings = cloneRows(saved);
            } catch (err) {
              errorText = err instanceof Error ? err.message : String(err);
            } finally {
              busy = false;
              render();
            }
          })();
        });
        input.click();
      });

      overlay.querySelector('[data-action="close"]')?.addEventListener('click', finish);

      overlay.addEventListener('mousedown', () => bringModalToFront(overlay));
      overlay.addEventListener('click', (ev) => {
        if (ev.target === overlay) finish();
      });
    };

    const render = (): void => {
      overlay.innerHTML = `
        <div class="owl-modal__dialog owl-mc-dialog__panel" role="dialog" aria-modal="true" aria-labelledby="mc-mapping-title">
          <header class="owl-modal__header">
            <h2 class="owl-modal__title" id="mc-mapping-title">商品轉換</h2>
          </header>
          <div class="owl-modal__body owl-mc-dialog__body">
            ${errorText ? `<p class="owl-error" role="alert">${escapeHtml(errorText)}</p>` : ''}
            ${busy ? '<p class="owl-muted">處理中…</p>' : ''}
            <label class="owl-field owl-mc-dialog__broker-field"><span>經紀商</span>
              <select class="owl-modal__input" data-broker-select ${brokers.length === 0 ? 'disabled' : ''}>
                ${brokers.length === 0 ? '<option>（無經紀商）</option>' : brokerOptions()}
              </select>
            </label>
            <div class="owl-mc-dialog__table-wrap owl-mc-dialog__table-wrap--tall">${renderTable()}</div>
          </div>
          <footer class="owl-modal__footer owl-mc-dialog__footer">
            <button type="button" class="oac-btn" data-action="add" ${!clientId || busy ? 'disabled' : ''}>新增</button>
            <button type="button" class="oac-btn" data-action="remove" ${selectedIndex === null || busy ? 'disabled' : ''}>移除</button>
            <button type="button" class="oac-btn" data-action="remove-all" ${rows.length === 0 || busy ? 'disabled' : ''}>移除所有</button>
            <button type="button" class="oac-btn oac-btn--secondary" data-action="export" ${!clientId || busy ? 'disabled' : ''}>匯出</button>
            <button type="button" class="oac-btn oac-btn--secondary" data-action="import" ${!clientId || busy ? 'disabled' : ''}>匯入</button>
            <button type="button" class="oac-btn oac-btn--secondary" data-action="close">關閉</button>
          </footer>
        </div>`;
      bind();
    };

    void load();
  });
}