import type {
  Bar,
  BarsPage,
  BarsPageRequest,
  BarsRequest,
  DataFeed,
  SymbolMatch,
  SymbolSearchRequest,
  UnsubscribeFn,
} from 'openalgo-charts';

function chartSession(): string {
  return (globalThis as { __OWL_CHART_SESSION__?: string }).__OWL_CHART_SESSION__ ?? 'regular';
}

function apiBase(): string {
  const fromWindow = (globalThis as { __OWL_CHART_API__?: string }).__OWL_CHART_API__;
  if (fromWindow) return fromWindow.replace(/\/$/, '');
  const params = new URLSearchParams(globalThis.location.search);
  return (params.get('api') ?? globalThis.location.origin).replace(/\/$/, '');
}

async function fetchJson<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(`${apiBase()}${path}`, {
    ...init,
    headers: { Accept: 'application/json', ...(init?.headers ?? {}) },
  });
  if (!response.ok) {
    const text = await response.text();
    throw new Error(text || `HTTP ${response.status}`);
  }
  return (await response.json()) as T;
}

type OwlBar = Bar;

export class OwlTraderDataFeed implements DataFeed {
  async getBars(req: BarsRequest): Promise<Bar[]> {
    const params = new URLSearchParams({
      symbol: req.symbol,
      exchange: req.exchange,
      interval: req.interval,
    });
    if (req.from !== undefined) params.set('from', String(req.from));
    if (req.to !== undefined) params.set('to', String(req.to));
    if (req.countBack !== undefined) params.set('countBack', String(req.countBack));
    params.set('session', chartSession());
    const data = await fetchJson<{ bars: OwlBar[] }>(`/api/bars?${params.toString()}`);
    return data.bars;
  }

  async getBarsPage(req: BarsPageRequest): Promise<BarsPage> {
    const params = new URLSearchParams({
      symbol: req.symbol,
      exchange: req.exchange,
      interval: req.interval,
      before: String(req.before),
      countBack: String(req.countBack),
    });
    params.set('session', chartSession());
    return fetchJson<BarsPage>(`/api/bars/page?${params.toString()}`);
  }

  async searchSymbols(request: SymbolSearchRequest): Promise<SymbolMatch[]> {
    const params = new URLSearchParams({ q: request.query });
    const data = await fetchJson<{ matches: SymbolMatch[] }>(`/api/symbols/search?${params.toString()}`, {
      signal: request.signal,
    });
    return data.matches;
  }

  subscribeBars(
    req: BarsRequest,
    onBar: (bar: Bar) => void,
  ): UnsubscribeFn {
    const params = new URLSearchParams({
      symbol: req.symbol,
      exchange: req.exchange,
      interval: req.interval,
    });
    const account = (globalThis as { __OWL_CHART_ACCOUNT__?: string }).__OWL_CHART_ACCOUNT__;
    if (account) params.set('accountId', account);
    params.set('session', chartSession());

    const source = new EventSource(`${apiBase()}/api/stream/bars?${params.toString()}`);
    source.onmessage = (event) => {
      try {
        const payload = JSON.parse(event.data) as { bar: OwlBar };
        if (payload.bar) onBar(payload.bar);
      } catch {
        // ignore malformed events
      }
    };
    return () => source.close();
  }
}