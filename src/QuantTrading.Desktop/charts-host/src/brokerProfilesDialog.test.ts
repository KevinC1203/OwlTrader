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

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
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
      const url =
        typeof input === 'string'
          ? input
          : input instanceof URL
            ? input.href
            : input instanceof Request
              ? input.url
              : String(input);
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

    host.querySelector('[data-action="close"]')?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await closed;
    expect(host.querySelector('.owl-mc-dialog')).toBeNull();
  });
});