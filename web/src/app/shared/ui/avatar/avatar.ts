import { NgOptimizedImage } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** Profile photo / agency logo, with the name's initials when there is no image. */
@Component({
  selector: 're-avatar',
  imports: [NgOptimizedImage],
  templateUrl: './avatar.html',
  styleUrl: './avatar.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[class.rounded]': "shape() === 'rounded'",
    '[style.--avatar-size.px]': 'size()'
  }
})
export class Avatar {
  readonly src = input<string | null | undefined>(null);
  readonly name = input('');
  readonly size = input(48);
  /** circle for people, rounded square for agency logos */
  readonly shape = input<'circle' | 'rounded'>('circle');

  /** "مكتب الياسمين" → "مي", "Sami Haddad" → "SH" */
  protected readonly initials = computed(() =>
    this.name().trim().split(/\s+/).filter(Boolean).slice(0, 2).map(w => w[0]).join('').toUpperCase());
}
