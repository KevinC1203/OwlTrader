// @vitest-environment happy-dom
import { describe, expect, it, beforeEach, afterEach } from 'vitest';
import { bindQmDropdowns } from './symbolSettingsQmDropdown';

describe('symbolSettingsQmDropdown', () => {
  beforeEach(() => {
    document.body.innerHTML = `
      <div class="owl-qm__dropdown">
        <button type="button" class="owl-qm__dropdown-trigger" aria-expanded="false">Open</button>
        <div class="owl-qm__dropdown-menu" hidden>
          <button type="button" id="menu-item">Item</button>
        </div>
      </div>`;
  });

  afterEach(() => {
    document.body.innerHTML = '';
  });

  it('REQ_QmDropdown_AC01_closesOnItemClickAndEscape', () => {
    const cleanup = bindQmDropdowns(document);
    const trigger = document.querySelector<HTMLButtonElement>('.owl-qm__dropdown-trigger')!;
    const menu = document.querySelector<HTMLElement>('.owl-qm__dropdown-menu')!;
    trigger.click();
    expect(menu.hidden).toBe(false);
    document.getElementById('menu-item')!.click();
    expect(menu.hidden).toBe(true);
    trigger.click();
    expect(menu.hidden).toBe(false);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(menu.hidden).toBe(true);
    cleanup();
  });

  it('REQ_QmDropdown_AC02_closesOnOutsideClick', () => {
    const cleanup = bindQmDropdowns(document);
    const trigger = document.querySelector<HTMLButtonElement>('.owl-qm__dropdown-trigger')!;
    const menu = document.querySelector<HTMLElement>('.owl-qm__dropdown-menu')!;
    trigger.click();
    document.body.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    expect(menu.hidden).toBe(true);
    cleanup();
  });
});