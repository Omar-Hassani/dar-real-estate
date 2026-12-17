import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { ImageUploader } from '../../../../shared/components/image-uploader/image-uploader';
import { Icon } from '../../../../shared/ui/icon/icon';
import { ListingEditorService } from '../../data-access/listing-editor.service';

/** Step 5 — photos (saved to the listing immediately: compress → upload → reorder → cover). */
@Component({
  selector: 're-step-photos',
  imports: [TranslocoPipe, ImageUploader, Icon],
  templateUrl: './step-photos.html',
  styleUrl: './step-photos.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class StepPhotos {
  protected readonly editor = inject(ListingEditorService);
  /** Two-way bound to the uploader */
  protected readonly media = this.editor.media;
  protected readonly maxImages = 20;
  protected readonly tips = ['tip1', 'tip2', 'tip3', 'tip4'];
}
