import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { NgbAlertModule } from '@ng-bootstrap/ng-bootstrap';
import { WebSocketService } from '../../services/web-socket.service';

export interface PlayerDraft {
  username: string;
  displayName: string;
}

export interface StartTournamentPayload {
  type: 'start-tournament';
  tournamentName: string;
  swissRounds: number;
  topCutSize: number;
  includeThirdPlaceMatch: boolean;
  players: PlayerDraft[];
}

export interface ActiveTournamentSummary {
  id: number;
  name: string;
  status: 'Swiss' | 'TopCut' | 'Completed';
  currentRound: number;
  swissRoundsTotal: number;
  topCutSize: number;
  playerCount: number;
}

@Component({
  selector: 'app-manage-tournament',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, NgbAlertModule],
  templateUrl: './manage-tournament.component.html',
  styleUrl: './manage-tournament.component.less'
})
export class ManageTournamentComponent implements OnInit {
  private readonly ws = inject(WebSocketService);

  protected readonly tournamentName = signal('Local Beyblade Tournament');
  protected readonly swissRounds = signal(4);
  protected readonly topCutSize = signal(8);
  protected readonly includeThirdPlaceMatch = signal(false);

  protected readonly newUsername = signal('');
  protected readonly newDisplayName = signal('');
  protected readonly players = signal<PlayerDraft[]>([]);

  protected readonly activeTournaments = signal<ActiveTournamentSummary[]>([]);
  protected readonly selectedTournamentId = signal<number | null>(null);

  protected readonly isConnected = signal(false);
  protected readonly isSubmitting = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly statusMessage = signal<string | null>(null);

  protected readonly selectedTournament = computed(() =>
    this.activeTournaments().find((t) => t.id === this.selectedTournamentId()) ?? null
  );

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
    this.ws.status$
      .pipe(takeUntilDestroyed())
      .subscribe((status) => {
        const connected = status === 'connected';
        this.isConnected.set(connected);

        if (connected) {
          this.errorMessage.set(null);
        } else if (status === 'error') {
          this.isSubmitting.set(false);
          this.errorMessage.set('Unable to reach WebSocket endpoint at /ws.');
        } else if (status === 'disconnected') {
          this.isSubmitting.set(false);
        }
      });

    this.ws.messages$
      .pipe(takeUntilDestroyed())
      .subscribe((raw) => this.handleSocketMessage(raw));
  }

  ngOnInit(): void {
    this.ws.connect();
  }

  protected selectTournament(idValue: string | number): void {
    const parsed = Number(idValue);
    this.selectedTournamentId.set(Number.isNaN(parsed) ? null : parsed);
  }

  protected applyDirectEliminationDefaults(): void {
    this.swissRounds.set(0);
    this.topCutSize.set(Math.max(2, this.players().length));
  }

  protected addPlayer(): void {
    const cleanUsername = this.newUsername().trim().toLowerCase();
    const cleanDisplay = this.newDisplayName().trim() || this.newUsername().trim();

    if (!cleanUsername) {
      this.errorMessage.set('Please enter a player username.');
      return;
    }

    const exists = this.players().some((p) => p.username === cleanUsername);
    if (exists) {
      this.errorMessage.set(`Player "${cleanUsername}" is already in the roster.`);
      return;
    }

    const updated = [...this.players(), { username: cleanUsername, displayName: cleanDisplay }];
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

    const payload: StartTournamentPayload = {
      type: 'start-tournament',
      tournamentName: this.tournamentName().trim(),
      swissRounds: Number(this.swissRounds()),
      topCutSize: Number(this.topCutSize()),
      includeThirdPlaceMatch: this.includeThirdPlaceMatch(),
      players: this.players()
    };

    this.isSubmitting.set(true);
    this.errorMessage.set(null);
    this.statusMessage.set(null);
    this.ws.sendJson(payload);
  }

  private handleSocketMessage(raw: string): void {
    try {
      const data = JSON.parse(raw) as Record<string, unknown>;
      const type = String(data['type'] ?? '');

      if (type === 'tournament-created') {
        this.isSubmitting.set(false);
        const id = Number(data['tournamentId'] ?? Date.now());
        const name = String(data['tournamentName'] ?? this.tournamentName().trim());
        const swiss = Number(data['swissRounds'] ?? this.swissRounds());
        const topCut = Number(data['topCutSize'] ?? this.topCutSize());
        const count = Number(data['playerCount'] ?? this.players().length);

        const created: ActiveTournamentSummary = {
          id,
          name,
          status: swiss > 0 ? 'Swiss' : 'TopCut',
          currentRound: 1,
          swissRoundsTotal: swiss,
          topCutSize: topCut,
          playerCount: count
        };

        this.activeTournaments.update((list) => [
          created,
          ...list.filter((item) => item.id !== id)
        ]);
        this.selectedTournamentId.set(id);
        this.statusMessage.set(`Started "${name}" (#${id}) with ${count} players.`);
        return;
      }

      if (type === 'error') {
        this.isSubmitting.set(false);
        this.errorMessage.set(String(data['message'] ?? 'Server reported a tournament error.'));
      }
    } catch {
      // Non-JSON echo/status text from server is ignored here
    }
  }
}