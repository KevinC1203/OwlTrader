let topModalZIndex = 10010;

/** Raises `overlay` above any other modal (optimizer, optimization report, backtest report). */
export function bringModalToFront(overlay: HTMLElement): void {
  topModalZIndex += 1;
  overlay.style.zIndex = String(topModalZIndex);
}

/** Used by tests to reset stacking between cases. */
export function resetModalStackForTests(base = 10010): void {
  topModalZIndex = base;
}