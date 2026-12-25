import type { WidgetTranslator } from 'openalgo-charts/widget';

const ZH_TW_ORDER_MENU: Record<string, string> = {
  Trade: '交易',
  'Buy market': '買進市價',
  'Sell market': '賣出市價',
  'Buy limit at {price}': '買進限價 {price}',
  'Sell limit at {price}': '賣出限價 {price}',
  'Buy stop at {price}': '買進停損 {price}',
  'Sell stop at {price}': '賣出停損 {price}',
  'Order entry is locked by the host': '主機已鎖定下單',
  'Order entry is locked during replay': '重播期間已鎖定下單',
  'Order entry is unavailable': '下單功能無法使用',
};

/** Traditional Chinese labels for openalgo widget order context-menu rows. */
export function owlChartWidgetTranslator(): WidgetTranslator {
  return (key, fallback) => {
    const template = ZH_TW_ORDER_MENU[key];
    if (template !== undefined) return template;
    return fallback;
  };
}