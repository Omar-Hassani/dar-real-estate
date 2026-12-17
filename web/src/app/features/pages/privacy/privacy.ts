import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { SeoService } from '../../../core/services/seo.service';
import { LegalPage } from '../components/legal-page/legal-page';

/** /:lang/privacy */
@Component({
  selector: 're-privacy',
  imports: [LegalPage],
  templateUrl: './privacy.html',
  styleUrl: './privacy.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Privacy {
  constructor() {
    const t = inject(TranslocoService);
    inject(SeoService).set({ title: t.translate('pages.privacy.title'), description: t.translate('pages.privacy.intro'), path: '/privacy' });
  }
}
