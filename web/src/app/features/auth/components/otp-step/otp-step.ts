import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, input, OnInit, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { InputOtpModule } from 'primeng/inputotp';
import { finalize } from 'rxjs';
import { apiErrorMessage } from '../../../../core/api/api.service';
import { OtpChannel, OtpPurpose, OtpVerifiedResponse } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { PlatformService } from '../../../../core/services/platform.service';
import { Icon } from '../../../../shared/ui/icon/icon';
import { formatPhone } from '../../../../shared/utils/phone';

/** 6-digit code (auto-submits when complete, supports SMS autofill) + resend countdown. */
@Component({
  selector: 're-otp-step',
  imports: [FormsModule, TranslocoPipe, ButtonModule, InputOtpModule, Icon],
  templateUrl: './otp-step.html',
  styleUrl: './otp-step.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class OtpStep implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly platform = inject(PlatformService);
  private readonly destroyRef = inject(DestroyRef);

  readonly phone = input.required<string>();
  readonly purpose = input.required<OtpPurpose>();
  readonly channel = input<OtpChannel>('Sms');
  readonly resendAfter = input(60);

  readonly verified = output<OtpVerifiedResponse>();
  readonly changePhone = output<void>();

  protected readonly code = signal('');
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly secondsLeft = signal(0);
  protected readonly displayPhone = computed(() => formatPhone(this.phone()));
  private timer?: ReturnType<typeof setInterval>;

  ngOnInit(): void {
    this.startCountdown(this.resendAfter());
    this.destroyRef.onDestroy(() => clearInterval(this.timer));
  }

  protected onCode(value: string | number | null): void {
    const code = String(value ?? '').replace(/\D/g, '');
    this.code.set(code);
    this.error.set(null);
    if (code.length === 6) this.verify();
  }

  protected verify(): void {
    if (this.code().length !== 6 || this.loading()) return;
    this.loading.set(true);
    this.auth.verifyOtp({ phoneNumber: this.phone(), code: this.code(), purpose: this.purpose() })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: r => this.verified.emit(r),
        error: e => { this.error.set(apiErrorMessage(e)); this.code.set(''); }
      });
  }

  protected resend(): void {
    this.auth.sendOtp({ phoneNumber: this.phone(), purpose: this.purpose(), channel: this.channel() })
      .subscribe(r => this.startCountdown(r.resendAfterSeconds));
  }

  private startCountdown(seconds: number): void {
    if (!this.platform.isBrowser) return;
    clearInterval(this.timer);
    this.secondsLeft.set(seconds);
    this.timer = setInterval(() => {
      this.secondsLeft.update(s => Math.max(0, s - 1));
      if (this.secondsLeft() === 0) clearInterval(this.timer);
    }, 1000);
  }
}
