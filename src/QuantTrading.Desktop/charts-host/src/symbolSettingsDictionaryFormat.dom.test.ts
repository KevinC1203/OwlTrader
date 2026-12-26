// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import { readDictionaryFromDom, renderDictionaryPanel } from './symbolSettingsDictionary';

describe('symbol dictionary contract format UI', () => {
  it('renders month and year format dropdowns in Traditional Chinese', () => {
    document.body.innerHTML = renderDictionaryPanel({
      entries: [],
      selectedRoot: 'TXF',
      draft: {
        symbolRoot: 'TXF',
        monthCodeScheme: 'taifex_a_to_l',
        yearFormat: 'one_digit',
      },
      isNew: false,
      statusMessage: '',
      statusOk: true,
    });

    expect(document.getElementById('sym-dict-month-scheme')).not.toBeNull();
    expect(document.getElementById('sym-dict-year-format')).not.toBeNull();
    const monthHtml = (document.getElementById('sym-dict-month-scheme') as HTMLSelectElement).innerHTML;
    expect(monthHtml).toContain('A–L（期交所／富邦）');
    expect(monthHtml).toContain('taifex_a_to_l');
    expect(monthHtml).not.toContain('數字月份');
    expect(monthHtml).not.toContain('numeric');
    const yearHtml = (document.getElementById('sym-dict-year-format') as HTMLSelectElement).innerHTML;
    expect(yearHtml).toContain('1 碼（7）');
    expect(yearHtml).toContain('one_digit');
  });

  it('readDictionaryFromDom includes monthCodeScheme and yearFormat', () => {
    document.body.innerHTML = `
      <input id="sym-dict-root" value="TXF" />
      <input id="sym-dict-display" value="" />
      <select id="sym-dict-asset"><option selected>Futures</option></select>
      <input id="sym-dict-exchange" value="TAIFEX" />
      <input id="sym-dict-psd" value="1" />
      <input id="sym-dict-minmov" value="1" />
      <input id="sym-dict-bpv" value="200" />
      <input id="sym-dict-currency" value="TWD" />
      <input id="sym-dict-prefix" value="TXF" />
      <select id="sym-dict-month-scheme">
        <option value="cme_f_to_z">x</option>
        <option value="taifex_a_to_l" selected>x</option>
      </select>
      <select id="sym-dict-year-format">
        <option value="one_digit" selected>x</option>
      </select>
    `;
    const dto = readDictionaryFromDom();
    expect(dto.monthCodeScheme).toBe('taifex_a_to_l');
    expect(dto.yearFormat).toBe('one_digit');
  });
});