import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { PwaService } from '../../core/services/pwa.service';
import { Icon } from '../../shared/ui/icon/icon';
import { Logo } from '../../shared/ui/logo/logo';

/** Bottom banner: "new version — reload" or "install Dar" (iPhone: how to add it to the home screen). */
@Component({
  selector: 're-pwa-banner',
  imports: [TranslocoPipe, Icon, Logo],
  templateUrl: './pwa-banner.html',
  styleUrl: './pwa-banner.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class PwaBanner {
  protected readonly pwa = inject(PwaService);
}
