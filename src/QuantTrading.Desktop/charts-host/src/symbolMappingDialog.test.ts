// @vitest-environment happy-dom
import { afterEach, describe, expect, it, vi } from 'vitest';
import { resetModalStackForTests } from './modalStack';
import { openSymbolMappingDialog } from './symbolMappingDialog';

const mappingsPayload = {
  brokers: [
    {
      profileId: 'p1',
      displayName: '富邦',
      clientId: 'fubon-1',
      mappings: [
        { chartSymbol: 'TX', mode: 'manual', orderSymbol: 'TXF' },
      ],
    },
  ],
};

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

describe('symbolMappingDialog', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    resetModalStackForTests();
    document.body.innerHTML = '';
  });

  it('renders mapping table for selected broker', async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url =
        typeof input === 'string'
          ? input
          : input instanceof URL
            ? input.href
            : input instanceof Request
              ? input.url
              : String(input);
      if (url.includes('/api/symbol-mappings') && !url.includes('/export') && !url.includes('/import')) {
        return jsonResponse(mappingsPayload);
      }
      return new Response('not found', { status: 404 });
    });
    vi.stubGlobal('fetch', fetchMock);

    const host = document.createElement('div');
    document.body.append(host);

    const closed = openSymbolMappingDialog(host);
    await vi.waitFor(() => {
      expect(host.textContent).toContain('TX');
      expect(host.textContent).not.toContain('處理中');
    });

    expect(host.querySelector('#mc-mapping-title')?.textContent).toBe('商品轉換');
    expect(host.textContent).toContain('TXF');
    expect(host.querySelector('[data-broker-select]')).toBeTruthy();

    host.querySelector('[data-action="close"]')?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await closed;
    expect(host.querySelector('.owl-mc-dialog')).toBeNull();
  });

  it('add row defaults to auto mode in PUT payload', async () => {
    const captured: {
      putRows?: Array<{ chartSymbol: string; mode: string; orderSymbol: string | null }>;
    } = {};
    vi.stubGlobal('prompt', vi.fn(() => 'MXF'));
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url =
        typeof input === 'string'
          ? input
          : input instanceof URL
            ? input.href
            : input instanceof Request
              ? input.url
              : String(input);
      const method = (init?.method ?? 'GET').toUpperCase();
      if (url.includes('/api/symbol-mappings/fubon-1') && method === 'PUT') {
        captured.putRows = JSON.parse(String(init?.body ?? '')) as typeof captured.putRows;
        return jsonResponse({ mappings: captured.putRows });
      }
      if (url.includes('/api/symbol-mappings')) return jsonResponse(mappingsPayload);
      return new Response('not found', { status: 404 });
    });
    vi.stubGlobal('fetch', fetchMock);

    const host = document.createElement('div');
    document.body.append(host);
    void openSymbolMappingDialog(host);
    await vi.waitFor(() => {
      const btn = host.querySelector('[data-action="add"]') as HTMLButtonElement | null;
      expect(btn).toBeTruthy();
      expect(btn!.disabled).toBe(false);
    });

    host.querySelector('[data-action="add"]')?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await vi.waitFor(() => {
      expect(captured.putRows?.some((r) => r.chartSymbol === 'MXF')).toBe(true);
    });

    const added = captured.putRows!.find((r) => r.chartSymbol === 'MXF');
    expect(added).toBeDefined();
    expect(added!.mode).toBe('auto');
    expect(added!.orderSymbol).toBeNull();
  });
});