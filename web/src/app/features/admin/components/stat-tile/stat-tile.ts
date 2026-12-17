import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';

/** One headline number (label · value · optional hint), optionally linking to the page that acts on it. */
@Component({
  selector: 're-stat-tile',
  imports: [NgTemplateOutlet, RouterLink, LocalizePipe, Icon],
  templateUrl: './stat-tile.html',
  styleUrl: './stat-tile.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class StatTile {
  /** Already translated */
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly hint = input<string | null>(null);
  readonly icon = input('chart');
  /** Path under /:lang (e.g. "admin/moderation") */
  readonly link = input<string | null>(null);
  /** Draws attention (work waiting) */
  readonly attention = input(false);
}
