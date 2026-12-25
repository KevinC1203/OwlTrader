// @vitest-environment happy-dom
import { describe, expect, it, vi } from 'vitest';
import {
  createChartFixedDomLadder,
  FIXED_DOM_LADDER_ROW_HEIGHT_PX,
  formatPrice,
} from './chartFixedDomLadder';

describe('chartFixedDomLadder', () => {
  it('renders five readable rows per side at fixed row height', () => {
    const clicks: Array<{ side: string; price: number }> = [];
    const ladder = createChartFixedDomLadder({
      onLevelClick: (side, price) => clicks.push({ side, price }),
    });
    ladder.setDepth({
      ltp: 41159,
      bids: [1, 2, 3, 4, 5].map((i) => ({ price: 41159 - i, qty: i * 10 })),
      asks: [1, 2, 3, 4, 5].map((i) => ({ price: 41159 + i, qty: i * 8 })),
    });
    ladder.setVisible(true);
    document.body.append(ladder.element);

    const rows = ladder.element.querySelectorAll('.owl-fixed-dom-ladder__row');
    expect(rows.length).toBe(10);
    rows.forEach((row) => {
      const el = row as HTMLElement;
      expect(el.style.minHeight).toBe(`${FIXED_DOM_LADDER_ROW_HEIGHT_PX}px`);
    });

    const askBtn = ladder.element.querySelector<HTMLButtonElement>('.owl-fixed-dom-ladder__row--ask');
    askBtn?.click();
    expect(clicks).toEqual([{ side: 'ask', price: 41164 }]);

    ladder.destroy();
  });

  it('formatPrice keeps integers plain', () => {
    expect(formatPrice(41159)).toBe('41159');
  });
});