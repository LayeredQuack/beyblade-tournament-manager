import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { TournamentMatch } from '../../../../../generated/socket-message';
import { TournamentService } from '../../../../../services/tournament-service';
import { PlayerAvatarComponent } from '../../../../shared/player-avatar.component';
import { PlayerBeybladesComponent } from '../../../../shared/player-beyblades/player-beyblades.component';
import { PointButtonsComponent } from '../../../../shared/point-buttons.component';
import { PlayerNumber, ScoreEntry } from '../../score-entry';

/** One Swiss battle: blue corner against red corner, with score entry in place. */
@Component({
  selector: 'app-swiss-row',
  imports: [PointButtonsComponent, PlayerBeybladesComponent, PlayerAvatarComponent],
  templateUrl: './swiss-row.component.html',
  styleUrl: './swiss-row.component.less',
})
export class SwissRowComponent {
  private readonly tournamentService = inject(TournamentService);

  readonly match = input.required<TournamentMatch>();
  readonly readOnly = input<boolean>(false);

  /** Present while a result is being entered or corrected. */
  protected readonly entry = signal<ScoreEntry | null>(null);

  protected readonly isBye = computed(() => this.match().isBye || this.match().player2 === null);
  protected readonly canEdit = computed(() => !this.readOnly() && !this.isBye());
  protected readonly player1Name = computed(
    () => this.match().player1.displayName || this.match().player1.username,
  );
  protected readonly player2Name = computed(() => {
    const player = this.match().player2;
    return player ? player.displayName || player.username : 'Bye';
  });

  /** 1 or 2 while someone is ahead (or has won), otherwise null. */
  protected readonly leader = computed<PlayerNumber | null>(() => {
    const entry = this.entry();
    if (entry) return entry.leader();
    const match = this.match();
    if (match.winnerEntryId === null) return null;
    return match.winnerEntryId === match.player1.entryId ? 1 : 2;
  });

  constructor() {
    // The opponent dropped while the score was being entered, so there is nothing left to enter.
    effect(() => {
      if (this.isBye()) this.entry.set(null);
    });
  }

  protected enterEdit(): void {
    if (this.canEdit()) this.entry.set(new ScoreEntry(this.tournamentService, this.match()));
  }

  protected cancel(): void {
    this.entry.set(null);
  }

  /** The editor closes only once the server has saved the score. */
  protected async save(entry: ScoreEntry): Promise<void> {
    const saved = await entry.save();
    if (saved && this.entry() === entry) this.entry.set(null);
  }
}
