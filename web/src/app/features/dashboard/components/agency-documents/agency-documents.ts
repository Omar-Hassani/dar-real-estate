import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { SelectModule } from 'primeng/select';
import { finalize } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { VERIFICATION_DOCUMENT_TYPES, VerificationDocumentDto, VerificationDocumentType } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';

const ACCEPTED = ['application/pdf', 'image/jpeg', 'image/png'];
const MAX_MB = 10;

/** Upload verification documents (stored privately, reviewed by the team). */
@Component({
  selector: 're-agency-documents',
  imports: [FormsModule, TranslocoPipe, RelativeTimePipe, SelectModule, Icon],
  templateUrl: './agency-documents.html',
  styleUrl: './agency-documents.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AgencyDocuments {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);

  protected readonly type = signal<VerificationDocumentType>('AgencyLicense');
  protected readonly uploading = signal(false);
  /** Documents sent from this page (the API has no listing endpoint for them). */
  protected readonly uploaded = signal<VerificationDocumentDto[]>([]);
  protected readonly maxMb = MAX_MB;

  protected readonly types = computed(() => {
    this.language.lang();
    return VERIFICATION_DOCUMENT_TYPES.map(t => ({ value: t, label: this.transloco.translate(`dashboard.agency.docTypes.${t}`) }));
  });

  protected onFile(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (!ACCEPTED.includes(file.type)) { this.notify.error('dashboard.agency.docType'); return; }
    if (file.size > MAX_MB * 1024 * 1024) { this.notify.error('dashboard.agency.docSize', { max: MAX_MB }); return; }

    const form = new FormData();
    form.append('documentType', this.type());
    form.append('file', file, file.name);
    this.uploading.set(true);
    this.api.post<VerificationDocumentDto>('agencies/me/documents', form)
      .pipe(finalize(() => this.uploading.set(false)))
      .subscribe(doc => {
        this.uploaded.update(list => [doc, ...list]);
        this.notify.success('dashboard.agency.docUploaded');
      });
  }
}
