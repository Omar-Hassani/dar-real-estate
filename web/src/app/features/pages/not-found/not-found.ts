import { ChangeDetectionStrategy, Component, inject, OnInit, RESPONSE_INIT } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { SeoService } from '../../../core/services/seo.service';
import { LocalizePipe } from '../../../shared/pipes/localize.pipe';
import { Icon } from '../../../shared/ui/icon/icon';

@Component({
  selector: 're-not-found',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Icon],
  templateUrl: './not-found.html',
  styleUrl: './not-found.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class NotFound implements OnInit {
  private readonly seo = inject(SeoService);
  private readonly transloco = inject(TranslocoService);
  /** Server only: lets SSR answer with a real HTTP 404 (crawlers must not index missing pages). */
  private readonly responseInit = inject(RESPONSE_INIT, { optional: true });

  ngOnInit(): void {
    if (this.responseInit) this.responseInit.status = 404;
    this.seo.set({ title: this.transloco.translate('errors.notFound'), noIndex: true });
  }
}
