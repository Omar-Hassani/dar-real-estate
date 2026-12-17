import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { ToggleSwitchModule } from 'primeng/toggleswitch';
import { finalize } from 'rxjs';
import { NotificationChannel, NotificationSettingsDto, NotificationType, PreferenceUpdate } from '../../../../core/api/models';
import { NotificationCenter } from '../../../../core/notifications/notification-center.service';
import { PushService } from '../../../../core/notifications/push.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { PlatformService } from '../../../../core/services/platform.service';
import { SeoService } from '../../../../core/services/seo.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';

const CHANNELS: NotificationChannel[] = ['InApp', 'Push', 'Email', 'Sms'];
/** Common zones for Syrians at home and abroad; the user's own zone is added when it is not listed. */
const ZONES = ['Asia/Damascus', 'Asia/Beirut', 'Asia/Amman', 'Europe/Istanbul', 'Asia/Riyadh', 'Asia/Dubai',
  'Europe/Berlin', 'Europe/Stockholm', 'Europe/London', 'America/Toronto'];

const key = (type: NotificationType, channel: NotificationChannel) => `${type}|${channel}`;

/** /dashboard/notifications/settings — type × channel matrix, quiet hours, sound, weekly digest. */
@Component({
  selector: 're-notification-settings',
  imports: [FormsModule, RouterLink, TranslocoPipe, LocalizePipe, ToggleSwitchModule, Icon],
  templateUrl: './notification-settings.html',
  styleUrl: './notification-settings.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class NotificationSettings {
  private readonly center = inject(NotificationCenter);
  private readonly notify = inject(NotifyService);
  private readonly transloco = inject(TranslocoService);
  private readonly platform = inject(PlatformService);

  protected readonly channels = CHANNELS;
  protected readonly settings = signal<NotificationSettingsDto | null>(null);
  protected readonly failed = signal(false);
  protected readonly saving = signal(false);

  // Editable copy
  protected readonly cells = signal<Record<string, boolean>>({});
  protected readonly quietEnabled = signal(false);
  protected readonly quietStart = signal('22:00');
  protected readonly quietEnd = signal('07:00');
  protected readonly timeZone = signal('Asia/Damascus');
  protected readonly sound = signal(true);
  protected readonly digest = signal(false);

  protected readonly zones = computed(() => {
    const list = [...ZONES];
    const own = this.browserZone();
    for (const z of [this.timeZone(), own]) if (z && !list.includes(z)) list.push(z);
    return list;
  });

  protected readonly quietInvalid = computed(() => this.quietEnabled() && (!this.quietStart() || !this.quietEnd()));

  protected readonly push = inject(PushService);
  protected readonly testing = signal(false);

  constructor() {
    inject(SeoService).set({ title: this.transloco.translate('notifications.prefs.title'), noIndex: true });
    this.load();
    this.push.load();
  }

  protected async enablePush(): Promise<void> {
    try {
      await this.push.enable();
      if (this.push.state() === 'on') {
        this.notify.success('notifications.push.enabled');
        this.load(); // device count
      }
    } catch {
      // Permission refused / dismissed, or the push service is unreachable.
      this.notify.warn(this.push.state() === 'denied' ? 'notifications.push.state.denied' : 'notifications.push.failed');
    }
  }

  protected async disablePush(): Promise<void> {
    await this.push.disable();
    this.notify.success('notifications.push.disabled');
    this.load();
  }

  protected async testPush(): Promise<void> {
    this.testing.set(true);
    try {
      const result = await this.push.test();
      this.notify.success('notifications.push.testSent', { count: result.sent });
    } catch {
      /* the API error is already shown */
    } finally {
      this.testing.set(false);
    }
  }

  protected load(): void {
    this.failed.set(false);
    this.center.getSettings().subscribe({
      next: s => this.apply(s),
      error: () => this.failed.set(true)
    });
  }

  protected isOn(type: NotificationType, channel: NotificationChannel): boolean {
    return this.cells()[key(type, channel)] ?? false;
  }

  protected toggle(type: NotificationType, channel: NotificationChannel, on: boolean): void {
    this.cells.update(c => ({ ...c, [key(type, channel)]: on }));
  }

  protected zoneLabel(zone: string): string {
    const label = this.transloco.translate(`notifications.prefs.timeZones.${zone}`);
    return label.startsWith('notifications.') ? zone : label;
  }

  protected save(): void {
    const s = this.settings();
    if (!s || this.saving() || this.quietInvalid()) return;

    const preferences: PreferenceUpdate[] = [];
    for (const row of s.types) {
      for (const cell of row.channels) {
        if (cell.locked) continue;
        preferences.push({ type: row.type, channel: cell.channel, enabled: this.isOn(row.type, cell.channel) });
      }
    }

    this.saving.set(true);
    this.center.saveSettings({
      preferences,
      quietHoursEnabled: this.quietEnabled(),
      quietHoursStart: this.quietEnabled() ? this.quietStart() : null,
      quietHoursEnd: this.quietEnabled() ? this.quietEnd() : null,
      timeZone: this.timeZone(),
      soundEnabled: this.sound(),
      weeklyDigestEnabled: this.digest()
    }).pipe(finalize(() => this.saving.set(false))).subscribe(saved => {
      this.apply(saved);
      this.notify.success('notifications.prefs.saved');
    });
  }

  private apply(s: NotificationSettingsDto): void {
    this.settings.set(s);
    const cells: Record<string, boolean> = {};
    for (const row of s.types) for (const c of row.channels) cells[key(row.type, c.channel)] = c.enabled;
    this.cells.set(cells);
    this.quietEnabled.set(s.quietHoursEnabled);
    this.quietStart.set(s.quietHoursStart ?? '22:00');
    this.quietEnd.set(s.quietHoursEnd ?? '07:00');
    // First visit: suggest the device's own zone (Syrians abroad), otherwise keep the saved one.
    this.timeZone.set(s.quietHoursEnabled || s.timeZone !== 'Asia/Damascus' ? s.timeZone : (this.browserZone() ?? s.timeZone));
    this.sound.set(s.soundEnabled);
    this.digest.set(s.weeklyDigestEnabled);
  }

  private browserZone(): string | null {
    if (!this.platform.isBrowser) return null;
    try {
      return Intl.DateTimeFormat().resolvedOptions().timeZone || null;
    } catch {
      return null;
    }
  }
}
