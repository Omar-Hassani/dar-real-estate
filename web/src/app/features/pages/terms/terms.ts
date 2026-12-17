import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { SeoService } from '../../../core/services/seo.service';
import { LegalPage } from '../components/legal-page/legal-page';

/** /:lang/terms */
@Component({
  selector: 're-terms',
  imports: [LegalPage],
  templateUrl: './terms.html',
  styleUrl: './terms.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Terms {
  constructor() {
    const t = inject(TranslocoService);
    inject(SeoService).set({ title: t.translate('pages.terms.title'), description: t.translate('pages.terms.intro'), path: '/terms' });
  }
}
