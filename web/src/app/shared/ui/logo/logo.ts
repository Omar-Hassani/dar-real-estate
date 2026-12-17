import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

/** Brand mark (Damascene arch with a lit window) + translated name. */
@Component({
  selector: 're-logo',
  imports: [TranslocoPipe],
  templateUrl: './logo.html',
  styleUrl: './logo.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Logo {
  readonly size = input(34);
  readonly showName = input(true);
}
