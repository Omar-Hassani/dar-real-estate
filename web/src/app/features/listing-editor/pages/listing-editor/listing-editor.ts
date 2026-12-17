import { Location } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { afterNextRender, ChangeDetectionStrategy, Component, computed, effect, ElementRef, inject, signal, untracked } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { apiErrorCode } from '../../../../core/api/api.service';
import { AuthService } from '../../../../core/auth/auth.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { PlatformService } from '../../../../core/services/platform.service';
import { SeoService } from '../../../../core/services/seo.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';
import { NotFound } from '../../../pages/not-found/not-found';
import { EditorStepper, StepperItem } from '../../components/editor-stepper/editor-stepper';
import { StepBasics } from '../../components/step-basics/step-basics';
import { StepDetails } from '../../components/step-details/step-details';
import { StepLocation } from '../../components/step-location/step-location';
import { StepPhotos } from '../../components/step-photos/step-photos';
import { StepPricing } from '../../components/step-pricing/step-pricing';
import { StepReview } from '../../components/step-review/step-review';
import { EDITOR_STEPS, EditorStep, FORM_STEPS, FormStep, ListingEditorService } from '../../data-access/listing-editor.service';

type PageState = 'loading' | 'ready' | 'notFound' | 'notEditable' | 'error' | 'submitted';

const STEP_ICONS: Record<EditorStep, string> = {
  basics: 'home', details: 'ruler', location: 'map-pin', pricing: 'banknote', photos: 'camera', review: 'circle-check'
};

/** API field → wizard step (to open the step that holds a server validation error). */
const FIELD_STEP: Record<string, FormStep> = {
  offerType: 'basics', rentPeriod: 'basics', propertyTypeId: 'basics',
  governorateId: 'location', cityId: 'location', neighborhoodId: 'location', addressDetails: 'location', location: 'location',
  price: 'pricing', currencyId: 'pricing', isNegotiable: 'pricing', advancePaymentMonths: 'pricing', titleAr: 'pricing',
  titleEn: 'pricing', descriptionAr: 'pricing', descriptionEn: 'pricing', virtualTourUrl: 'pricing'
};

/**
 * Add / edit a listing — /:lang/add-listing and /:lang/dashboard/listings/:id/edit (client-rendered).
 * Six steps; the server draft is created after step 4 so photos can be uploaded to it.
 */
@Component({
  selector: 're-listing-editor',
  imports: [
    RouterLink, TranslocoPipe, LocalizePipe, RelativeTimePipe, Icon, EmptyState, NotFound, EditorStepper,
    StepBasics, StepDetails, StepLocation, StepPricing, StepPhotos, StepReview
  ],
  templateUrl: './listing-editor.html',
  styleUrl: './listing-editor.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [ListingEditorService],
  host: { '(window:beforeunload)': 'onBeforeUnload($event)' }
})
export class ListingEditor {
  protected readonly editor = inject(ListingEditorService);
  protected readonly auth = inject(AuthService);
  private readonly reference = inject(ReferenceDataService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly location = inject(Location);
  private readonly language = inject(LanguageService);
  private readonly notify = inject(NotifyService);
  private readonly transloco = inject(TranslocoService);
  private readonly seo = inject(SeoService);
  private readonly platform = inject(PlatformService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly state = signal<PageState>('loading');
  protected readonly step = signal<EditorStep>('basics');
  /** Furthest step opened (new listings can't jump ahead). */
  private readonly reached = signal(0);

  private readonly editId = this.route.snapshot.paramMap.get('id');
  protected readonly isEdit = this.editId !== null;

  protected readonly stepIndex = computed(() => EDITOR_STEPS.indexOf(this.step()));
  protected readonly isFirst = computed(() => this.stepIndex() === 0);
  protected readonly isLast = computed(() => this.step() === 'review');
  protected readonly phoneVerified = computed(() => this.auth.user()?.isPhoneVerified ?? false);

  protected readonly stepperItems = computed<StepperItem[]>(() => {
    this.editor.value();
    const hasId = this.editor.listingId() !== null;
    return EDITOR_STEPS.map((step, i) => ({
      step,
      icon: STEP_ICONS[step],
      done: (FORM_STEPS as readonly string[]).includes(step)
        ? this.editor.group(step as FormStep).valid && (this.isEdit || i < this.reached())
        : step === 'photos' && this.editor.media().length > 0,
      // Photos / review need the server draft.
      enabled: (this.isEdit || i <= this.reached()) && (i < 4 || hasId)
    }));
  });

  protected readonly listingLink = computed(() => {
    const ref = this.editor.referenceNumber();
    const slug = this.editor.slug();
    return ref && slug ? ['listings', `${ref}-${slug}`] : null;
  });

  protected readonly primaryLabel = computed(() => {
    if (!this.isLast()) {
      return this.step() === 'pricing' && this.editor.isNew() ? 'editor.actions.createAndContinue' : 'editor.actions.next';
    }
    return this.editor.canSubmit() ? 'editor.actions.submit' : 'editor.actions.saveChanges';
  });

  constructor() {
    this.seo.set({ title: this.transloco.translate(this.isEdit ? 'editor.seo.editTitle' : 'editor.seo.newTitle'), noIndex: true });

    if (this.editId) {
      this.editor.load(this.editId).subscribe({
        next: dto => {
          if (!['Draft', 'Rejected', 'Published', 'PendingReview'].includes(dto.status)) { this.state.set('notEditable'); return; }
          this.reached.set(EDITOR_STEPS.length - 1);
          const requested = this.route.snapshot.queryParamMap.get('step') as EditorStep | null;
          this.step.set(requested && EDITOR_STEPS.includes(requested) ? requested : 'basics');
          this.state.set('ready');
        },
        error: (error: HttpErrorResponse) => this.state.set(error.status === 404 || error.status === 403 ? 'notFound' : 'error')
      });
    } else {
      afterNextRender(() => {
        void this.editor.startNew().then(() => this.state.set('ready'));
      });
    }

    // Default currency once the lookups are there.
    effect(() => {
      if (this.reference.lookups()) untracked(() => this.editor.ensureCurrency());
    });

    // The browser draft remembers the step; the address bar too (edit mode, so a refresh stays put).
    effect(() => {
      const step = this.step();
      untracked(() => {
        this.editor.currentStep = step;
        if (this.editor.listingId() && this.platform.isBrowser) {
          this.location.replaceState(this.editPath(), `step=${step}`);
        }
      });
    });
  }

  // ---------- Draft restore ----------

  protected restoreDraft(): void {
    const step = this.editor.restoreLocal();
    this.reached.set(EDITOR_STEPS.indexOf(step));
    this.go(step);
  }

  protected discardDraft(): void {
    void this.editor.discardLocal();
  }

  // ---------- Navigation ----------

  protected select(step: EditorStep): void {
    const item = this.stepperItems().find(i => i.step === step);
    if (item?.enabled) this.go(step);
  }

  protected back(): void {
    if (!this.isFirst()) this.go(EDITOR_STEPS[this.stepIndex() - 1]);
  }

  protected next(): void {
    const step = this.step();
    if (this.isLast()) { this.finish(); return; }

    if ((FORM_STEPS as readonly string[]).includes(step) && !this.editor.validateStep(step as FormStep)) {
      this.focusFirstError();
      return;
    }

    if (step === 'pricing') {
      const invalid = this.editor.firstInvalidStep();
      if (invalid) { this.editor.validateStep(invalid); this.go(invalid); this.notify.warn('editor.messages.fixErrors'); return; }

      if (this.editor.isNew()) {
        this.editor.create().subscribe({
          next: () => {
            this.notify.success('editor.messages.draftCreated');
            this.location.replaceState(this.editPath());
            this.advance();
          },
          error: error => this.handleServerError(error)
        });
        return;
      }
      if (this.editor.autosaves() && this.editor.unsaved()) {
        this.editor.save().subscribe({ next: () => this.advance(), error: error => this.handleServerError(error) });
        return;
      }
    }
    this.advance();
  }

  /** Last step: submit a draft for review, or save changes to a published listing. */
  private finish(): void {
    const invalid = this.editor.firstInvalidStep();
    if (invalid) { this.editor.validateStep(invalid); this.go(invalid); this.notify.warn('editor.messages.fixErrors'); return; }

    if (this.editor.canSubmit()) {
      if (!this.editor.media().length) { this.go('photos'); this.notify.warn('editor.photos.required'); return; }
      this.editor.submit().subscribe({
        next: () => { this.state.set('submitted'); this.scrollTop(); },
        error: error => {
          if (apiErrorCode(error) === 'Listing.NoPhotos') this.go('photos');
          else this.handleServerError(error);
        }
      });
      return;
    }

    this.editor.save().subscribe({
      next: ({ sentToReview }) => {
        this.notify.success(sentToReview ? 'editor.messages.savedNeedsReview' : 'editor.messages.saved');
        const link = this.listingLink();
        if (link) void this.router.navigate(this.language.link(link));
      },
      error: error => this.handleServerError(error)
    });
  }

  protected addAnother(): void {
    // Same route component: navigate away and back to get a fresh editor.
    void this.router.navigateByUrl('/', { skipLocationChange: true })
      .then(() => this.router.navigate(this.language.link('add-listing')));
  }

  protected retry(): void {
    if (typeof window !== 'undefined') window.location.reload();
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    // New listings are kept in the browser; drafts autosave. Warn only when changes could be lost.
    const risky = this.editor.busy() !== null || (this.editor.unsaved() && this.editor.listingId() !== null && !this.editor.autosaves());
    if (risky && this.state() === 'ready') event.preventDefault();
  }

  private advance(): void {
    const nextIndex = this.stepIndex() + 1;
    this.reached.update(r => Math.max(r, nextIndex));
    this.go(EDITOR_STEPS[nextIndex]);
  }

  private go(step: EditorStep): void {
    this.step.set(step);
    this.scrollTop();
  }

  private handleServerError(error: unknown): void {
    const fields = Object.keys(this.editor.serverErrors());
    const step = fields.map(f => FIELD_STEP[f] ?? (f in this.editor.form.controls.details.controls || f === 'floor' ? 'details' : null)).find(Boolean);
    if (step) this.go(step);
    if (error instanceof HttpErrorResponse && error.status === 0) this.notify.error('errors.network');
  }

  private editPath(): string {
    return `/${this.language.lang()}/dashboard/listings/${this.editor.listingId()}/edit`;
  }

  private scrollTop(): void {
    this.platform.window?.scrollTo({ top: 0, behavior: 'smooth' });
  }

  /** Brings the first invalid field into view and focuses it (keyboard and screen-reader users). */
  private focusFirstError(): void {
    this.platform.window?.requestAnimationFrame(() => {
      const el = this.host.nativeElement.querySelector<HTMLElement>('.ng-invalid:not(form):not([formgroupname]):not(ng-container)');
      if (!el) return;
      el.scrollIntoView({ behavior: 'smooth', block: 'center' });
      (el.querySelector<HTMLElement>('input, textarea, button, [tabindex]') ?? el).focus({ preventScroll: true });
    });
  }
}
