import { Component, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  SocketEnvelope,
  SocketMessageTypes,
  StartTournamentRequestPayload,
  TournamentSetupPlayer,
} from '../generated/socket-message';
import { TournamentService } from '../services/tournament-service';
import {
  validatePlayerList,
  validatePlayerName,
} from '../utils/username-validation';

@Component({
  selector: 'app-tournament-setup',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './tournament-setup.component.html',
})
export class TournamentSetupComponent {
  private readonly tournamentService = inject(TournamentService);

  readonly tournamentName = signal('Weekly Beyblade X');
  readonly swissRounds = signal(4);
  readonly topCutSize = signal(8);
  readonly includeThirdPlaceMatch = signal(false);

  readonly newUsername = signal('');
  readonly newDisplayName = signal('');
  readonly players = signal<TournamentSetupPlayer[]>([]);
  readonly errorMessage = signal<string | null>(null);

  readonly isConnected = computed(
    () => this.tournamentService.connectionStatus() === 'connected'
  );

  readonly canStart = computed(
    () =>
      this.isConnected() &&
      this.tournamentName().trim().length > 0 &&
      Number(this.swissRounds()) >= 1 &&
      Number(this.topCutSize()) >= 2 &&
      this.players().length >= 2
  );

  constructor() {
    this.tournamentService.connect();
  }

  addPlayer(): void {
    const userCheck = validatePlayerName(this.newUsername());
    if (!userCheck.valid) {
      this.errorMessage.set(userCheck.error ?? 'Username is required.');
      return;
    }

    const cleanUsername = userCheck.value.toLowerCase();
    const rawDisplay = this.newDisplayName().trim();
    const displayCheck = validatePlayerName(rawDisplay || cleanUsername);
    if (!displayCheck.valid) {
      this.errorMessage.set(displayCheck.error ?? 'Invalid display name.');
      return;
    }

    const duplicate = this.players().some(
      (p) => p.username.toLowerCase() === cleanUsername
    );
    if (duplicate) {
      this.errorMessage.set(`Username "${cleanUsername}" is already in the list.`);
      return;
    }

    this.players.update((list) => [
      ...list,
      { username: cleanUsername, displayName: displayCheck.value },
    ]);

    this.newUsername.set('');
    this.newDisplayName.set('');
    this.errorMessage.set(null);
  }

  removePlayer(index: number): void {
    this.players.update((list) => list.filter((_, i) => i !== index));
  }

  startTournament(): void {
    if (!this.canStart()) {
      this.errorMessage.set('Enter at least 2 players and ensure the socket is connected.');
      return;
    }

    const listError = validatePlayerList(this.players());
    if (listError) {
      this.errorMessage.set(listError);
      return;
    }

    const payload: StartTournamentRequestPayload = {
      name: this.tournamentName().trim(),
      swissRoundsTotal: Number(this.swissRounds()),
      topCutSize: Number(this.topCutSize()),
      players: this.players(),
      includeThirdPlaceMatch: this.includeThirdPlaceMatch(),
    };

    const envelope: SocketEnvelope<StartTournamentRequestPayload> = {
      type: SocketMessageTypes.startTournament,
      requestId: null,
      payload,
    };

    this.tournamentService.startTournament({
      name: payload.name,
      swissRoundsTotal: payload.swissRoundsTotal,
      topCutSize: payload.topCutSize,
      players: payload.players,
    });

    void envelope;
    this.errorMessage.set(null);
  }
}