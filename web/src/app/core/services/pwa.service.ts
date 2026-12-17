import { computed, inject, Injectable, signal } from '@angular/core';
import { SwUpdate, VersionReadyEvent } from '@angular/service-worker';
import { filter } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { PlatformService } from './platform.service';

/** Chrome / Edge / Samsung Internet event (not in the TS DOM lib). */
interface BeforeInstallPromptEvent extends Event {
  prompt(): Promise<void>;
  readonly userChoice: Promise<{ outcome: 'accepted' | 'dismissed' }>;
}

const VISITS_KEY = 'pwa-visits';
const DISMISSED_KEY = 'pwa-install-dismissed';
const DISMISS_DAYS = 30;

/**
 * Progressive Web App helpers:
 *  - "new version ready" → the user reloads when convenient (never in the middle of filling a form);
 *  - install suggestion at a good moment: from the 2nd visit or once signed in, never on the first page view,
 *    hidden for 30 days after "Not now". iPhone Safari has no install event → short "Share → Add to Home Screen" hint.
 */
@Injectable({ providedIn: 'root' })
export class PwaService {
  private readonly platform = inject(PlatformService);
  private readonly auth = inject(AuthService);
  private readonly swUpdate = inject(SwUpdate);

  readonly updateReady = signal(false);
  private readonly deferredPrompt = signal<BeforeInstallPromptEvent | null>(null);
  private readonly dismissed = signal(false);
  private readonly engaged = signal(false);
  private readonly ios = signal(false);
  private readonly standalone = signal(false);

  /** What the banner should show (update wins over install). */
  readonly banner = computed<'update' | 'install' | 'ios' | null>(() => {
    if (this.updateReady()) return 'update';
    if (this.standalone() || this.dismissed()) return null;
    if (!(this.engaged() || this.auth.isLoggedIn())) return null;
    if (this.deferredPrompt()) return 'install';
    return this.ios() ? 'ios' : null;
  });

  /** Called once from the shell (browser only). */
  init(): void {
    const win = this.platform.window;
    if (!win) return;

    this.standalone.set(win.matchMedia('(display-mode: standalone)').matches || (win.navigator as { standalone?: boolean }).standalone === true);
    this.ios.set(/iphone|ipad|ipod/i.test(win.navigator.userAgent) && !/crios|fxios|edgios/i.test(win.navigator.userAgent));
    this.dismissed.set(this.recentlyDismissed());
    this.engaged.set(this.countVisit() >= 2);

    win.addEventListener('beforeinstallprompt', event => {
      event.preventDefault();               // we show our own, better-timed prompt
      this.deferredPrompt.set(event as BeforeInstallPromptEvent);
    });
    win.addEventListener('appinstalled', () => {
      this.deferredPrompt.set(null);
      this.standalone.set(true);
    });

    if (this.swUpdate.isEnabled) {
      this.swUpdate.versionUpdates
        .pipe(filter((e): e is VersionReadyEvent => e.type === 'VERSION_READY'))
        .subscribe(() => this.updateReady.set(true));
      // A broken cache can't be recovered in place: reload to get a clean copy.
      this.swUpdate.unrecoverable.subscribe(() => win.location.reload());
    }
  }

  async install(): Promise<void> {
    const prompt = this.deferredPrompt();
    if (!prompt) return;
    await prompt.prompt();
    const { outcome } = await prompt.userChoice;
    this.deferredPrompt.set(null);
    if (outcome === 'dismissed') this.dismiss();
  }

  dismiss(): void {
    this.dismissed.set(true);
    this.write(DISMISSED_KEY, String(Date.now()));
  }

  reload(): void {
    this.platform.window?.location.reload();
  }

  private countVisit(): number {
    // One count per browser session (sessionStorage marks the session).
    const session = this.platform.window?.sessionStorage;
    let visits = Number(this.read(VISITS_KEY) ?? '0');
    try {
      if (session && !session.getItem(VISITS_KEY)) {
        session.setItem(VISITS_KEY, '1');
        visits += 1;
        this.write(VISITS_KEY, String(visits));
      }
    } catch { /* storage blocked: treat as a first visit */ }
    return visits;
  }

  private recentlyDismissed(): boolean {
    const at = Number(this.read(DISMISSED_KEY) ?? '0');
    return at > 0 && Date.now() - at < DISMISS_DAYS * 864e5;
  }

  private read(key: string): string | null {
    try { return this.platform.window?.localStorage.getItem(key) ?? null; } catch { return null; }
  }

  private write(key: string, value: string): void {
    try { this.platform.window?.localStorage.setItem(key, value); } catch { /* ignore */ }
  }
}
