import { ChangeDetectionStrategy, Component, computed, inject, OnInit, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { InputTextModule } from 'primeng/inputtext';
import { PasswordModule } from 'primeng/password';
import { SelectModule } from 'primeng/select';
import { finalize } from 'rxjs';
import { apiFieldErrors } from '../../../../core/api/api.service';
import { OtpVerifiedResponse } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { SeoService } from '../../../../core/services/seo.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { passwordValidator } from '../../../../shared/utils/phone';
import { injectAuthRedirect } from '../../auth-redirect';
import { AuthLayout } from '../../components/auth-layout/auth-layout';
import { OtpStep } from '../../components/otp-step/otp-step';
import { OtpSent, PhoneStep } from '../../components/phone-step/phone-step';

type Step = 'phone' | 'code' | 'details';

/** Countries where most Syrians abroad live (names localized by the browser via Intl.DisplayNames). */
const DIASPORA = ['DE', 'TR', 'LB', 'JO', 'AE', 'SA', 'QA', 'KW', 'EG', 'IQ', 'SE', 'NL', 'AT', 'DK', 'NO', 'FR', 'GB', 'BE', 'CH', 'US', 'CA', 'AU', 'RU', 'BR'];

@Component({
  selector: 're-register',
  imports: [ReactiveFormsModule, RouterLink, TranslocoPipe, LocalizePipe, ButtonModule, InputTextModule, PasswordModule, SelectModule,
    AuthLayout, PhoneStep, OtpStep, FieldError],
  templateUrl: './register.html',
  styleUrl: './register.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Register implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly notify = inject(NotifyService);
  private readonly seo = inject(SeoService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  private readonly redirect = injectAuthRedirect();

  protected readonly step = signal<Step>('phone');
  protected readonly sent = signal<OtpSent | null>(null);
  protected readonly loading = signal(false);
  protected readonly serverErrors = signal<Record<string, string>>({});
  private verificationToken = '';

  protected readonly form = this.fb.group({
    fullName: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(150)]],
    email: ['', Validators.email],
    password: ['', passwordValidator],
    abroad: [false],
    countryOfResidence: this.fb.control<string | null>(null)
  });

  protected readonly countries = computed(() => {
    const names = new Intl.DisplayNames([this.language.lang()], { type: 'region' });
    return DIASPORA.map(code => ({ code, name: names.of(code) ?? code })).sort((a, b) => a.name.localeCompare(b.name, this.language.lang()));
  });

  ngOnInit(): void {
    this.seo.set({ title: this.transloco.translate('auth.registerTitle'), noIndex: true });
  }

  protected onSent(sent: OtpSent): void {
    this.sent.set(sent);
    this.step.set('code');
  }

  protected onVerified(result: OtpVerifiedResponse): void {
    // An already-registered number: the backend refuses at send time, but guard anyway.
    if (result.auth) { this.redirect(); return; }
    this.verificationToken = result.verificationToken ?? '';
    this.step.set('details');
  }

  protected register(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.loading()) return;
    const v = this.form.getRawValue();

    this.loading.set(true);
    this.serverErrors.set({});
    this.auth.register({
      verificationToken: this.verificationToken,
      fullName: v.fullName.trim(),
      email: v.email || null,
      password: v.password || null,
      preferredLanguage: this.language.lang() === 'ar' ? 'Arabic' : 'English',
      countryOfResidence: v.abroad ? v.countryOfResidence : 'SY'
    })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: r => { this.notify.success('auth.welcome', { name: r.user.fullName }); this.redirect(); },
        error: e => {
          this.serverErrors.set(apiFieldErrors(e));
          // Verification session expired → start again from the phone step.
          if ((e as { status?: number }).status === 422) this.step.set('phone');
        }
      });
  }
}
