import { afterNextRender, ChangeDetectionStrategy, Component, effect, inject, untracked } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { ConfirmDialogModule } from 'primeng/confirmdialog';
import { ToastModule } from 'primeng/toast';
import { NetworkService } from '../../core/services/network.service';
import { NotifyService } from '../../core/services/notify.service';
import { PwaService } from '../../core/services/pwa.service';
import { NotificationCenter } from '../../core/notifications/notification-center.service';
import { Icon } from '../../shared/ui/icon/icon';
import { Footer } from '../footer/footer';
import { Header } from '../header/header';
import { MobileBottomNav } from '../mobile-bottom-nav/mobile-bottom-nav';
import { PwaBanner } from '../pwa-banner/pwa-banner';
import { TopLoadingBar } from '../top-loading-bar/top-loading-bar';

/** Public frame for every /:lang page: header, content, footer, mobile bottom nav, toasts, confirm dialog, PWA banner. */
@Component({
  selector: 're-shell',
  imports: [RouterOutlet, TranslocoPipe, ToastModule, ConfirmDialogModule, Header, Footer, MobileBottomNav, TopLoadingBar, Icon, PwaBanner],
  templateUrl: './shell.html',
  styleUrl: './shell.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Shell {
  protected readonly network = inject(NetworkService);
  private readonly notify = inject(NotifyService);
  private wasOffline = false;

  constructor() {
    // Always-on realtime for signed-in users (bell, chat badge, session revocation); starts / stops with the session.
    inject(NotificationCenter);

    // Install suggestion / update notice (browser only).
    const pwa = inject(PwaService);
    afterNextRender(() => pwa.init());

    effect(() => {
      const online = this.network.online();
      untracked(() => {
        if (!online) this.wasOffline = true;
        else if (this.wasOffline) { this.wasOffline = false; this.notify.success('errors.backOnline'); }
      });
    });
  }
}
