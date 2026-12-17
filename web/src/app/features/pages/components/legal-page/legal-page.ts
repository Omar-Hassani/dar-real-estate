import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LanguageService } from '../../../../core/i18n/language.service';

export interface LegalSection {
  id: string;
  title: string;
  paragraphs: string[];
  items?: string[];
}

/**
 * Long legal text (terms, privacy) from the translation files: table of contents with anchor links,
 * numbered sections, "last updated" date. Readable line length; prints cleanly.
 */
@Component({
  selector: 're-legal-page',
  imports: [RouterLink, TranslocoPipe],
  templateUrl: './legal-page.html',
  styleUrl: './legal-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class LegalPage {
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);

  /** Translation key prefix, e.g. "pages.terms" (expects title, intro, updated, sections[]) */
  readonly prefix = input.required<string>();

  protected readonly sections = computed<LegalSection[]>(() => {
    this.language.lang();
    const value = this.transloco.translateObject(`${this.prefix()}.sections`);
    return Array.isArray(value) ? (value as LegalSection[]) : [];
  });

  protected readonly updated = computed(() => {
    this.language.lang();
    const iso = this.transloco.translate(`${this.prefix()}.updatedOn`);
    return new Intl.DateTimeFormat(this.language.locale(), { year: 'numeric', month: 'long', day: 'numeric' }).format(new Date(iso));
  });
}
