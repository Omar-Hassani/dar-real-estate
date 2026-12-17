import { ChangeDetectionStrategy, Component } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { Icon, IconName } from '../../../../shared/ui/icon/icon';

@Component({
  selector: 're-why-us',
  imports: [TranslocoPipe, Icon],
  templateUrl: './why-us.html',
  styleUrl: './why-us.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class WhyUs {
  protected readonly items: { key: string; icon: IconName }[] = [
    { key: 'verified', icon: 'shield-check' },
    { key: 'prices', icon: 'banknote' },
    { key: 'syrian', icon: 'zap' },
    { key: 'map', icon: 'map' }
  ];
}
