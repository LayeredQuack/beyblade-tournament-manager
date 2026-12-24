import { Component, inject, input, output } from '@angular/core';
import { SoundService } from '../../services/sound.service';

export type FinishPointValue = 3 | 2 | 1;

const FINISHES: { points: FinishPointValue; name: string; title: string }[] = [
  { points: 3, name: 'Xtreme', title: 'Xtreme Finish (+3)' },
  { points: 2, name: 'Over / Burst', title: 'Over / Burst Finish (+2)' },
  { points: 1, name: 'Spin', title: 'Spin Finish (+1)' },
];

@Component({
  selector: 'app-point-buttons',
  template: `
    <div class="finishes" role="group" [attr.aria-label]="ariaLabel()">
      @for (finish of finishes; track finish.points) {
        <button type="button" class="finish" [class]="'finish finish-' + finish.points" [title]="finish.title"
          [attr.aria-label]="finish.title" [disabled]="disabled()" (click)="add(finish.points)">
          <span class="value">+{{ finish.points }}</span>
          @if (!compact()) { <span class="name">{{ finish.name }}</span> }
        </button>
      }
      @if (showReset()) {
        <button type="button" class="finish finish-reset" [title]="resetTitle()" [attr.aria-label]="resetTitle()"
          [disabled]="disabled()" (click)="resetPoints.emit()"><span aria-hidden="true">↺</span></button>
      }
    </div>
  `,
  styles: `
    .finishes { display: flex; gap: 0.3rem; }
    .finish {
      display: grid; place-content: center; justify-items: center;
      min-width: 2.5rem; min-height: 2.25rem; padding: 0.15rem 0.45rem;
      color: #14163a; border: 0; border-radius: 0.2rem;
      font-weight: 800; line-height: 1.05;
      transition: transform 90ms ease, filter 90ms ease;
    }
    .finish:hover:not(:disabled) { filter: brightness(1.1); transform: translateY(-2px); }
    .finish:active:not(:disabled) { transform: scale(0.92); }
    .finish:focus-visible { outline: 3px solid var(--arena-focus); outline-offset: 2px; }
    .finish:disabled { opacity: 0.5; }
    .finish-3 { background: #ffc72e; }
    .finish-2 { background: #ff9d5c; }
    .finish-1 { background: #a9dcff; }
    .finish-reset { color: var(--arena-text); background: transparent; box-shadow: inset 0 0 0 1px var(--arena-input-border); }
    .value { font-size: 1.1rem; }
    .name { font-size: 0.8rem; }
  `,
})
export class PointButtonsComponent {
  private readonly sound = inject(SoundService);

  readonly ariaLabel = input<string>('Finish point actions');
  readonly disabled = input<boolean>(false);
  readonly showReset = input<boolean>(true);
  readonly compact = input<boolean>(false);
  readonly resetTitle = input<string>('Reset finishes & score');

  readonly addPoints = output<FinishPointValue>();
  readonly resetPoints = output<void>();

  protected readonly finishes = FINISHES;

  protected add(points: FinishPointValue): void {
    this.sound.play((board) => board.point(points));
    this.addPoints.emit(points);
  }
}
