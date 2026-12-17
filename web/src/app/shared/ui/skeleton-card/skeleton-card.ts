import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** Placeholder with the exact geometry of PropertyCard, so nothing jumps when data arrives. */
@Component({
  selector: 're-skeleton-card',
  templateUrl: './skeleton-card.html',
  styleUrl: './skeleton-card.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { 'aria-busy': 'true', role: 'presentation' }
})
export class SkeletonCard {
  readonly layout = input<'grid' | 'list'>('grid');
}
