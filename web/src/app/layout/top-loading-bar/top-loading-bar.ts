import { ChangeDetectionStrategy, Component, effect, inject, signal } from '@angular/core';
import { LoadingService } from '../../core/services/loading.service';

/** Thin indeterminate bar at the very top while API calls run (shown after 150 ms to avoid flicker). */
@Component({
  selector: 're-top-loading-bar',
  templateUrl: './top-loading-bar.html',
  styleUrl: './top-loading-bar.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class TopLoadingBar {
  private readonly loading = inject(LoadingService);
  protected readonly visible = signal(false);
  private timer?: ReturnType<typeof setTimeout>;

  constructor() {
    effect(onCleanup => {
      const active = this.loading.isLoading();
      clearTimeout(this.timer);
      if (active) this.timer = setTimeout(() => this.visible.set(true), 150);
      else this.visible.set(false);
      onCleanup(() => clearTimeout(this.timer));
    });
  }
}
