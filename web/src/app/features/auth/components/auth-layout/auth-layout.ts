import { ChangeDetectionStrategy, Component } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { Icon } from '../../../../shared/ui/icon/icon';
import { Logo } from '../../../../shared/ui/logo/logo';

/** Two-column auth frame: benefits panel (desktop) + the form card (projected). */
@Component({
  selector: 're-auth-layout',
  imports: [TranslocoPipe, Icon, Logo],
  templateUrl: './auth-layout.html',
  styleUrl: './auth-layout.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AuthLayout {}
