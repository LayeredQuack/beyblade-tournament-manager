import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

export type FinishPointValue = 3 | 2 | 1;

@Component({
  selector: 'app-point-buttons',
  standalone: true,
  template: `
    <div
      class="d-inline-flex align-items-center gap-1"
      [attr.aria-label]="ariaLabel()"
      (click)="onContainerClick($event)"
    >
      <button
        type="button"
        class="btn btn-success btn-sm py-0 px-1 fw-semibold point-btn"
        title="Xtreme Finish (+3)"
        [disabled]="disabled()"
        (click)="addPoints.emit(3)"
      >+3</button>
      <button
        type="button"
        class="btn btn-primary btn-sm py-0 px-1 fw-semibold point-btn"
        title="Over / Burst Finish (+2)"
        [disabled]="disabled()"
        (click)="addPoints.emit(2)"
      >+2</button>
      <button
        type="button"
        class="btn btn-orange btn-sm py-0 px-1 fw-semibold point-btn"
        title="Spin Finish (+1)"
        [disabled]="disabled()"
        (click)="addPoints.emit(1)"
      >+1</button>
      @if (showReset()) {
        <button
          type="button"
          class="btn btn-outline-secondary btn-sm py-0 px-1 point-btn"
          [title]="resetTitle()"
          [disabled]="disabled()"
          (click)="resetPoints.emit()"
        >↺</button>
      }
    </div>
  `,
  styles: [`
    .point-btn {
      font-size: 0.7rem;
      line-height: 1.25;
    }
  `],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PointButtonsComponent {
  readonly ariaLabel = input<string>('Finish point actions');
  readonly disabled = input<boolean>(false);
  readonly showReset = input<boolean>(true);
  readonly resetTitle = input<string>('Reset finishes & score');
  readonly stopPropagation = input<boolean>(false);

  readonly addPoints = output<FinishPointValue>();
  readonly resetPoints = output<void>();

  protected onContainerClick(event: MouseEvent): void {
    if (this.stopPropagation()) {
      event.stopPropagation();
    }
  }
}