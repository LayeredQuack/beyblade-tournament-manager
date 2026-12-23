import { Component, DestroyRef, computed, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { NgbPopover, NgbPopoverModule } from '@ng-bootstrap/ng-bootstrap';
import { TournamentService } from '../../../services/tournament-service';

@Component({
  selector: 'app-player-beyblades',
  standalone: true,
  imports: [FormsModule, NgbPopoverModule],
  templateUrl: './player-beyblades.component.html',
  styleUrl: './player-beyblades.component.less',
})
export class PlayerBeybladesComponent {
  private readonly tournamentService = inject(TournamentService);
  private readonly destroyRef = inject(DestroyRef);

  readonly playerName = input.required<string>();
  readonly tournamentId = input.required<number>();
  readonly matchId = input.required<number>();
  readonly entryId = input.required<number>();
  readonly beyblades = input<string>('');
  readonly readOnly = input(false);


  protected readonly isEditing = signal(false);
  protected readonly draftBeyblades = signal('');
  protected readonly localValue = signal<string | null>(null);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly currentBeyblades = computed(() => this.localValue() ?? this.beyblades() ?? '');

  private closeTimer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    let previousIdentity = '';
    let previousInput: string | null = null;
    effect(() => {
      const identity = `${this.tournamentId()}:${this.matchId()}:${this.entryId()}`;
      const incoming = this.beyblades() ?? '';
      if (previousIdentity !== identity || previousInput !== incoming) {
        previousIdentity = identity;
        previousInput = incoming;
        this.localValue.set(null);
        this.draftBeyblades.set(incoming);
        this.isEditing.set(false);
        this.errorMessage.set(null);
      }
    });

    this.tournamentService.errors$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((message) => {
        if (this.isEditing()) {
          this.errorMessage.set(message);
        }
      });

    this.destroyRef.onDestroy(() => this.cancelClose());
  }

  protected onTriggerClick(popover: NgbPopover, event: Event): void {
    // In Top Cut this text sits inside the winner-selection button. Opening
    // the popover must not also select that participant as the match winner.
    event.stopPropagation();
    this.openPopover(popover);
  }

  protected openPopover(popover: NgbPopover): void {
    this.cancelClose();
    popover.open();
  }

  protected scheduleClose(popover: NgbPopover): void {
    this.cancelClose();
    this.closeTimer = setTimeout(() => {
      if (!this.isEditing()) popover.close();
      this.closeTimer = null;
    }, 250);
  }

  protected cancelClose(): void {
    if (this.closeTimer) {
      clearTimeout(this.closeTimer);
      this.closeTimer = null;
    }
  }

  protected enterEdit(): void {
    if (this.readOnly()) return;
    this.draftBeyblades.set(this.currentBeyblades());
    this.errorMessage.set(null);
    this.isEditing.set(true);
  }

  protected cancelEdit(popover: NgbPopover): void {
    this.draftBeyblades.set(this.currentBeyblades());
    this.errorMessage.set(null);
    this.isEditing.set(false);
    popover.close();
  }

  protected save(popover: NgbPopover): void {
    if (this.readOnly()) return;
    const value = this.draftBeyblades().trim();
    const sent = this.tournamentService.updateMatchBeyblades({
      tournamentId: this.tournamentId(),
      matchId: this.matchId(),
      entryId: this.entryId(),
      beyblades: value,
    });

    if (!sent) return;

    this.localValue.set(value);
    this.draftBeyblades.set(value);
    this.errorMessage.set(null);
    this.isEditing.set(false);
    popover.close();
  }
}
