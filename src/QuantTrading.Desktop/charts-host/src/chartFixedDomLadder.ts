import type { MarketDepth } from 'openalgo-charts/trade';

const MAX_LEVELS = 5;
const ROW_PX = 22;

/** Widget top toolbar height inside `#terminal` (px). */
export const OWL_CHART_WIDGET_TOPBAR_PX = 48;
/** Approximate `BuySellButtons` panel height at default scale (px). */
export const OWL_BUY_SELL_PANEL_HEIGHT_PX = 48;

export function computeFixedDomLadderTopPx(
  buySellVisible: boolean,
  buySellMarginY: number,
): number {
  const gap = 8;
  if (!buySellVisible) return OWL_CHART_WIDGET_TOPBAR_PX + gap;
  return OWL_CHART_WIDGET_TOPBAR_PX + buySellMarginY + OWL_BUY_SELL_PANEL_HEIGHT_PX + gap;
}

export type ChartFixedDomLadderHandle = {
  element: HTMLElement;
  setVisible: (visible: boolean) => void;
  setTopPx: (top: number) => void;
  setDepth: (depth: MarketDepth | null) => void;
  destroy: () => void;
};

export function createChartFixedDomLadder(opts: {
  onLevelClick: (side: 'bid' | 'ask', price: number) => void;
}): ChartFixedDomLadderHandle {
  const panel = document.createElement('aside');
  panel.className = 'owl-fixed-dom-ladder';
  panel.hidden = true;
  panel.setAttribute('aria-label', '價格深度');

  const header = document.createElement('div');
  header.className = 'owl-fixed-dom-ladder__header';
  header.textContent = '深度';

  const asksHost = document.createElement('div');
  asksHost.className = 'owl-fixed-dom-ladder__asks';

  const mid = document.createElement('div');
  mid.className = 'owl-fixed-dom-ladder__mid';
  mid.textContent = '—';

  const bidsHost = document.createElement('div');
  bidsHost.className = 'owl-fixed-dom-ladder__bids';

  panel.append(header, asksHost, mid, bidsHost);

  let lastDepth: MarketDepth | null = null;

  function maxQty(depth: MarketDepth): number {
    const all = [...depth.bids, ...depth.asks].map((l) => l.qty);
    return Math.max(1, ...all);
  }

  function row(
    side: 'bid' | 'ask',
    price: number,
    qty: number,
    peak: number,
  ): HTMLButtonElement {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = `owl-fixed-dom-ladder__row owl-fixed-dom-ladder__row--${side}`;
    btn.style.minHeight = `${ROW_PX}px`;
    btn.dataset.side = side;
    btn.dataset.price = String(price);
    const intensity = Math.min(1, qty / peak);
    btn.style.setProperty('--owl-dom-heat', String(0.12 + intensity * 0.45));
    btn.innerHTML =
      side === 'ask'
        ? `<span class="owl-fixed-dom-ladder__qty">${qty}</span><span class="owl-fixed-dom-ladder__price">${formatPrice(price)}</span>`
        : `<span class="owl-fixed-dom-ladder__price">${formatPrice(price)}</span><span class="owl-fixed-dom-ladder__qty">${qty}</span>`;
    btn.addEventListener('click', () => opts.onLevelClick(side, price));
    return btn;
  }

  function render(): void {
    asksHost.replaceChildren();
    bidsHost.replaceChildren();
    if (!lastDepth) {
      mid.textContent = '—';
      return;
    }
    const peak = maxQty(lastDepth);
    mid.textContent = formatPrice(lastDepth.ltp);

    const asks = [...lastDepth.asks]
      .sort((a, b) => b.price - a.price)
      .slice(0, MAX_LEVELS);
    const bids = [...lastDepth.bids]
      .sort((a, b) => b.price - a.price)
      .slice(0, MAX_LEVELS);

    for (const level of asks) {
      asksHost.append(row('ask', level.price, level.qty, peak));
    }
    for (const level of bids) {
      bidsHost.append(row('bid', level.price, level.qty, peak));
    }
  }

  return {
    element: panel,
    setVisible(visible: boolean) {
      panel.hidden = !visible;
    },
    setTopPx(top: number) {
      panel.style.top = `${top}px`;
    },
    setDepth(depth: MarketDepth | null) {
      lastDepth = depth;
      render();
    },
    destroy() {
      panel.remove();
    },
  };
}

export function formatPrice(price: number): string {
  if (!Number.isFinite(price)) return '—';
  return Number.isInteger(price) ? String(price) : price.toFixed(2);
}

export const FIXED_DOM_LADDER_ROW_HEIGHT_PX = ROW_PX;