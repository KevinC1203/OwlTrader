import type { WidgetTranslator } from 'openalgo-charts/widget';

function applyValues(template: string, values: Readonly<Record<string, string | number>>): string {
  return template.replace(/\{(\w+)\}/g, (_, name: string) => {
    const v = values[name];
    return v === undefined ? `{${name}}` : String(v);
  });
}

const ZH_TW_ORDER_MENU: Record<string, string> = {
  'Buy market': '買進市價',
  'Sell market': '賣出市價',
  'Buy limit at {price}': '買進限價 {price}',
  'Sell limit at {price}': '賣出限價 {price}',
  'Buy stop at {price}': '買進停損 {price}',
  'Sell stop at {price}': '賣出停損 {price}',
};

/** Traditional Chinese labels for openalgo widget order context-menu rows. */
export function owlChartWidgetTranslator(): WidgetTranslator {
  return (key, fallback, values) => {
    const template = ZH_TW_ORDER_MENU[key];
    if (template) return applyValues(template, values);
    return fallback;
  };
}