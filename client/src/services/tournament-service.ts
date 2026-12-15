import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject } from 'rxjs';
import { ConnectionStatus, WebSocketService } from './web-socket.service';
import { ActiveTournamentSummary, TournamentStatus } from '../model/active-tournament-summary.model';
import { StartTournamentPayload } from '../model/start-tournament-payload.model';

export interface TournamentCreatedEvent {
  tournament: ActiveTournamentSummary;
}

@Injectable({
  providedIn: 'root'
})
export class TournamentService {
  private readonly ws = inject(WebSocketService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly createdSubject = new Subject<TournamentCreatedEvent>();
  private readonly errorSubject = new Subject<string>();

  readonly activeTournaments = signal<ActiveTournamentSummary[]>([]);
  readonly selectedTournamentId = signal<number | null>(null);
  readonly connectionStatus = signal<ConnectionStatus>('disconnected');
  readonly tournamentCreated$ = this.createdSubject.asObservable();
  readonly errors$ = this.errorSubject.asObservable();

  constructor() {
    this.ws.status$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((status) => {
        this.connectionStatus.set(status);
        if (status === 'connected') {
          this.requestActiveTournaments();
        }
      });

    this.ws.messages$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((raw) => this.handleSocketMessage(raw));
  }

  connect(): void {
    this.ws.connect();
  }

  requestActiveTournaments(): void {
    this.ws.sendJson({ type: 'get-active-tournaments' });
  }

  selectTournament(id: number | null): void {
    this.selectedTournamentId.set(id);
  }

  startTournament(input: Omit<StartTournamentPayload, 'type'>): StartTournamentPayload {
    const cleanName = input.tournamentName.trim();
    const playerCount = input.players.length;

    let swissRounds = Math.max(0, Number(input.swissRounds));
    let topCutSize = Math.max(0, Number(input.topCutSize));

    if (playerCount >= 2 && topCutSize > playerCount) {
      swissRounds = 0;
      topCutSize = playerCount;
    }

    const payload: StartTournamentPayload = {
      type: 'start-tournament',
      tournamentName: cleanName,
      swissRounds,
      topCutSize,
      includeThirdPlaceMatch: Boolean(input.includeThirdPlaceMatch),
      players: input.players.map((p) => ({
        username: p.username.trim().toLowerCase(),
        displayName: p.displayName.trim() || p.username.trim()
      }))
    };

    this.ws.sendJson(payload);
    return payload;
  }

  private handleSocketMessage(raw: string): void {
    try {
      const data = JSON.parse(raw) as Record<string, unknown>;
      const type = String(data['type'] ?? '');

      if (type === 'active-tournaments-loaded') {
        const rawList = Array.isArray(data['tournaments'])
          ? (data['tournaments'] as Record<string, unknown>[])
          : [];

        const loaded = rawList
          .map((item) => this.mapTournamentSummary(item))
          .filter((item): item is ActiveTournamentSummary => item !== null);

        this.activeTournaments.set(loaded);

        if (loaded.length > 0) {
          const currentSelected = this.selectedTournamentId();
          const stillExists = loaded.some((t) => t.id === currentSelected);
          if (!stillExists) {
            this.selectedTournamentId.set(loaded[0].id);
          }
        } else {
          this.selectedTournamentId.set(null);
        }
        return;
      }

      if (type === 'tournament-created') {
        const id = Number(data['tournamentId'] ?? data['TournamentId'] ?? 0);
        if (!Number.isFinite(id) || id <= 0) {
          return;
        }

        const name = String(
          data['tournamentName'] ?? data['TournamentName'] ?? 'Untitled Tournament'
        );
        const swiss = Number(data['swissRounds'] ?? data['SwissRounds'] ?? 0);
        const topCut = Number(data['topCutSize'] ?? data['TopCutSize'] ?? 0);
        const playerCount = Number(data['playerCount'] ?? data['PlayerCount'] ?? 0);

        const created: ActiveTournamentSummary = {
          id,
          name,
          status: swiss > 0 ? 'Swiss' : 'TopCut',
          currentRound: 1,
          swissRoundsTotal: swiss,
          topCutSize: topCut,
          playerCount
        };

        this.activeTournaments.update((list) => [
          created,
          ...list.filter((item) => item.id !== id)
        ]);
        this.selectedTournamentId.set(id);
        this.createdSubject.next({ tournament: created });
        return;
      }

      if (type === 'error') {
        const message = String(
          data['message'] ?? data['Message'] ?? 'Server reported a tournament error.'
        );
        this.errorSubject.next(message);
      }
    } catch {
      // Ignore non-JSON messages
    }
  }

  private mapTournamentSummary(item: Record<string, unknown>): ActiveTournamentSummary | null {
    const id = Number(item['id'] ?? item['Id'] ?? item['tournamentId'] ?? item['TournamentId'] ?? 0);
    if (!Number.isFinite(id) || id <= 0) {
      return null;
    }

    const rawStatus = String(item['status'] ?? item['Status'] ?? 'Swiss');
    const status: TournamentStatus =
      rawStatus === 'TopCut' || rawStatus === 'Completed' ? rawStatus : 'Swiss';

    return {
      id,
      name: String(
        item['name'] ?? item['Name'] ?? item['tournamentName'] ?? 'Untitled Tournament'
      ),
      status,
      currentRound: Number(
        item['currentRound'] ?? item['CurrentRound'] ?? item['current_round'] ?? 1
      ),
      swissRoundsTotal: Number(
        item['swissRoundsTotal'] ??
          item['SwissRoundsTotal'] ??
          item['swissRounds'] ??
          item['swiss_rounds_total'] ??
          0
      ),
      topCutSize: Number(
        item['topCutSize'] ?? item['TopCutSize'] ?? item['top_cut_size'] ?? 0
      ),
      includeThirdPlaceMatch: Boolean(
        item['includeThirdPlaceMatch'] ??
          item['IncludeThirdPlaceMatch'] ??
          item['include_third_place_match'] ??
          false
      ),
      playerCount: Number(
        item['playerCount'] ?? item['PlayerCount'] ?? item['player_count'] ?? 0
      )
    };
  }
}