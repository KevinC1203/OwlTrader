import {
  connectBrokerProfile,
  createBrokerProfile,
  deleteBrokerProfile,
  disconnectBrokerProfile,
  fetchBrokerAdapters,
  fetchBrokerEditor,
  fetchBrokerProfiles,
  renameBrokerProfile,
  saveFubonEditor,
  savePaperEditor,
  setBrokerProfileEnabled,
  testBrokerProfileConnection,
  type BrokerAdapterType,
  type BrokerProfileStatus,
  type FubonEditorPayload,
  type PaperEditorPayload,
} from './brokerProfileApi';
import {
  buildFubonSaveBody,
  createFubonDraft,
  normalizeFubonLoginMode,
} from './brokerProfileFubonForm';
import { bringModalToFront } from './modalStack';
import { sendJson } from './settingsApi';

function escapeHtml(value: string): string {
  return value.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
}

function statusCell(profile: BrokerProfileStatus): string {
  const state = profile.connectionState;
  const err = profile.lastError?.trim();
  if (err && state === '錯誤') {
    return `${escapeHtml(state)} · ${escapeHtml(err)}`;
  }
  return escapeHtml(state);
}

function isConnected(profile: BrokerProfileStatus): boolean {
  return profile.connectionState === '已連線' || profile.connectionState === '連線中';
}

function mountFubonEditorSubModal(
  parent: HTMLElement,
  profile: BrokerProfileStatus,
  payload: FubonEditorPayload,
  onSaved: () => void,
): Promise<void> {
  return new Promise((resolve) => {
    const secrets = payload.secrets ?? {};
    const sub = document.createElement('div');
    sub.className = 'owl-modal owl-mc-dialog owl-mc-dialog--nested';
    parent.append(sub);
    bringModalToFront(sub);

    const draft = createFubonDraft(payload);
    let message = '';
    let messageClass = 'owl-muted';
    let saving = false;

    const close = (): void => {
      sub.remove();
      resolve();
    };

    const syncDraftFromDom = (): void => {
      const field = (name: string): string => {
        const el = sub.querySelector(`[data-f="${name}"]`) as HTMLInputElement | HTMLSelectElement | null;
        return el?.value ?? '';
      };
      draft.displayName = field('displayName');
      draft.loginMode = normalizeFubonLoginMode(field('loginMode'));
      draft.branchNo = field('branchNo');
      draft.accountNumber = field('accountNumber');
      draft.accountName = field('accountName');
      draft.accountType = field('accountType');
      draft.userId = field('userId');
      draft.password = field('password');
      draft.apiKey = field('apiKey');
      draft.certPath = field('certPath');
      draft.certPassword = field('certPassword');
    };

    const paint = (): void => {
      const mode = draft.loginMode;
      sub.innerHTML = `
        <div class="owl-modal__dialog owl-mc-dialog__panel" role="dialog" aria-modal="true">
          <header class="owl-modal__header">
            <h2 class="owl-modal__title">編輯 · ${escapeHtml(profile.displayName)}</h2>
            <button type="button" class="owl-modal__close oac-btn oac-btn--ghost" data-close>×</button>
          </header>
          <div class="owl-modal__body">
            <label class="owl-field"><span>顯示名稱</span>
              <input class="owl-modal__input" data-f="displayName" value="${escapeHtml(draft.displayName)}" />
            </label>
            <label class="owl-field"><span>登入模式</span>
              <select class="owl-modal__input" data-f="loginMode">
                <option value="password" ${mode === 'password' ? 'selected' : ''}>密碼登入</option>
                <option value="apiKey" ${mode === 'apiKey' ? 'selected' : ''}>API Key 登入</option>
              </select>
            </label>
            <div class="owl-grid">
              <label class="owl-field"><span>分公司</span><input class="owl-modal__input" data-f="branchNo" value="${escapeHtml(draft.branchNo)}" /></label>
              <label class="owl-field"><span>帳號</span><input class="owl-modal__input" data-f="accountNumber" value="${escapeHtml(draft.accountNumber)}" /></label>
              <label class="owl-field"><span>戶名</span><input class="owl-modal__input" data-f="accountName" value="${escapeHtml(draft.accountName)}" /></label>
              <label class="owl-field"><span>帳戶別</span><input class="owl-modal__input" data-f="accountType" value="${escapeHtml(draft.accountType)}" /></label>
              <label class="owl-field"><span>登入ID</span><input class="owl-modal__input" data-f="userId" value="${escapeHtml(draft.userId)}" autocomplete="off" placeholder="${secrets.hasUserId ? '（已儲存，留白保留）' : ''}" /></label>
              <label class="owl-field ${mode === 'apiKey' ? 'owl-hidden' : ''}" data-row="password"><span>登入密碼</span><input class="owl-modal__input" type="password" data-f="password" value="${escapeHtml(draft.password)}" autocomplete="off" placeholder="${secrets.hasPassword ? '（已儲存）' : ''}" /></label>
              <label class="owl-field ${mode === 'password' ? 'owl-hidden' : ''}" data-row="apiKey"><span>API Key</span><input class="owl-modal__input" type="password" data-f="apiKey" value="${escapeHtml(draft.apiKey)}" autocomplete="off" placeholder="${secrets.hasApiKey ? '（已儲存）' : ''}" /></label>
              <label class="owl-field"><span>憑證路徑</span><input class="owl-modal__input" data-f="certPath" value="${escapeHtml(draft.certPath)}" /></label>
              <label class="owl-field"><span>憑證密碼</span><input class="owl-modal__input" type="password" data-f="certPassword" value="${escapeHtml(draft.certPassword)}" autocomplete="off" placeholder="${secrets.hasCertPassword ? '（已儲存）' : ''}" /></label>
            </div>
            <p class="owl-muted owl-mc-dialog__hint">密鑰欄位留白不會覆寫既有值。</p>
            <p class="${messageClass}" data-msg role="status">${escapeHtml(message)}</p>
          </div>
          <footer class="owl-modal__footer">
            <button type="button" class="oac-btn oac-btn--ghost" data-browse-cert>選擇憑證</button>
            <button type="button" class="oac-btn oac-btn--secondary" data-test ${saving ? 'disabled' : ''}>連線測試</button>
            <button type="button" class="oac-btn" data-save ${saving ? 'disabled' : ''}>儲存</button>
            <button type="button" class="oac-btn oac-btn--ghost" data-close>取消</button>
          </footer>
        </div>`;

      sub.querySelectorAll('[data-close]').forEach((el) => el.addEventListener('click', close));
      sub.querySelectorAll('[data-f]').forEach((el) => {
        el.addEventListener('input', syncDraftFromDom);
        el.addEventListener('change', syncDraftFromDom);
      });
      sub.querySelector('[data-f="loginMode"]')?.addEventListener('change', (ev) => {
        syncDraftFromDom();
        draft.loginMode = normalizeFubonLoginMode((ev.target as HTMLSelectElement).value);
        paint();
      });
      sub.querySelector('[data-browse-cert]')?.addEventListener('click', () => {
        void (async () => {
          const result = await sendJson<{ path?: string | null }>('/api/dialog/open-file', 'POST', {
            title: '選擇 Fubon 憑證',
            filter: 'Certificate (*.pfx;*.p12)|*.pfx;*.p12|All files (*.*)|*.*',
          });
          if (result.path) {
            draft.certPath = result.path;
            const input = sub.querySelector('[data-f="certPath"]') as HTMLInputElement | null;
            if (input) input.value = result.path;
          }
        })();
      });
      sub.querySelector('[data-test]')?.addEventListener('click', () => {
        void (async () => {
          syncDraftFromDom();
          const body = buildFubonSaveBody(draft, true);
          saving = true;
          message = '測試連線中…';
          messageClass = 'owl-muted';
          paint();
          try {
            await saveFubonEditor(profile.profileId, body);
            await testBrokerProfileConnection(profile.profileId);
            message = '連線測試成功';
            messageClass = 'owl-ok';
          } catch (err) {
            message = err instanceof Error ? err.message : String(err);
            messageClass = 'owl-error';
          } finally {
            saving = false;
            paint();
          }
        })();
      });
      sub.querySelector('[data-save]')?.addEventListener('click', () => {
        void (async () => {
          syncDraftFromDom();
          const body = buildFubonSaveBody(draft, false);
          saving = true;
          message = '';
          paint();
          try {
            await saveFubonEditor(profile.profileId, body);
            message = '已儲存';
            messageClass = 'owl-ok';
            onSaved();
            close();
          } catch (err) {
            message = err instanceof Error ? err.message : String(err);
            messageClass = 'owl-error';
            saving = false;
            paint();
          }
        })();
      });
      sub.addEventListener('mousedown', () => bringModalToFront(sub));
      sub.addEventListener('click', (ev) => {
        if (ev.target === sub) close();
      });
    };

    paint();
  });
}

function mountPaperEditorSubModal(
  parent: HTMLElement,
  payload: PaperEditorPayload,
  onSaved: () => void,
): Promise<void> {
  return new Promise((resolve) => {
    const sub = document.createElement('div');
    sub.className = 'owl-modal owl-mc-dialog owl-mc-dialog--nested';
    parent.append(sub);
    bringModalToFront(sub);

    const draft = {
      displayName: payload.displayName,
      paperInitialBalance: payload.paperInitialBalance,
    };
    let message = '';
    let messageClass = 'owl-muted';
    let saving = false;

    const close = (): void => {
      sub.remove();
      resolve();
    };

    const syncDraftFromDom = (): void => {
      draft.displayName =
        (sub.querySelector('[data-f="displayName"]') as HTMLInputElement | null)?.value ?? draft.displayName;
      draft.paperInitialBalance =
        (sub.querySelector('[data-f="paperInitialBalance"]') as HTMLInputElement | null)?.value
        ?? draft.paperInitialBalance;
    };

    const paint = (): void => {
      sub.innerHTML = `
        <div class="owl-modal__dialog owl-mc-dialog__panel" role="dialog" aria-modal="true">
          <header class="owl-modal__header">
            <h2 class="owl-modal__title">編輯 · ${escapeHtml(payload.displayName)}</h2>
            <button type="button" class="owl-modal__close oac-btn oac-btn--ghost" data-close>×</button>
          </header>
          <div class="owl-modal__body">
            <label class="owl-field"><span>顯示名稱</span>
              <input class="owl-modal__input" data-f="displayName" value="${escapeHtml(draft.displayName)}" />
            </label>
            <label class="owl-field"><span>初始餘額</span>
              <input class="owl-modal__input owl-tabnum" data-f="paperInitialBalance" value="${escapeHtml(draft.paperInitialBalance)}" />
            </label>
            <p class="${messageClass}" role="status">${escapeHtml(message)}</p>
          </div>
          <footer class="owl-modal__footer">
            <button type="button" class="oac-btn" data-save ${saving ? 'disabled' : ''}>儲存</button>
            <button type="button" class="oac-btn oac-btn--ghost" data-close>取消</button>
          </footer>
        </div>`;

      sub.querySelectorAll('[data-close]').forEach((el) => el.addEventListener('click', close));
      sub.querySelectorAll('[data-f]').forEach((el) => {
        el.addEventListener('input', syncDraftFromDom);
        el.addEventListener('change', syncDraftFromDom);
      });
      sub.querySelector('[data-save]')?.addEventListener('click', () => {
        void (async () => {
          syncDraftFromDom();
          const saveBody = {
            displayName: draft.displayName,
            paperInitialBalance: draft.paperInitialBalance,
          };
          saving = true;
          paint();
          try {
            await savePaperEditor(payload.profileId, saveBody);
            onSaved();
            close();
          } catch (err) {
            message = err instanceof Error ? err.message : String(err);
            messageClass = 'owl-error';
            saving = false;
            paint();
          }
        })();
      });
      sub.addEventListener('mousedown', () => bringModalToFront(sub));
      sub.addEventListener('click', (ev) => {
        if (ev.target === sub) close();
      });
    };

    paint();
  });
}

export function openBrokerProfilesDialog(root?: HTMLElement): Promise<void> {
  return new Promise((resolve) => {
    const host = root ?? document.body;
    const overlay = document.createElement('div');
    overlay.className = 'owl-modal owl-mc-dialog';
    overlay.setAttribute('role', 'presentation');
    host.append(overlay);
    bringModalToFront(overlay);

    let profiles: BrokerProfileStatus[] = [];
    let adapters: BrokerAdapterType[] = [];
    let selectedId: string | null = null;
    let busy = false;
    let errorText = '';
    let addMenuOpen = false;

    const selected = (): BrokerProfileStatus | undefined =>
      profiles.find((p) => p.profileId === selectedId);

    const finish = (): void => {
      host.querySelectorAll('.owl-mc-dialog--nested').forEach((el) => el.remove());
      overlay.remove();
      resolve();
    };

    const reload = async (): Promise<void> => {
      busy = true;
      errorText = '';
      render();
      try {
        [profiles, adapters] = await Promise.all([fetchBrokerProfiles(), fetchBrokerAdapters()]);
        if (selectedId && !profiles.some((p) => p.profileId === selectedId)) {
          selectedId = profiles[0]?.profileId ?? null;
        }
        if (!selectedId && profiles.length > 0) {
          selectedId = profiles[0].profileId;
        }
      } catch (err) {
        errorText = err instanceof Error ? err.message : String(err);
      } finally {
        busy = false;
        render();
      }
    };

    const renderTable = (): string => {
      if (profiles.length === 0) {
        return '<p class="owl-muted">尚無經紀商設定。請用「新增」建立。</p>';
      }
      const rows = profiles
        .map((p) => {
          const sel = p.profileId === selectedId ? ' is-selected' : '';
          return `<tr class="owl-mc-dialog__row${sel}" data-profile-id="${escapeHtml(p.profileId)}">
            <td>${escapeHtml(p.displayName)}</td>
            <td>${statusCell(p)}</td>
          </tr>`;
        })
        .join('');
      return `<table class="owl-mc-dialog__table">
        <thead><tr><th>名稱</th><th>狀態</th></tr></thead>
        <tbody>${rows}</tbody>
      </table>`;
    };

    const renderAddMenu = (): string => {
      if (!addMenuOpen) return '';
      const items = adapters
        .map(
          (a) =>
            `<button type="button" class="owl-mc-dialog__menu-item" data-add-adapter="${escapeHtml(a.adapterKind)}">${escapeHtml(a.label)}</button>`,
        )
        .join('');
      return `<div class="owl-mc-dialog__menu" role="menu">${items}</div>`;
    };

    const bindOverlay = (): void => {
      overlay.querySelectorAll('.owl-mc-dialog__row').forEach((row) => {
        row.addEventListener('click', () => {
          selectedId = (row as HTMLElement).dataset.profileId ?? null;
          render();
        });
      });

      overlay.querySelector('[data-toggle-add]')?.addEventListener('click', (ev) => {
        ev.stopPropagation();
        addMenuOpen = !addMenuOpen;
        render();
      });

      overlay.querySelectorAll('[data-add-adapter]').forEach((btn) => {
        btn.addEventListener('click', () => {
          const adapterKind = (btn as HTMLElement).dataset.addAdapter;
          if (!adapterKind) return;
          addMenuOpen = false;
          const label =
            adapters.find((a) => a.adapterKind === adapterKind)?.label ?? adapterKind;
          const name = globalThis.prompt('新經紀商名稱', label);
          if (!name?.trim()) {
            render();
            return;
          }
          void (async () => {
            busy = true;
            render();
            try {
              const created = await createBrokerProfile(adapterKind, name.trim());
              selectedId = created.profileId;
              await reload();
            } catch (err) {
              errorText = err instanceof Error ? err.message : String(err);
              busy = false;
              render();
            }
          })();
        });
      });

      overlay.querySelector('[data-action="close"]')?.addEventListener('click', finish);

      overlay.querySelector('[data-action="toggle-enabled"]')?.addEventListener('click', () => {
        const sel = selected();
        if (!sel) return;
        void (async () => {
          busy = true;
          render();
          try {
            await setBrokerProfileEnabled(sel.profileId, !sel.enabled);
            await reload();
          } catch (err) {
            errorText = err instanceof Error ? err.message : String(err);
            busy = false;
            render();
          }
        })();
      });

      overlay.querySelector('[data-action="toggle-connect"]')?.addEventListener('click', () => {
        const sel = selected();
        if (!sel) return;
        void (async () => {
          busy = true;
          render();
          try {
            if (isConnected(sel)) {
              await disconnectBrokerProfile(sel.profileId);
            } else {
              await connectBrokerProfile(sel.profileId);
            }
            await reload();
          } catch (err) {
            errorText = err instanceof Error ? err.message : String(err);
            busy = false;
            render();
          }
        })();
      });

      overlay.querySelector('[data-action="remove"]')?.addEventListener('click', () => {
        const sel = selected();
        if (!sel || isConnected(sel)) return;
        if (!globalThis.confirm(`移除經紀商「${sel.displayName}」？`)) return;
        void (async () => {
          busy = true;
          render();
          try {
            await deleteBrokerProfile(sel.profileId);
            if (selectedId === sel.profileId) selectedId = null;
            await reload();
          } catch (err) {
            errorText = err instanceof Error ? err.message : String(err);
            busy = false;
            render();
          }
        })();
      });

      overlay.querySelector('[data-action="rename"]')?.addEventListener('click', () => {
        const sel = selected();
        if (!sel) return;
        const name = globalThis.prompt('新名稱', sel.displayName);
        if (!name?.trim() || name.trim() === sel.displayName) return;
        void (async () => {
          busy = true;
          render();
          try {
            await renameBrokerProfile(sel.profileId, name.trim());
            await reload();
          } catch (err) {
            errorText = err instanceof Error ? err.message : String(err);
            busy = false;
            render();
          }
        })();
      });

      overlay.querySelector('[data-action="edit"]')?.addEventListener('click', () => {
        const sel = selected();
        if (!sel) return;
        void (async () => {
          try {
            if (sel.adapterKind === 'paper-trader') {
              await openPaperEditor(sel);
            } else {
              await openFubonEditor(sel);
            }
            await reload();
          } catch (err) {
            errorText = err instanceof Error ? err.message : String(err);
            render();
          }
        })();
      });

      overlay.addEventListener('mousedown', () => bringModalToFront(overlay));
      overlay.addEventListener('click', (ev) => {
        if (ev.target === overlay) finish();
      });
    };

    const openFubonEditor = (profile: BrokerProfileStatus): Promise<void> =>
      fetchBrokerEditor(profile.profileId).then((payload) =>
        mountFubonEditorSubModal(host, profile, payload as FubonEditorPayload, () => {
          void reload();
        }),
      );

    const openPaperEditor = (profile: BrokerProfileStatus): Promise<void> =>
      fetchBrokerEditor(profile.profileId).then((payload) =>
        mountPaperEditorSubModal(host, payload as PaperEditorPayload, () => {
          void reload();
        }),
      );

    const render = (): void => {
      const sel = selected();
      const connected = sel ? isConnected(sel) : false;
      const enableLabel = sel?.enabled === false ? '啟用' : '停用';
      const connectLabel = connected ? '斷線' : '連線';

      overlay.innerHTML = `
        <div class="owl-modal__dialog owl-mc-dialog__panel" role="dialog" aria-modal="true" aria-labelledby="mc-broker-title">
          <header class="owl-modal__header">
            <h2 class="owl-modal__title" id="mc-broker-title">經紀商</h2>
          </header>
          <div class="owl-modal__body owl-mc-dialog__body">
            ${errorText ? `<p class="owl-error" role="alert">${escapeHtml(errorText)}</p>` : ''}
            ${busy ? '<p class="owl-muted">處理中…</p>' : ''}
            <div class="owl-mc-dialog__layout">
              <div class="owl-mc-dialog__table-wrap">${renderTable()}</div>
              <div class="owl-mc-dialog__actions">
                <div class="owl-mc-dialog__dropdown">
                  <button type="button" class="oac-btn oac-btn--secondary" data-toggle-add ${busy ? 'disabled' : ''}>新增 ▸</button>
                  ${renderAddMenu()}
                </div>
                <button type="button" class="oac-btn" data-action="toggle-enabled" ${!sel || busy ? 'disabled' : ''}>${enableLabel}</button>
                <button type="button" class="oac-btn" data-action="toggle-connect" ${!sel || busy ? 'disabled' : ''}>${connectLabel}</button>
                <button type="button" class="oac-btn" data-action="remove" ${!sel || busy || connected ? 'disabled' : ''}>移除</button>
                <button type="button" class="oac-btn" data-action="edit" ${!sel || busy ? 'disabled' : ''}>編輯…</button>
                <button type="button" class="oac-btn" data-action="rename" ${!sel || busy ? 'disabled' : ''}>更名</button>
                <button type="button" class="oac-btn oac-btn--secondary" data-action="close">關閉</button>
              </div>
            </div>
          </div>
        </div>`;
      bindOverlay();
    };

    void reload();
  });
}