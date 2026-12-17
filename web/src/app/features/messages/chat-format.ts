/** Date / time labels of the chat (Latin digits in Arabic, like the rest of the site). */

const timeFormats = new Map<string, Intl.DateTimeFormat>();
const dayFormats = new Map<string, Intl.DateTimeFormat>();

/** "14:05" */
export function clockTime(iso: string, locale: string): string {
  let format = timeFormats.get(locale);
  if (!format) {
    format = new Intl.DateTimeFormat(locale, { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
    timeFormats.set(locale, format);
  }
  return format.format(new Date(iso));
}

/** Local calendar day, e.g. "2026-11-18" — used to group messages under day separators. */
export function dayKey(iso: string): string {
  const d = new Date(iso);
  return `${d.getFullYear()}-${d.getMonth() + 1}-${d.getDate()}`;
}

/** "today" / "yesterday" / "18 Nov 2026". Returns a translation key or a formatted date. */
export function dayLabel(iso: string, locale: string): { key?: 'today' | 'yesterday'; text?: string } {
  const date = new Date(iso);
  const today = new Date();
  const yesterday = new Date(today.getFullYear(), today.getMonth(), today.getDate() - 1);
  if (dayKey(iso) === dayKey(today.toISOString())) return { key: 'today' };
  if (dayKey(iso) === dayKey(yesterday.toISOString())) return { key: 'yesterday' };

  let format = dayFormats.get(locale);
  if (!format) {
    format = new Intl.DateTimeFormat(locale, { day: 'numeric', month: 'long', year: 'numeric' });
    dayFormats.set(locale, format);
  }
  return { text: format.format(date) };
}

/** Inbox time: "14:05" today, "yesterday", otherwise a short date. */
export function inboxTime(iso: string, locale: string, yesterdayLabel: string): string {
  const label = dayLabel(iso, locale);
  if (label.key === 'today') return clockTime(iso, locale);
  if (label.key === 'yesterday') return yesterdayLabel;
  return new Intl.DateTimeFormat(locale, { day: 'numeric', month: 'short' }).format(new Date(iso));
}
