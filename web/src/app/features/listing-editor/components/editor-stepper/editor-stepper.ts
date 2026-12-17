import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { Icon } from '../../../../shared/ui/icon/icon';
import { EditorStep } from '../../data-access/listing-editor.service';

export interface StepperItem {
  step: EditorStep;
  icon: string;
  /** Completed (valid) */
  done: boolean;
  /** Can be opened (already reached, or editing an existing listing) */
  enabled: boolean;
}

/** Wizard progress: vertical list on desktop, compact bar with "step 2 of 6" on phones. */
@Component({
  selector: 're-editor-stepper',
  imports: [TranslocoPipe, Icon],
  templateUrl: './editor-stepper.html',
  styleUrl: './editor-stepper.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class EditorStepper {
  readonly items = input.required<StepperItem[]>();
  readonly current = input.required<EditorStep>();
  readonly select = output<EditorStep>();

  protected readonly index = computed(() => this.items().findIndex(i => i.step === this.current()));
  protected readonly progress = computed(() => ((this.index() + 1) / this.items().length) * 100);
}
