import { CdkDrag, CdkDragDrop, CdkDragHandle, CdkDropList, moveItemInArray } from '@angular/cdk/drag-drop';
import { ChangeDetectionStrategy, Component, computed, inject, input, model, signal } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../../core/api/api.service';
import { MediaDto, UploadMediaResult } from '../../../core/api/models';
import { NotifyService } from '../../../core/services/notify.service';
import { ConfirmService } from '../../ui/confirm-dialog/confirm.service';
import { Icon } from '../../ui/icon/icon';

const ACCEPTED = ['image/jpeg', 'image/png', 'image/webp', 'image/heic', 'image/heif'];

/**
 * Listing photo manager (the listing must exist as a draft):
 * pick or drop files → compress in a Web Worker (max 2560px, ~1.5 MB) → upload with progress →
 * drag to reorder → set the cover photo → delete. Every change is saved to the API immediately.
 */
@Component({
  selector: 're-image-uploader',
  imports: [TranslocoPipe, Icon, CdkDropList, CdkDrag, CdkDragHandle],
  templateUrl: './image-uploader.html',
  styleUrl: './image-uploader.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ImageUploader {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly confirm = inject(ConfirmService);

  readonly listingId = input.required<string>();
  readonly maxImages = input(20);
  /** Two-way: [(media)]="photos" */
  readonly media = model<MediaDto[]>([]);

  protected readonly busy = signal<'compressing' | 'uploading' | null>(null);
  protected readonly progress = signal(0);
  protected readonly dragOver = signal(false);
  protected readonly remaining = computed(() => this.maxImages() - this.media().length);

  protected async onFiles(list: FileList | null): Promise<void> {
    if (!list?.length || this.busy()) return;
    const files = Array.from(list).filter(f => {
      const ok = ACCEPTED.includes(f.type) || /\.(jpe?g|png|webp|heic|heif)$/i.test(f.name);
      if (!ok) this.notify.error('components.uploader.invalidType', { name: f.name });
      return ok;
    });
    if (!files.length) return;
    if (files.length > this.remaining()) {
      this.notify.warn('components.uploader.tooMany', { max: this.maxImages() });
      files.splice(this.remaining());
      if (!files.length) return;
    }

    try {
      this.busy.set('compressing');
      const compressed = await this.compress(files);

      this.busy.set('uploading');
      this.progress.set(0);
      const form = new FormData();
      compressed.forEach(f => form.append('files', f, f.name));

      const result = await new Promise<UploadMediaResult>((resolve, reject) => {
        this.api.upload<UploadMediaResult>(`listings/${this.listingId()}/media`, form).subscribe({
          next: e => { this.progress.set(e.progress); if (e.result) resolve(e.result); },
          error: reject
        });
      });

      this.media.update(current => [...current, ...result.uploaded]);
      for (const f of result.failed) this.notify.error(f.error);
    } finally {
      this.busy.set(null);
    }
  }

  protected async drop(event: CdkDragDrop<MediaDto[]>): Promise<void> {
    if (event.previousIndex === event.currentIndex) return;
    const previous = this.media();
    const next = [...previous];
    moveItemInArray(next, event.previousIndex, event.currentIndex);
    this.media.set(next);
    try {
      const saved = await firstValueFrom(this.api.put<MediaDto[]>(`listings/${this.listingId()}/media/order`, { mediaIds: next.map(m => m.id) }, { skipLoading: true }));
      this.media.set(saved);
    } catch {
      this.media.set(previous); // rollback
    }
  }

  protected async setPrimary(item: MediaDto): Promise<void> {
    const saved = await firstValueFrom(this.api.put<MediaDto[]>(`listings/${this.listingId()}/media/${item.id}/primary`));
    this.media.set(saved);
  }

  protected async remove(item: MediaDto): Promise<void> {
    if (!(await this.confirm.ask({ danger: true }))) return;
    await firstValueFrom(this.api.delete(`listings/${this.listingId()}/media/${item.id}`));
    const rest = this.media().filter(m => m.id !== item.id);
    // The API promotes the next image to cover; mirror it locally.
    if (item.isPrimary && rest.length) rest[0] = { ...rest[0], isPrimary: true };
    this.media.set(rest);
  }

  protected onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragOver.set(false);
    void this.onFiles(event.dataTransfer?.files ?? null);
  }

  /** Browser-side compression (Web Worker): smaller uploads on slow / expensive mobile data. */
  private async compress(files: File[]): Promise<File[]> {
    const { default: imageCompression } = await import('browser-image-compression');
    return Promise.all(files.map(async file => {
      if (file.size < 400 * 1024) return file;
      try {
        const blob = await imageCompression(file, { maxSizeMB: 1.5, maxWidthOrHeight: 2560, useWebWorker: true, initialQuality: 0.85 });
        return new File([blob], file.name.replace(/\.(heic|heif)$/i, '.jpg'), { type: blob.type || file.type });
      } catch {
        return file; // let the server validate / process it
      }
    }));
  }
}
