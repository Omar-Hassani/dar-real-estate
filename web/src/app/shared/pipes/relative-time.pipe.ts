import { inject, Pipe, PipeTransform } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';

/**
 * "منذ 3 أيام" / "3 days ago". Pass the current language as argument so the pure pipe re-runs on language change:
 *   {{ listing.publishedAt | relativeTime: lang() }}
 */
@Pipe({ name: 'relativeTime' })
export class RelativeTimePipe implements PipeTransform {
  private readonly transloco = inject(TranslocoService);

  transform(value: string | Date | null | undefined, _lang?: string): string {
    if (!value) return '';
    const date = typeof value === 'string' ? new Date(value) : value;
    const minutes = Math.floor((Date.now() - date.getTime()) / 60000);
    const t = (key: string, count?: number) => this.transloco.translate(key, { count });

    if (minutes < 1) return t('common.justNow');
    if (minutes < 60) return t('common.minutesAgo', minutes);
    const hours = Math.floor(minutes / 60);
    if (hours < 24) return t('common.hoursAgo', hours);
    const days = Math.floor(hours / 24);
    if (days === 1) return t('common.yesterday');
    if (days < 30) return t('common.daysAgo', days);
    return new Intl.DateTimeFormat(_lang === 'en' ? 'en-GB' : 'ar-SY-u-nu-latn', { day: 'numeric', month: 'short', year: 'numeric' }).format(date);
  }
}
