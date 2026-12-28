// @vitest-environment happy-dom
import { afterEach, describe, expect, it, vi } from 'vitest';
import { resetModalStackForTests } from './modalStack';
import { openBrokerProfilesDialog } from './brokerProfilesDialog';

const profilesPayload = {
  profiles: [
    {
      profileId: 'p1',
      displayName: '富邦測試',
      adapterKind: 'fubon-neo',
      clientId: 'fubon-1',
      enabled: true,
      connectionState: '已斷線',
    },
  ],
};

const adaptersPayload = {
  adapters: [
    { adapterKind: 'fubon-neo', label: '富邦 (Fubon Neo)' },
    { adapterKind: 'paper-trader', label: 'Paper Trader (模擬交易)' },
  ],
};

const editorPayload = {
  profileId: 'p1',
  displayName: '富邦測試',
  clientId: 'fubon-1',
  connectionRef: 'local-fubon-1',
  fubonAccount: { loginMode: 'password', branchNo: '', accountNumber: '', accountName: '', accountType: 'F' },
  secrets: { hasUserId: false, hasPassword: false, hasApiKey: false, hasCertPassword: false },
};

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

function requestUrl(input: RequestInfo | URL): string {
  return typeof input === 'string'
    ? input
    : input instanceof URL
      ? input.href
      : input instanceof Request
        ? input.url
        : String(input);
}

function requestPath(input: RequestInfo | URL): string {
  const url = requestUrl(input);
  return url.includes('://') ? new URL(url).pathname : url;
}

function createBrokerFetchMock(handlers: {
  onPutFubon?: (body: Record<string, unknown>) => void;
  onTestConnection?: () => void;
}): ReturnType<typeof vi.fn> {
  return vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const path = requestPath(input);
    const method = (init?.method ?? 'GET').toUpperCase();
    if (path.includes('/editor/fubon') && method === 'PUT') {
      handlers.onPutFubon?.(JSON.parse(String(init?.body)) as Record<string, unknown>);
      return jsonResponse(editorPayload);
    }
    if (path.includes('/test-connection') && method === 'POST') {
      handlers.onTestConnection?.();
      return jsonResponse({ ok: true });
    }
    if (path.endsWith('/editor')) return jsonResponse(editorPayload);
    if (path.endsWith('/adapters')) return jsonResponse(adaptersPayload);
    if (path.endsWith('/api/broker-profiles')) return jsonResponse(profilesPayload);
    return new Response('not found', { status: 404 });
  });
}

describe('brokerProfilesDialog', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    resetModalStackForTests();
    document.body.innerHTML = '';
  });

  it('renders broker list from API and closes', async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = requestUrl(input);
      if (url.includes('/api/broker-profiles/adapters')) return jsonResponse(adaptersPayload);
      if (url.includes('/api/broker-profiles') && !url.includes('/adapters')) {
        return jsonResponse(profilesPayload);
      }
      return new Response('not found', { status: 404 });
    });
    vi.stubGlobal('fetch', fetchMock);

    const host = document.createElement('div');
    document.body.append(host);

    const closed = openBrokerProfilesDialog(host);
    await vi.waitFor(() => {
      expect(host.textContent).toContain('富邦測試');
      expect(host.textContent).toContain('已斷線');
    });

    expect(host.querySelector('#mc-broker-title')?.textContent).toBe('經紀商');
    expect(host.querySelector('.owl-mc-dialog__row.is-selected')).toBeTruthy();

    vi.mocked(fetchMock).mockImplementation(createBrokerFetchMock({}));
    host.querySelector('[data-action="edit"]')?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await vi.waitFor(() => {
      expect(host.textContent).toContain('登入ID');
      expect(host.textContent).toContain('登入密碼');
      expect(host.textContent).toContain('憑證路徑');
      expect(host.textContent).toContain('憑證密碼');
    });

    host.querySelector('.owl-mc-dialog--nested [data-close]')?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await vi.waitFor(() => expect(host.querySelector('.owl-mc-dialog--nested')).toBeNull());

    host.querySelector('[data-action="close"]')?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await closed;
    expect(host.querySelector('.owl-mc-dialog')).toBeNull();
  });

  it('Fubon editor save sends typed values in PUT body', async () => {
    let putBody: Record<string, unknown> | undefined;
    vi.stubGlobal(
      'fetch',
      createBrokerFetchMock({
        onPutFubon: (body) => {
          putBody = body;
        },
      }),
    );

    const host = document.createElement('div');
    document.body.append(host);
    void openBrokerProfilesDialog(host);
    await vi.waitFor(() => {
      const edit = host.querySelector('[data-action="edit"]') as HTMLButtonElement | null;
      expect(edit).toBeTruthy();
      expect(edit!.disabled).toBe(false);
    });
    host.querySelector('[data-action="edit"]')?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await vi.waitFor(() => {
      expect(host.querySelector('.owl-mc-dialog--nested [data-f="userId"]')).toBeTruthy();
    });

    const setField = (name: string, value: string): void => {
      const el = host.querySelector(`.owl-mc-dialog--nested [data-f="${name}"]`) as HTMLInputElement | null;
      expect(el).toBeTruthy();
      el!.value = value;
      el!.dispatchEvent(new Event('input', { bubbles: true }));
    };
    setField('userId', 'USER-XYZ');
    setField('password', 'pass-123');
    setField('certPath', '/path/cert.p12');
    setField('certPassword', 'cert-456');
    setField('branchNo', '001');
    setField('accountNumber', '999');

    host.querySelector('.owl-mc-dialog--nested [data-save]')?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await vi.waitFor(() => {
      expect(putBody).toBeDefined();
    });

    const secrets = putBody!.secrets as Record<string, string>;
    const fubon = (putBody!.broker as { fubonAccount: Record<string, string> }).fubonAccount;
    expect(secrets.userId).toBe('USER-XYZ');
    expect(secrets.password).toBe('pass-123');
    expect(secrets.certPath).toBe('/path/cert.p12');
    expect(secrets.certPassword).toBe('cert-456');
    expect(fubon.branchNo).toBe('001');
    expect(fubon.accountNumber).toBe('999');
  });

  it('Fubon editor test-connection saves typed values before POST', async () => {
    let putBody: Record<string, unknown> | undefined;
    let testCalled = false;
    vi.stubGlobal(
      'fetch',
      createBrokerFetchMock({
        onPutFubon: (body) => {
          putBody = body;
        },
        onTestConnection: () => {
          testCalled = true;
        },
      }),
    );

    const host = document.createElement('div');
    document.body.append(host);
    void openBrokerProfilesDialog(host);
    await vi.waitFor(() => {
      const edit = host.querySelector('[data-action="edit"]') as HTMLButtonElement | null;
      expect(edit).toBeTruthy();
      expect(edit!.disabled).toBe(false);
    });
    host.querySelector('[data-action="edit"]')?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await vi.waitFor(() => {
      expect(host.querySelector('.owl-mc-dialog--nested [data-f="userId"]')).toBeTruthy();
    });

    const el = host.querySelector('.owl-mc-dialog--nested [data-f="userId"]') as HTMLInputElement;
    el.value = 'ID-BEFORE-TEST';
    el.dispatchEvent(new Event('input', { bubbles: true }));

    host.querySelector('.owl-mc-dialog--nested [data-test]')?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await vi.waitFor(() => {
      expect(testCalled).toBe(true);
      expect(putBody).toBeDefined();
    });

    const secrets = putBody!.secrets as Record<string, string>;
    expect(secrets.userId).toBe('ID-BEFORE-TEST');
  });
});