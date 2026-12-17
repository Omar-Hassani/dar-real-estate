import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { LanguageService } from '../../../core/i18n/language.service';
import { Icon } from '../icon/icon';

/** One tap switches ar ⇄ en on the same page (URL prefix changes, no reload). */
@Component({
  selector: 're-language-switcher',
  imports: [TranslocoPipe, Icon],
  templateUrl: './language-switcher.html',
  styleUrl: './language-switcher.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class LanguageSwitcher {
  protected readonly language = inject(LanguageService);
  /** Show the label next to the globe icon. */
  readonly showLabel = input(true);
}
