import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { finalize } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { AgencyDto, UploadedFileDto } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Avatar } from '../../../../shared/ui/avatar/avatar';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';
import { AgencyDocuments } from '../../components/agency-documents/agency-documents';
import { AgencyForm } from '../../components/agency-form/agency-form';

type PageState = 'loading' | 'none' | 'ready' | 'error';
const MAX_LOGO_MB = 10;

/**
 * /dashboard/agency — apply for an agency account, then manage it: logo, profile, verification documents.
 * Verified agencies get the badge and a public page (/agencies/{slug}).
 */
@Component({
  selector: 're-dashboard-agency',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Avatar, EmptyState, Icon, AgencyForm, AgencyDocuments],
  templateUrl: './agency.html',
  styleUrl: './agency.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Agency {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly notify = inject(NotifyService);

  protected readonly state = signal<PageState>('loading');
  protected readonly agency = signal<AgencyDto | null>(null);
  protected readonly uploading = signal(false);
  protected readonly maxLogoMb = MAX_LOGO_MB;
  protected readonly phoneVerified = computed(() => this.auth.user()?.isPhoneVerified ?? false);

  constructor() {
    this.load();
  }

  protected load(): void {
    this.state.set('loading');
    this.api.get<AgencyDto>('agencies/me', undefined, { silent: true }).subscribe({
      next: agency => { this.agency.set(agency); this.state.set('ready'); },
      error: (error: HttpErrorResponse) => this.state.set(error.status === 404 ? 'none' : 'error')
    });
  }

  protected onSaved(agency: AgencyDto): void {
    const created = this.state() === 'none';
    this.agency.set(agency);
    this.state.set('ready');
    // Account type / agency id change after applying.
    if (created) this.auth.reloadUser().subscribe({ error: () => undefined });
  }

  protected onLogo(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (!file.type.startsWith('image/')) { this.notify.error('dashboard.profile.avatarType'); return; }
    if (file.size > MAX_LOGO_MB * 1024 * 1024) { this.notify.error('dashboard.profile.avatarSize', { max: MAX_LOGO_MB }); return; }
    const form = new FormData();
    form.append('file', file, file.name);
    this.uploading.set(true);
    this.api.put<UploadedFileDto>('agencies/me/logo', form, { skipLoading: true })
      .pipe(finalize(() => this.uploading.set(false)))
      .subscribe(result => {
        this.agency.update(a => (a ? { ...a, logoUrl: result.url } : a));
        this.notify.success('dashboard.agency.logoSaved');
      });
  }
}
