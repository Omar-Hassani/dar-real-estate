import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { InputTextModule } from 'primeng/inputtext';
import { SelectModule } from 'primeng/select';
import { TextareaModule } from 'primeng/textarea';
import { finalize } from 'rxjs';
import { ApiService, apiFieldErrors } from '../../../core/api/api.service';
import { AuthService } from '../../../core/auth/auth.service';
import { LanguageService } from '../../../core/i18n/language.service';
import { SeoService } from '../../../core/services/seo.service';
import { LocalizePipe } from '../../../shared/pipes/localize.pipe';
import { FieldError } from '../../../shared/ui/field-error/field-error';
import { Icon, IconName } from '../../../shared/ui/icon/icon';
import { formatPhone, normalizePhone, phoneValidator } from '../../../shared/utils/phone';

type ContactTopic = 'General' | 'ListingIssue' | 'Account' | 'Agencies' | 'Feedback';
const TOPICS: ContactTopic[] = ['General', 'ListingIssue', 'Account', 'Agencies', 'Feedback'];

/** Same rule as the API: we need a way to reply. */
const replyChannel = (group: AbstractControl): ValidationErrors | null =>
  (group.get('email')?.value as string)?.trim() || (group.get('phone')?.value as string)?.trim() ? null : { contactMethodRequired: true };

interface HelpLink { key: string; icon: IconName; path: string }

/** /:lang/contact — message to the support team (POST /contact), plus shortcuts to self-service answers. */
@Component({
  selector: 're-contact',
  imports: [ReactiveFormsModule, RouterLink, TranslocoPipe, LocalizePipe, ButtonModule, InputTextModule, SelectModule, TextareaModule, FieldError, Icon],
  templateUrl: './contact.html',
  styleUrl: './contact.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Contact {
  private readonly api = inject(ApiService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly auth = inject(AuthService);

  protected readonly sending = signal(false);
  protected readonly sent = signal(false);
  protected readonly serverErrors = signal<Record<string, string>>({});
  protected readonly maxMessage = 3000;

  protected readonly help: HelpLink[] = [
    { key: 'report', icon: 'flag', path: 'search' },
    { key: 'agency', icon: 'building', path: 'dashboard/agency' },
    { key: 'listing', icon: 'list', path: 'dashboard/listings' }
  ];

  protected readonly topics = computed(() => {
    this.language.lang();
    return TOPICS.map(t => ({ value: t, label: this.transloco.translate(`pages.contact.topics.${t}`) }));
  });

  private readonly user = this.auth.user();
  protected readonly form = this.fb.group({
    name: [this.user?.fullName ?? '', [Validators.required, Validators.minLength(2), Validators.maxLength(100)]],
    email: [this.user?.email ?? '', [Validators.email, Validators.maxLength(256)]],
    phone: [formatPhone(this.user?.phoneNumber), phoneValidator],
    topic: this.fb.control<ContactTopic>('General', Validators.required),
    message: ['', [Validators.required, Validators.minLength(10), Validators.maxLength(this.maxMessage)]]
  }, { validators: replyChannel });

  constructor() {
    const t = this.transloco;
    inject(SeoService).set({ title: t.translate('pages.contact.title'), description: t.translate('pages.contact.lead'), path: '/contact' });
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.sending()) return;
    const v = this.form.getRawValue();
    this.sending.set(true);
    this.serverErrors.set({});
    this.api.post('contact', {
      name: v.name.trim(),
      email: v.email.trim() || null,
      phone: normalizePhone(v.phone),
      topic: v.topic,
      message: v.message.trim()
    }).pipe(finalize(() => this.sending.set(false))).subscribe({
      next: () => this.sent.set(true),
      error: error => this.serverErrors.set(apiFieldErrors(error))
    });
  }

  protected another(): void {
    this.form.controls.message.reset('');
    this.sent.set(false);
  }
}
