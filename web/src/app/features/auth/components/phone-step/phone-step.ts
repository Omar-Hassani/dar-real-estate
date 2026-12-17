import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { InputTextModule } from 'primeng/inputtext';
import { finalize } from 'rxjs';
import { apiFieldErrors } from '../../../../core/api/api.service';
import { OtpChannel, OtpPurpose } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { Icon } from '../../../../shared/ui/icon/icon';
import { normalizePhone, phoneValidator } from '../../../../shared/utils/phone';

export interface OtpSent { phone: string; channel: OtpChannel; resendAfter: number }

/** Phone number entry + channel (SMS / WhatsApp) → POST /auth/otp/send. */
@Component({
  selector: 're-phone-step',
  imports: [ReactiveFormsModule, TranslocoPipe, ButtonModule, InputTextModule, FieldError, Icon],
  templateUrl: './phone-step.html',
  styleUrl: './phone-step.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class PhoneStep {
  private readonly auth = inject(AuthService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly purpose = input.required<OtpPurpose>();
  readonly initialPhone = input('');
  readonly sent = output<OtpSent>();

  protected readonly loading = signal(false);
  protected readonly serverErrors = signal<Record<string, string>>({});

  protected readonly form = this.fb.group({
    phone: ['', [Validators.required, phoneValidator]],
    channel: this.fb.control<OtpChannel>('Sms')
  });

  ngOnInit(): void {
    if (this.initialPhone()) this.form.controls.phone.setValue(this.initialPhone());
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.loading()) return;

    const phone = normalizePhone(this.form.controls.phone.value)!;
    const channel = this.form.controls.channel.value;
    this.loading.set(true);
    this.serverErrors.set({});
    this.auth.sendOtp({ phoneNumber: phone, purpose: this.purpose(), channel })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: r => this.sent.emit({ phone, channel, resendAfter: r.resendAfterSeconds }),
        error: e => this.serverErrors.set(apiFieldErrors(e))
      });
  }
}
