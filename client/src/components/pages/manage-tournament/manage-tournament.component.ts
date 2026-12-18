import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { NgbAlertModule } from '@ng-bootstrap/ng-bootstrap';
import { TournamentSetupPlayer } from '../../../generated/socket-message';
import { TournamentService } from '../../../services/tournament-service';
import {
  validatePlayerList,
  validatePlayerName,
} from '../../../utils/username-validation';
import { ActiveTournamentSelectorComponent } from '../../shared/active-tournament-selector.component';

@Component({
  selector: 'app-manage-tournament',
  standalone: true,
  imports: [CommonModule, FormsModule, NgbAlertModule, ActiveTournamentSelectorComponent],
  templateUrl: './manage-tournament.component.html',
  styleUrl: './manage-tournament.component.less'
})
export class ManageTournamentComponent implements OnInit {
  private readonly tournamentService = inject(TournamentService);

  protected readonly tournamentName = signal('Local Beyblade Tournament');
  protected readonly swissRounds = signal(4);
  protected readonly topCutSize = signal(8);
  protected readonly includeThirdPlaceMatch = signal(false);

  protected readonly newUsername = signal('');
  protected readonly newDisplayName = signal('');
  protected readonly players = signal<TournamentSetupPlayer[]>([]);

  protected readonly activeTournaments = this.tournamentService.activeTournaments;
  protected readonly selectedTournamentId = this.tournamentService.selectedTournamentId;

  protected readonly isConnected = computed(
    () => this.tournamentService.connectionStatus() === 'connected'
  );
  protected readonly isSubmitting = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly statusMessage = signal<string | null>(null);

  protected readonly formatSummary = computed(() => {
    const swiss = Number(this.swissRounds());
    const topCut = Number(this.topCutSize());
    const count = this.players().length;

    if (swiss === 0) {
      return `Direct Single Elimination (${count} bracket slots${this.includeThirdPlaceMatch() ? ' + 3rd Place' : ''})`;
    }
    if (topCut >= 2) {
      return `Swiss (${swiss} rounds) -> Top ${topCut} Cut${this.includeThirdPlaceMatch() ? ' + 3rd Place' : ''}`;
    }
    return `Swiss Only (${swiss} rounds)`;
  });

  protected readonly canStart = computed(() => {
    const swiss = Number(this.swissRounds());
    const topCut = Number(this.topCutSize());
    const playerCount = this.players().length;

    if (!this.isConnected() || this.isSubmitting()) {
      return false;
    }
    if (!this.tournamentName().trim() || swiss < 0 || topCut < 0 || playerCount < 2) {
      return false;
    }
    if (swiss === 0 && topCut !== playerCount) {
      return false;
    }
    if (swiss > 0 && topCut === 1) {
      return false;
    }
    return true;
  });

  constructor() {
    this.tournamentService.tournamentCreated$
      .pipe(takeUntilDestroyed())
      .subscribe(({ tournament }) => {
        this.isSubmitting.set(false);
        this.statusMessage.set(
          `Started "${tournament.name}" (#${tournament.id}) with ${tournament.playerCount} players.`
        );
        this.tournamentService.requestActiveTournaments();
      });

    this.tournamentService.errors$
      .pipe(takeUntilDestroyed())
      .subscribe((message) => {
        this.isSubmitting.set(false);
        this.errorMessage.set(message);
      });
  }

  ngOnInit(): void {
    this.tournamentService.connect();
    if (this.isConnected()) {
      this.tournamentService.requestActiveTournaments();
    }
  }

  protected selectTournament(idValue: number | null): void {
    this.tournamentService.selectTournament(idValue);
  }

  protected onTopCutChange(value: number): void {
    const nextTopCut = Math.max(0, Number(value));
    const playerCount = this.players().length;

    if (playerCount >= 2 && nextTopCut > playerCount) {
      this.swissRounds.set(0);
      this.topCutSize.set(playerCount);
      this.statusMessage.set(
        `Switched to Direct Single Elimination (${playerCount} slots) since Top Cut exceeded ${playerCount} players.`
      );
      return;
    }

    this.topCutSize.set(nextTopCut);
  }

  protected applyDirectEliminationDefaults(): void {
    this.swissRounds.set(0);
    this.topCutSize.set(Math.max(2, this.players().length));
  }

  protected addPlayer(): void {
    const userCheck = validatePlayerName(this.newUsername());
    if (!userCheck.valid) {
      this.errorMessage.set(userCheck.error ?? 'Please enter a valid player username.');
      return;
    }

    const cleanUsername = userCheck.value.toLowerCase();
    const rawDisplay = this.newDisplayName().trim();
    const displayCheck = validatePlayerName(rawDisplay || cleanUsername);
    if (!displayCheck.valid) {
      this.errorMessage.set(displayCheck.error ?? 'Please enter a valid display name.');
      return;
    }

    const exists = this.players().some((p) => p.username === cleanUsername);
    if (exists) {
      this.errorMessage.set(`Player "${cleanUsername}" is already in the roster.`);
      return;
    }

    const updated = [
      ...this.players(),
      { username: cleanUsername, displayName: displayCheck.value }
    ];
    this.players.set(updated);

    if (Number(this.swissRounds()) === 0) {
      this.topCutSize.set(updated.length);
    }

    this.newUsername.set('');
    this.newDisplayName.set('');
    this.errorMessage.set(null);
  }

  protected removePlayer(index: number): void {
    const updated = this.players().filter((_, i) => i !== index);
    this.players.set(updated);

    if (Number(this.swissRounds()) === 0) {
      this.topCutSize.set(Math.max(2, updated.length));
    }
  }

  protected startTournament(): void {
    if (!this.canStart()) {
      this.errorMessage.set(
        'Check tournament settings, add at least 2 players, and ensure /ws is connected.'
      );
      return;
    }

    if (!this.tournamentName().trim()) {
      this.errorMessage.set('Tournament name cannot be empty.');
      return;
    }

    const rosterError = validatePlayerList(this.players());
    if (rosterError) {
      this.errorMessage.set(rosterError);
      return;
    }

    this.isSubmitting.set(true);
    this.errorMessage.set(null);
    this.statusMessage.set(null);

    const sent = this.tournamentService.startTournament({
      name: this.tournamentName(),
      swissRoundsTotal: this.swissRounds(),
      topCutSize: this.topCutSize(),
      players: this.players().map((p) => ({
        username: p.username,
        displayName: p.displayName,
      })),
    });

    if (!sent) {
      this.isSubmitting.set(false);
      return;
    }

    this.swissRounds.set(sent.swissRoundsTotal);
    this.topCutSize.set(sent.topCutSize);
  }
}