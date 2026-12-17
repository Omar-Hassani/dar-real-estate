import {
  afterNextRender, ChangeDetectionStrategy, Component, computed, DestroyRef, ElementRef, inject, input, signal, viewChild
} from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { LanguageService } from '../../../../../core/i18n/language.service';
import { CurrencyService } from '../../../../../core/services/currency.service';

export interface LineSeries {
  key: string;
  /** Already translated */
  label: string;
  /** CSS color, e.g. "var(--chart-1)" */
  color: string;
  values: number[];
}

interface Tick { value: number; y: number }

const PAD = { top: 12, bottom: 28, side: 40 };

/**
 * Small dependency-free SVG line chart for counts over days (one shared y-axis — never two).
 * 2px lines, area wash on the first series, hairline grid, crosshair + tooltip on hover/keyboard,
 * legend for 2+ series, and a table view. Time runs in the reading direction (right→left in Arabic).
 */
@Component({
  selector: 're-line-chart',
  imports: [TranslocoPipe],
  templateUrl: './line-chart.html',
  styleUrl: './line-chart.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class LineChart {
  private readonly language = inject(LanguageService);
  private readonly currency = inject(CurrencyService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly series = input.required<LineSeries[]>();
  /** One label per point (e.g. "12 Nov"), used on the axis and in the tooltip */
  readonly labels = input.required<string[]>();
  readonly height = input(240);
  /** Accessible name of the chart */
  readonly title = input('');

  private readonly svg = viewChild<ElementRef<SVGSVGElement>>('svg');
  protected readonly width = signal(600);
  protected readonly active = signal<number | null>(null);
  protected readonly showTable = signal(false);

  private readonly count = computed(() => this.labels().length);
  private readonly rtl = computed(() => this.language.isRtl());

  /** Clean y ticks: 0 … a round maximum (1, 2, 5 × 10ⁿ steps), 4 intervals. */
  protected readonly ticks = computed<Tick[]>(() => {
    const max = Math.max(1, ...this.series().flatMap(s => s.values));
    const rough = max / 4;
    const magnitude = 10 ** Math.floor(Math.log10(rough));
    const step = [1, 2, 5, 10].map(m => m * magnitude).find(s => s >= rough) ?? 10 * magnitude;
    const top = Math.max(step * 4, Math.ceil(max / step) * step);
    const ticks: Tick[] = [];
    for (let v = 0; v <= top + 1e-9; v += step) ticks.push({ value: v, y: this.y(v, top) });
    return ticks;
  });

  private readonly yMax = computed(() => this.ticks().at(-1)?.value ?? 1);
  protected readonly plotLeft = computed(() => (this.rtl() ? 8 : PAD.side));
  protected readonly plotRight = computed(() => this.width() - (this.rtl() ? PAD.side : 8));
  protected readonly baseline = computed(() => this.height() - PAD.bottom);
  protected readonly axisX = computed(() => (this.rtl() ? this.width() - PAD.side + 6 : PAD.side - 6));
  protected readonly tickAnchor = computed(() => (this.rtl() ? 'start' : 'end'));

  protected readonly paths = computed(() => {
    const top = this.yMax();
    return this.series().map((s, si) => {
      const points = s.values.map((v, i) => `${this.x(i).toFixed(1)},${this.y(v, top).toFixed(1)}`);
      const line = points.length ? `M${points.join('L')}` : '';
      const area = si === 0 && points.length
        ? `${line}L${this.x(s.values.length - 1).toFixed(1)},${this.baseline()}L${this.x(0).toFixed(1)},${this.baseline()}Z`
        : null;
      return { key: s.key, color: s.color, line, area };
    });
  });

  /** ~6 evenly spaced date labels, always including the last day. */
  protected readonly xLabels = computed(() => {
    const n = this.count();
    if (!n) return [];
    // A date label ("12 تشرين الثاني") needs ~90px: fit the count to the real plot width so labels never collide.
    const slot = 90;
    const maxLabels = Math.max(2, Math.floor((this.plotRight() - this.plotLeft()) / slot));
    const every = Math.max(1, Math.ceil(n / maxLabels));
    const idx = Array.from({ length: n }, (_, i) => i).filter(i => i % every === 0);
    if (idx.at(-1) !== n - 1) idx.push(n - 1);
    return idx.filter((i, k) => k === idx.length - 1 || Math.abs(this.x(idx[k + 1]) - this.x(i)) >= slot)
      .map(i => ({ i, x: this.x(i), text: this.labels()[i], shift: this.labelShift(i, n) }));
  });

  protected readonly crosshair = computed(() => {
    const i = this.active();
    if (i === null) return null;
    const top = this.yMax();
    const x = this.x(i);
    return {
      x,
      dots: this.series().map(s => ({ key: s.key, color: s.color, y: this.y(s.values[i] ?? 0, top) })),
      label: this.labels()[i],
      rows: this.series().map(s => ({ key: s.key, label: s.label, color: s.color, value: this.format(s.values[i] ?? 0) })),
      // Tooltip stays inside the chart: flip to the other side of the crosshair near the edge.
      flip: x > this.width() / 2
    };
  });

  protected readonly totals = computed(() =>
    this.series().map(s => ({ key: s.key, label: s.label, color: s.color, total: this.format(s.values.reduce((a, b) => a + b, 0)) })));

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const el = this.host.nativeElement;
      const observer = new ResizeObserver(entries => this.width.set(Math.max(280, Math.round(entries[0].contentRect.width))));
      observer.observe(el);
      destroyRef.onDestroy(() => observer.disconnect());
    });
  }

  protected format(value: number): string {
    return this.currency.number(value);
  }

  protected onPointer(event: PointerEvent): void {
    const svg = this.svg()?.nativeElement;
    const n = this.count();
    if (!svg || n < 1) return;
    const rect = svg.getBoundingClientRect();
    const px = ((event.clientX - rect.left) / rect.width) * this.width();
    const left = this.plotLeft();
    const span = this.plotRight() - left;
    let ratio = Math.min(1, Math.max(0, (px - left) / span));
    if (this.rtl()) ratio = 1 - ratio;
    this.active.set(Math.round(ratio * (n - 1)));
  }

  /** Arrow keys move the crosshair in the reading direction; Home/End jump to the ends. */
  protected onKeydown(event: KeyboardEvent): void {
    const n = this.count();
    if (!n) return;
    const current = this.active() ?? n - 1;
    const forward = this.rtl() ? 'ArrowLeft' : 'ArrowRight';
    const back = this.rtl() ? 'ArrowRight' : 'ArrowLeft';
    const next = event.key === forward ? current + 1 : event.key === back ? current - 1
      : event.key === 'Home' ? 0 : event.key === 'End' ? n - 1 : null;
    if (next === null) return;
    event.preventDefault();
    this.active.set(Math.min(n - 1, Math.max(0, next)));
  }

  /**
   * Date labels are HTML positioned by physical pixels (left + translateX), so their alignment does not depend
   * on how a browser applies SVG text-anchor to RTL text. Edge labels grow inward so they are never cut off.
   */
  private labelShift(i: number, n: number): string {
    if (n >= 2 && (i === 0 || i === n - 1)) return this.x(i) < this.width() / 2 ? '0' : '-100%';
    return '-50%';
  }

  private x(i: number): number {
    const n = this.count();
    const left = this.plotLeft();
    const span = this.plotRight() - left;
    const ratio = n <= 1 ? 0.5 : i / (n - 1);
    return this.rtl() ? left + span * (1 - ratio) : left + span * ratio;
  }

  private y(value: number, top: number): number {
    const h = this.baseline() - PAD.top;
    return this.baseline() - (value / top) * h;
  }
}
