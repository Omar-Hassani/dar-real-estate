import { ChangeDetectionStrategy, Component, inject, OnInit, signal } from '@angular/core';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { PasswordModule } from 'primeng/password';
import { finalize } from 'rxjs';
import { OtpVerifiedResponse } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { SeoService } from '../../../../core/services/seo.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { passwordValidator } from '../../../../shared/utils/phone';
import { AuthLayout } from '../../components/auth-layout/auth-layout';
import { OtpStep } from '../../components/otp-step/otp-step';
import { OtpSent, PhoneStep } from '../../components/phone-step/phone-step';

type Step = 'phone' | 'code' | 'password';

const matchPasswords = (group: AbstractControl): ValidationErrors | null =>
  group.get('password')?.value === group.get('confirm')?.value ? null : { passwordMismatch: true };

@Component({
  selector: 're-forgot-password',
  imports: [ReactiveFormsModule, RouterLink, TranslocoPipe, LocalizePipe, ButtonModule, PasswordModule, AuthLayout, PhoneStep, OtpStep, FieldError],
  templateUrl: './forgot-password.html',
  styleUrl: './forgot-password.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ForgotPassword implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly notify = inject(NotifyService);
  private readonly router = inject(Router);
  private readonly language = inject(LanguageService);
  private readonly seo = inject(SeoService);
  private readonly transloco = inject(TranslocoService);

  protected readonly step = signal<Step>('phone');
  protected readonly sent = signal<OtpSent | null>(null);
  protected readonly loading = signal(false);
  private verificationToken = '';

  protected readonly form = this.fb.group({
    password: ['', [Validators.required, passwordValidator]],
    confirm: ['', Validators.required]
  }, { validators: matchPasswords });

  ngOnInit(): void {
    this.seo.set({ title: this.transloco.translate('auth.forgotTitle'), noIndex: true });
  }

  protected onSent(sent: OtpSent): void {
    this.sent.set(sent);
    this.step.set('code');
  }

  protected onVerified(result: OtpVerifiedResponse): void {
    this.verificationToken = result.verificationToken ?? '';
    this.step.set('password');
  }

  protected reset(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.loading()) return;
    this.loading.set(true);
    this.auth.resetPassword({ verificationToken: this.verificationToken, newPassword: this.form.controls.password.value })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe(() => {
        this.notify.success('auth.resetDone');
        void this.router.navigate(this.language.link('auth/login'));
      });
  }
}
