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
});