import { inject, Injectable, signal } from '@angular/core';
import { PlatformService } from './platform.service';

interface NetworkInformation { saveData?: boolean; effectiveType?: string }

/** Online/offline state and "data saver" detection (slow connections get thumbnails only, no autoplay). */
@Injectable({ providedIn: 'root' })
export class NetworkService {
  private readonly platform = inject(PlatformService);

  readonly online = signal(true);
  readonly saveData = signal(false);

  constructor() {
    const win = this.platform.window;
    if (!win) return;

    this.online.set(win.navigator.onLine);
    win.addEventListener('online', () => this.online.set(true));
    win.addEventListener('offline', () => this.online.set(false));

    const connection = (win.navigator as Navigator & { connection?: NetworkInformation }).connection;
    this.saveData.set(!!connection?.saveData || connection?.effectiveType === '2g' || connection?.effectiveType === 'slow-2g');
  }
}
