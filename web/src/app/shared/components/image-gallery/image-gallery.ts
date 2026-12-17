import { A11yModule } from '@angular/cdk/a11y';
import {
  afterNextRender, ChangeDetectionStrategy, Component, computed, DestroyRef, effect, ElementRef, inject, input, signal,
  viewChild, ViewEncapsulation
} from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import type Swiper from 'swiper';
import { MediaDto } from '../../../core/api/models';
import { LanguageService } from '../../../core/i18n/language.service';
import { NetworkService } from '../../../core/services/network.service';
import { PlatformService } from '../../../core/services/platform.service';
import { Icon } from '../../ui/icon/icon';

/**
 * Listing photos: swipeable carousel (touch, keyboard), thumbnails, and a full-screen viewer with pinch-zoom.
 * Swiper is imported dynamically (browser only); SSR outputs the first photo, so the page is never empty.
 * Uses the 960px "medium" image by default; full size only in the full-screen viewer (unless data saver is on).
 */
@Component({
  selector: 're-image-gallery',
  imports: [TranslocoPipe, Icon, A11yModule],
  templateUrl: './image-gallery.html',
  styleUrl: './image-gallery.scss',
  encapsulation: ViewEncapsulation.None, // Swiper creates DOM nodes that emulated encapsulation can't style
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 're-gallery', '(document:keydown.escape)': 'closeFullscreen()' }
})
export class ImageGallery {
  private readonly language = inject(LanguageService);
  private readonly network = inject(NetworkService);
  private readonly platform = inject(PlatformService);
  private readonly mainEl = viewChild.required<ElementRef<HTMLElement>>('main');
  private readonly fullEl = viewChild<ElementRef<HTMLElement>>('full');

  readonly media = input.required<MediaDto[]>();
  readonly alt = input('');

  protected readonly images = computed(() => this.media().filter(m => m.type === 'Image'));
  protected readonly index = signal(0);
  protected readonly fullscreen = signal(false);
  protected readonly dir = this.language.dir;

  private main?: Swiper;
  private full?: Swiper;

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => void this.initMain());
    destroyRef.onDestroy(() => { this.main?.destroy(); this.full?.destroy(); });

    // Full-screen viewer is created when opened (after it is rendered).
    effect(() => {
      const el = this.fullEl();
      if (this.fullscreen() && el) void this.initFull(el.nativeElement);
    });
  }

  protected src(m: MediaDto, full = false): string {
    if (full && !this.network.saveData()) return m.url;
    return m.mediumUrl ?? m.url;
  }

  protected srcset(m: MediaDto): string | null {
    return m.mediumUrl && !this.network.saveData() ? `${m.mediumUrl} 960w, ${m.url} 1920w` : null;
  }

  protected goTo(i: number): void {
    this.main?.slideTo(i);
    this.index.set(i);
  }

  protected openFullscreen(): void {
    this.fullscreen.set(true);
    this.platform.document.body.style.overflow = 'hidden';
  }

  protected closeFullscreen(): void {
    if (!this.fullscreen()) return;
    this.full?.destroy();
    this.full = undefined;
    this.fullscreen.set(false);
    this.platform.document.body.style.overflow = '';
    this.main?.slideTo(this.index(), 0);
  }

  private async initMain(): Promise<void> {
    if (this.images().length < 2) return;
    const { default: SwiperCtor } = await import('swiper');
    const { Keyboard, A11y } = await import('swiper/modules');
    this.main = new SwiperCtor(this.mainEl().nativeElement, {
      modules: [Keyboard, A11y],
      slidesPerView: 1,
      keyboard: { enabled: true, onlyInViewport: true },
      on: { slideChange: s => this.index.set(s.activeIndex) }
    });
  }

  private async initFull(el: HTMLElement): Promise<void> {
    if (this.full) return;
    const { default: SwiperCtor } = await import('swiper');
    const { Keyboard, Zoom, A11y } = await import('swiper/modules');
    this.full = new SwiperCtor(el, {
      modules: [Keyboard, Zoom, A11y],
      initialSlide: this.index(),
      zoom: { maxRatio: 3 },
      keyboard: { enabled: true },
      on: { slideChange: s => this.index.set(s.activeIndex) }
    });
  }
}
