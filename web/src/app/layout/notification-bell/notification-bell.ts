import { ChangeDetectionStrategy, Component, ElementRef, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { NotificationDto } from '../../core/api/models';
import { LanguageService } from '../../core/i18n/language.service';
import { NOTIFICATION_ICONS, NotificationCenter } from '../../core/notifications/notification-center.service';
import { NotifyService } from '../../core/services/notify.service';
import { LocalizePipe } from '../../shared/pipes/localize.pipe';
import { RelativeTimePipe } from '../../shared/pipes/relative-time.pipe';
import { Icon } from '../../shared/ui/icon/icon';

/** Header bell: unread badge, latest notifications in a panel, "mark all as read", links to the page and settings. */
@Component({
  selector: 're-notification-bell',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, RelativeTimePipe, Icon],
  templateUrl: './notification-bell.html',
  styleUrl: './notification-bell.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(document:keydown.escape)': 'close()',
    '(document:click)': 'onDocumentClick($event)'
  }
})
export class NotificationBell {
  protected readonly center = inject(NotificationCenter);
  protected readonly language = inject(LanguageService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly notify = inject(NotifyService);

  protected readonly open = signal(false);
  protected readonly icons = NOTIFICATION_ICONS;
  protected readonly placeholders = [1, 2, 3];

  protected toggle(): void {
    const next = !this.open();
    this.open.set(next);
    this.center.bellOpen.set(next);
    if (next) {
      // The panel shows the same items: clear the toasts that would sit on top of it. Always fresh (one small page).
      this.notify.clear();
      this.center.loadRecent();
    }
  }

  protected close(): void {
    this.open.set(false);
    this.center.bellOpen.set(false);
  }

  protected onDocumentClick(event: MouseEvent): void {
    if (this.open() && !this.host.nativeElement.contains(event.target as Node)) this.close();
  }

  protected select(n: NotificationDto): void {
    this.close();
    this.center.open(n);
  }

  protected markAll(): void {
    this.center.markAllRead().subscribe();
  }
}
