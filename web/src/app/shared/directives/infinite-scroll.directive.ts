import { afterNextRender, DestroyRef, Directive, ElementRef, inject, input, output } from '@angular/core';

/**
 * Emits (reachedEnd) when the host element approaches the viewport (600px ahead, so the next page
 * is already loading before the user gets there). Browser only; disabled while [reInfiniteScrollDisabled] is true.
 */
@Directive({ selector: '[reInfiniteScroll]' })
export class InfiniteScrollDirective {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly reInfiniteScrollDisabled = input(false);
  readonly reachedEnd = output<void>();

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const observer = new IntersectionObserver(
        entries => {
          if (entries.some(e => e.isIntersecting) && !this.reInfiniteScrollDisabled()) this.reachedEnd.emit();
        },
        { rootMargin: '600px 0px' }
      );
      observer.observe(this.host.nativeElement);
      destroyRef.onDestroy(() => observer.disconnect());
    });
  }
}
