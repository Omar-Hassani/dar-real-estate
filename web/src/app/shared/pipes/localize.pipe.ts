import { inject, Pipe, PipeTransform } from '@angular/core';
import { LanguageService } from '../../core/i18n/language.service';

/**
 * Prefixes a route with the current language: 'search' | localize → ['/', 'ar', 'search'].
 * Impure on purpose: it must react when the language changes while the layout stays mounted (cheap: array build only).
 */
@Pipe({ name: 'localize', pure: false })
export class LocalizePipe implements PipeTransform {
  private readonly language = inject(LanguageService);

  transform(path: string | readonly unknown[] = ''): unknown[] {
    return this.language.link(path);
  }
}
