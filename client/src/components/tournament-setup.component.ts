import { Component, computed, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';

export interface TournamentPlayerDraft {
  username: string;
  displayName: string;
}

export interface StartTournamentPayload {
  type: 'start-tournament';
  tournamentName: string;
  swissRounds: number;
  topCutSize: number;
  players: TournamentPlayerDraft[];
}

@Component({
  selector: 'app-tournament-setup',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './tournament-setup.component.html'
})
export class TournamentSetupComponent {
  tournamentName = signal('Weekly Beyblade X');
  swissRounds = signal(4);
  topCutSize = signal(8);

  newUsername = signal('');
  newDisplayName = signal('');
  players = signal<TournamentPlayerDraft[]>([]);
  errorMessage = signal<string | null>(null);

  private socket: WebSocket | null = null;
  readonly isConnected = signal(false);

  readonly canStart = computed(
    () =>
      this.isConnected() &&
      this.tournamentName().trim().length > 0 &&
      this.swissRounds() >= 1 &&
      this.topCutSize() >= 2 &&
      this.players().length >= 2
  );

  constructor() {
    this.connectSocket();
  }

  connectSocket(): void {
    const protocol = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
    const wsUrl = `${protocol}//${window.location.host}/ws`;

    this.socket = new WebSocket(wsUrl);

    this.socket.onopen = () => {
      this.isConnected.set(true);
      this.errorMessage.set(null);
    };

    this.socket.onclose = () => {
      this.isConnected.set(false);
    };

    this.socket.onerror = () => {
      this.isConnected.set(false);
      this.errorMessage.set('WebSocket connection error.');
    };
  }

  addPlayer(): void {
    const cleanUsername = this.newUsername().trim().toLowerCase();
    const cleanDisplay = this.newDisplayName().trim() || this.newUsername().trim();

    if (!cleanUsername) {
      this.errorMessage.set('Username is required.');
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
      { username: cleanUsername, displayName: cleanDisplay }
    ]);

    this.newUsername.set('');
    this.newDisplayName.set('');
    this.errorMessage.set(null);
  }

  removePlayer(index: number): void {
    this.players.update((list) => list.filter((_, i) => i !== index));
  }

  startTournament(): void {
    if (!this.canStart() || !this.socket || this.socket.readyState !== WebSocket.OPEN) {
      this.errorMessage.set('Enter at least 2 players and ensure the socket is connected.');
      return;
    }

    const payload: StartTournamentPayload = {
      type: 'start-tournament',
      tournamentName: this.tournamentName().trim(),
      swissRounds: Number(this.swissRounds()),
      topCutSize: Number(this.topCutSize()),
      players: this.players()
    };

    this.socket.send(JSON.stringify(payload));
    this.errorMessage.set(null);
  }
}