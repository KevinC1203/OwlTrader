import { getJson } from './settingsApi';
import type { SymbolDto, SymbolSearchMatch } from './symbolSettingsPage';

export type ChartSymbolMeta = {
  symbol: string;
  displayName: string;
  exchange: string;
};

/** Omit displayName when empty or identical to symbol (case-insensitive). */
export function effectiveDisplayName(symbol: string, displayName?: string | null): string {
  const sym = symbol.trim();
  const name = (displayName ?? '').trim();
  if (!name) return '';
  if (name.toUpperCase() === sym.toUpperCase()) return '';
  return name;
}

export function formatChartLegendLine(parts: {
  symbol: string;
  displayName?: string | null;
  interval: string;
  exchange: string;
}): string {
  const sym = parts.symbol.trim();
  const interval = parts.interval.trim();
  const exchange = parts.exchange.trim();
  const name = effectiveDisplayName(sym, parts.displayName);
  const segments = [sym];
  if (name) segments.push(name);
  if (interval) segments.push(interval);
  if (exchange) segments.push(exchange);
  return segments.join(' · ');
}

export function formatToolbarMeta(displayName: string, exchange: string): string {
  const name = displayName.trim();
  const ex = exchange.trim();
  if (name && ex) return `${name} · ${ex}`;
  if (name) return name;
  return ex;
}

export function mergeDisplayNameHint(resolved: string, hint?: string | null): string {
  const fromApi = resolved.trim();
  if (fromApi) return fromApi;
  return (hint ?? '').trim();
}

export async function resolveChartSymbolMeta(
  symbol: string,
  exchangeHint?: string,
): Promise<ChartSymbolMeta> {
  const sym = symbol.trim();
  const fallbackExchange = (exchangeHint ?? '').trim() || 'TAIFEX';
  if (!sym) {
    return { symbol: '', displayName: '', exchange: fallbackExchange };
  }

  try {
    const detail = await getJson<SymbolDto>(`/api/symbols/${encodeURIComponent(sym)}`);
    const resolvedSymbol = detail.symbol?.trim() || sym;
    const rawName = detail.displayName?.trim() ?? '';
    return {
      symbol: resolvedSymbol,
      displayName: rawName,
      exchange: detail.exchange?.trim() || fallbackExchange,
    };
  } catch {
    // fall through to search
  }

  try {
    const search = await getJson<{ matches?: SymbolSearchMatch[] }>(
      `/api/symbols/search?q=${encodeURIComponent(sym)}`,
    );
    const hit = search.matches?.find((m) => (m.symbol ?? '').toUpperCase() === sym.toUpperCase());
    if (hit) {
      return {
        symbol: hit.symbol?.trim() || sym,
        displayName: (hit.name ?? '').trim(),
        exchange: hit.exchange?.trim() || fallbackExchange,
      };
    }
  } catch {
    // ignore
  }

  return { symbol: sym, displayName: '', exchange: fallbackExchange };
}

export type ChartSymbolDisplayHandle = {
  update: () => void;
  destroy: () => void;
};

export type ChartSymbolDisplayState = () => {
  symbol: string;
  displayName: string;
  exchange: string;
  interval: string;
};

export function mountChartSymbolDisplay(
  widgetRoot: HTMLElement,
  getState: ChartSymbolDisplayState,
): ChartSymbolDisplayHandle {
  const chartEl = widgetRoot.querySelector('.oac-chart');
  if (!(chartEl instanceof HTMLElement)) {
    throw new Error('Chart pane (.oac-chart) not found');
  }

  const legend = document.createElement('div');
  legend.className = 'owl-chart-instrument-legend';
  legend.setAttribute('aria-live', 'polite');
  chartEl.append(legend);

  const symWrap = widgetRoot.querySelector('.oac-sym');
  const nativeExchange = symWrap?.querySelector('.oac-sym__ex');
  if (nativeExchange instanceof HTMLElement) {
    nativeExchange.hidden = true;
  }

  let topbarMeta = symWrap?.querySelector('.owl-chart-topbar-meta');
  if (!(topbarMeta instanceof HTMLElement) && symWrap) {
    topbarMeta = document.createElement('span');
    topbarMeta.className = 'owl-chart-topbar-meta';
    symWrap.insertBefore(topbarMeta, nativeExchange ?? null);
  }

  const update = (): void => {
    const { symbol, displayName, exchange, interval } = getState();
    const legendLine = formatChartLegendLine({ symbol, displayName, interval, exchange });
    legend.textContent = legendLine;
    legend.title = legendLine;
    legend.hidden = !legendLine;

    if (topbarMeta instanceof HTMLElement) {
      const shownName = effectiveDisplayName(symbol, displayName) || displayName.trim();
      const metaLine = formatToolbarMeta(shownName, exchange);
      topbarMeta.textContent = metaLine;
      topbarMeta.title = metaLine;
      topbarMeta.hidden = !metaLine;
    }
  };

  update();

  return {
    update,
    destroy: () => {
      legend.remove();
      if (topbarMeta instanceof HTMLElement) {
        topbarMeta.remove();
      }
      if (nativeExchange instanceof HTMLElement) {
        nativeExchange.hidden = false;
      }
    },
  };
}

/** Push indicator legend rows below the host instrument line on the price pane. */
export function chartLegendOffsetPx(): { top: number; left: number } {
  return { top: 30, left: 8 };
}