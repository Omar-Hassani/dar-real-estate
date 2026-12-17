import { ChangeDetectionStrategy, Component, inject, OnInit, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { InputTextModule } from 'primeng/inputtext';
import { PasswordModule } from 'primeng/password';
import { finalize } from 'rxjs';
import { OtpVerifiedResponse } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { SeoService } from '../../../../core/services/seo.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { AuthLayout } from '../../components/auth-layout/auth-layout';
import { OtpStep } from '../../components/otp-step/otp-step';
import { OtpSent, PhoneStep } from '../../components/phone-step/phone-step';
import { injectAuthRedirect } from '../../auth-redirect';

type Step = 'phone' | 'code' | 'password';

@Component({
  selector: 're-login',
  imports: [ReactiveFormsModule, RouterLink, TranslocoPipe, LocalizePipe, ButtonModule, InputTextModule, PasswordModule,
    AuthLayout, PhoneStep, OtpStep, FieldError],
  templateUrl: './login.html',
  styleUrl: './login.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Login implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly notify = inject(NotifyService);
  private readonly seo = inject(SeoService);
  private readonly transloco = inject(TranslocoService);
  private readonly redirect = injectAuthRedirect();

  protected readonly step = signal<Step>('phone');
  protected readonly sent = signal<OtpSent | null>(null);
  protected readonly loading = signal(false);

  protected readonly passwordForm = this.fb.group({
    identifier: ['', Validators.required],
    password: ['', Validators.required]
  });

  ngOnInit(): void {
    this.seo.set({ title: this.transloco.translate('auth.loginTitle'), noIndex: true });
  }

  protected onSent(sent: OtpSent): void {
    this.sent.set(sent);
    this.step.set('code');
  }

  protected onVerified(result: OtpVerifiedResponse): void {
    if (result.auth) this.welcome(result.auth.user.fullName);
  }

  protected loginWithPassword(): void {
    this.passwordForm.markAllAsTouched();
    if (this.passwordForm.invalid || this.loading()) return;
    this.loading.set(true);
    this.auth.login(this.passwordForm.getRawValue())
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe(r => this.welcome(r.user.fullName));
  }

  private welcome(name: string): void {
    this.notify.success('auth.welcome', { name });
    this.redirect();
  }
}
