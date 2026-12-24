import { afterNextRender, Component, ElementRef, input, output, viewChild } from '@angular/core';

let nextId = 0;

/** A modal window. The browser keeps the focus inside and closes it with Escape. */
@Component({
  selector: 'app-dialog',
  template: `
    <dialog #dialog [attr.aria-labelledby]="titleId" (close)="closed.emit()" (click)="onClick($event)">
      <div class="frame">
        <header>
          <h2 [id]="titleId">{{ heading() }}</h2>
          <button type="button" class="close" aria-label="Close" (click)="close()">×</button>
        </header>
        <ng-content />
      </div>
    </dialog>
  `,
  styles: `
    dialog {
      width: min(100vw - 2rem, 32rem); max-height: calc(100dvh - 2rem); margin: auto; padding: 0; overflow: auto;
      color: var(--arena-text); background: var(--arena-surface); border: var(--arena-card-border);
      box-shadow: 0 1.5rem 4rem rgba(0, 0, 0, .4);
    }
    dialog::backdrop { background: rgba(3, 5, 25, .72); }
    .frame { padding: 1.1rem 1.3rem 1.3rem; }
    header { display: flex; align-items: center; justify-content: space-between; gap: 1rem; margin-bottom: .7rem; }
    h2 { margin: 0; font-size: 1.4rem; }
    .close {
      width: 2.5rem; height: 2.5rem; margin-right: -.6rem; padding: 0; color: var(--arena-muted); background: transparent;
      border: 0; font-size: 1.8rem; line-height: 1;
    }
    .close:hover { color: var(--arena-text-bright); }
    .close:focus-visible { outline: 3px solid var(--arena-focus); }
  `,
})
export class DialogComponent {
  readonly heading = input.required<string>();
  readonly closed = output<void>();

  protected readonly titleId = `dialog-title-${nextId++}`;
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  constructor() {
    afterNextRender(() => this.dialog().nativeElement.showModal?.());
  }

  close(): void {
    this.dialog().nativeElement.close?.();
  }

  protected onClick(event: MouseEvent): void {
    // Only the backdrop reports the dialog itself as the target; everything else is inside the frame.
    if (event.target === this.dialog().nativeElement) this.close();
  }
}
