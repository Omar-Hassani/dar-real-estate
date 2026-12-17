import { ChangeDetectionStrategy, Component, computed, effect, input, signal } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { Icon } from '../../../../shared/ui/icon/icon';

/** Long descriptions are folded after ~8 lines; the full text is still in the HTML (SEO). */
@Component({
  selector: 're-listing-description',
  imports: [TranslocoPipe, Icon],
  templateUrl: './listing-description.html',
  styleUrl: './listing-description.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ListingDescription {
  readonly text = input<string | null | undefined>(null);

  protected readonly expanded = signal(false);
  protected readonly long = computed(() => {
    const t = this.text() ?? '';
    return t.length > 600 || t.split('\n').length > 8;
  });

  constructor() {
    // A different listing starts folded again.
    effect(() => {
      this.text();
      this.expanded.set(false);
    });
  }
}
