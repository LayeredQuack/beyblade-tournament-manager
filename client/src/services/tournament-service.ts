import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject } from 'rxjs';
import { ConnectionStatus, WebSocketService } from './web-socket.service';
import {
  validatePlayerList,
  validatePlayerName,
} from '../utils/username-validation';
import {
  ActiveTournamentsLoadedResponsePayload,
  CreatedTournamentResult,
  GetTournamentRequestPayload,
  RecordMatchResultRequestPayload,
  SocketEnvelope,
  SocketErrorResponsePayload,
  SocketMessageTypes,
  StartTournamentRequestPayload,
  TournamentChangedEventPayload,
  TournamentSnapshot,
  TournamentStateResponsePayload,
  TournamentStatusValues,
  TournamentSummary,
} from '../generated/socket-message/index';

export interface TournamentCreatedEvent {
  tournament: TournamentSummary;
}

export interface StartTournamentInput {
  name: string;
  swissRoundsTotal: number;
  topCutSize: number;
  players: {
    username: string;
    displayName: string;
  }[];
}

export interface SaveMatchResultInput {
  tournamentId: number;
  matchId: number;
  player1Points: number;
  player2Points: number;
  player1ThreePointFinishes?: number;
  player1TwoPointFinishes?: number;
  player1OnePointFinishes?: number;
  player2ThreePointFinishes?: number;
  player2TwoPointFinishes?: number;
  player2OnePointFinishes?: number;
  winnerEntryId?: number | null;
}

@Injectable({
  providedIn: 'root',
})
export class TournamentService {
  private readonly ws = inject(WebSocketService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly createdSubject = new Subject<TournamentCreatedEvent>();
  private readonly errorSubject = new Subject<string>();

  readonly activeTournaments = signal<TournamentSummary[]>([]);
  readonly selectedTournamentId = signal<number | null>(null);
  readonly currentTournament = signal<TournamentSnapshot | null>(null);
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
          const selectedId = this.selectedTournamentId();
          if (selectedId !== null) {
            this.requestTournamentDetail(selectedId);
          }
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
    this.sendEnvelope<Record<string, never>>(
      SocketMessageTypes.getActiveTournaments,
      {}
    );
  }

  requestTournamentDetail(tournamentId: number): void {
    if (tournamentId <= 0) {
      return;
    }

    const payload: GetTournamentRequestPayload = {
      tournamentId,
      includeMatches: true,
      includeStandings: true,
    };

    this.sendEnvelope(SocketMessageTypes.getTournament, payload);
  }

  selectTournament(id: number | null): void {
    this.selectedTournamentId.set(id);
    if (id !== null && id > 0) {
      this.requestTournamentDetail(id);
    } else {
      this.currentTournament.set(null);
    }
  }

  startTournament(input: StartTournamentInput): StartTournamentRequestPayload | null {
    const cleanName = input.name.trim();
    if (!cleanName) {
      this.errorSubject.next('Tournament name cannot be empty.');
      return null;
    }

    const listError = validatePlayerList(input.players);
    if (listError) {
      this.errorSubject.next(listError);
      return null;
    }

    const normalizedPlayers: { username: string; displayName: string }[] = [];
    const seenUsernames = new Set<string>();

    for (let i = 0; i < input.players.length; i++) {
      const rawPlayer = input.players[i];
      const userCheck = validatePlayerName(rawPlayer.username);
      if (!userCheck.valid) {
        this.errorSubject.next(`Player ${i + 1} username: ${userCheck.error ?? 'Invalid username.'}`);
        return null;
      }

      const cleanUsername = userCheck.value.toLowerCase();
      if (seenUsernames.has(cleanUsername)) {
        this.errorSubject.next(`Duplicate player username "${cleanUsername}".`);
        return null;
      }
      seenUsernames.add(cleanUsername);

      const rawDisplay = (rawPlayer.displayName ?? '').trim();
      const displayCheck = validatePlayerName(rawDisplay || cleanUsername);
      if (!displayCheck.valid) {
        this.errorSubject.next(
          `Player ${i + 1} display name: ${displayCheck.error ?? 'Invalid display name.'}`
        );
        return null;
      }

      normalizedPlayers.push({
        username: cleanUsername,
        displayName: displayCheck.value,
      });
    }

    if (normalizedPlayers.length < 2) {
      this.errorSubject.next('Add at least 2 valid players to start a tournament.');
      return null;
    }

    const playerCount = normalizedPlayers.length;
    let swissRoundsTotal = Math.max(0, Number(input.swissRoundsTotal));
    let topCutSize = Math.max(0, Number(input.topCutSize));

    if (playerCount >= 2 && topCutSize > playerCount) {
      swissRoundsTotal = 0;
      topCutSize = playerCount;
    }

    const payload: StartTournamentRequestPayload = {
      name: cleanName,
      swissRoundsTotal,
      topCutSize,
      players: normalizedPlayers,
    };

    this.sendEnvelope(SocketMessageTypes.startTournament, payload);
    return payload;
  }

  saveMatchResult(result: SaveMatchResultInput): void {
    const payload: RecordMatchResultRequestPayload = {
      tournamentId: result.tournamentId,
      matchId: result.matchId,
      player1Points: Math.max(0, Number(result.player1Points)),
      player2Points: Math.max(0, Number(result.player2Points)),
      player1ThreePointFinishes: Math.max(0, Number(result.player1ThreePointFinishes ?? 0)),
      player1TwoPointFinishes: Math.max(0, Number(result.player1TwoPointFinishes ?? 0)),
      player1OnePointFinishes: Math.max(0, Number(result.player1OnePointFinishes ?? 0)),
      player2ThreePointFinishes: Math.max(0, Number(result.player2ThreePointFinishes ?? 0)),
      player2TwoPointFinishes: Math.max(0, Number(result.player2TwoPointFinishes ?? 0)),
      player2OnePointFinishes: Math.max(0, Number(result.player2OnePointFinishes ?? 0)),
    };

    this.sendEnvelope(SocketMessageTypes.recordMatchResult, payload);
  }

  private sendEnvelope<TPayload>(type: string, payload: TPayload): void {
    const envelope: SocketEnvelope<TPayload> = {
      type,
      requestId: null,
      payload,
    };
    this.ws.sendJson(envelope);
  }

  private handleSocketMessage(raw: string): void {
    try {
      const envelope = JSON.parse(raw) as SocketEnvelope<unknown>;
      if (!envelope || typeof envelope.type !== 'string') {
        return;
      }

      switch (envelope.type) {
        case SocketMessageTypes.activeTournamentsLoaded: {
          const payload = envelope.payload as ActiveTournamentsLoadedResponsePayload | undefined;
          const snapshots = Array.isArray(payload?.tournaments) ? payload.tournaments : [];
          const summaries = snapshots
            .map((snap) => snap?.tournament)
            .filter((t): t is TournamentSummary => Boolean(t && typeof t.id === 'number' && t.id > 0));

          this.activeTournaments.set(summaries);

          if (summaries.length > 0) {
            const currentSelected = this.selectedTournamentId();
            const targetId = summaries.some((t) => t.id === currentSelected)
              ? (currentSelected as number)
              : summaries[0].id;
            this.selectedTournamentId.set(targetId);
            this.requestTournamentDetail(targetId);
          } else {
            this.selectedTournamentId.set(null);
            this.currentTournament.set(null);
          }
          return;
        }

        case SocketMessageTypes.tournamentCreated: {
          const created = envelope.payload as CreatedTournamentResult | undefined;
          if (!created || !Number.isFinite(created.tournamentId) || created.tournamentId <= 0) {
            return;
          }

          const summary: TournamentSummary = {
            id: created.tournamentId,
            name: created.tournamentName || 'Untitled Tournament',
            status:
              created.swissRounds > 0
                ? TournamentStatusValues.swiss
                : TournamentStatusValues.topCut,
            swissRoundsTotal: created.swissRounds,
            currentRound: 1,
            topCutSize: created.topCutSize,
            playerCount: created.playerCount,
            createdAt: new Date().toISOString(),
            completedAt: null,
          };

          this.activeTournaments.update((list) => [
            summary,
            ...list.filter((item) => item.id !== summary.id),
          ]);
          this.selectedTournamentId.set(summary.id);
          this.requestActiveTournaments();
          this.requestTournamentDetail(summary.id);
          this.createdSubject.next({ tournament: summary });
          return;
        }

        case SocketMessageTypes.tournamentState: {
          const payload = envelope.payload as TournamentStateResponsePayload | undefined;
          const snapshot = payload?.tournament;
          if (snapshot?.tournament?.id) {
            this.currentTournament.set(snapshot);
            this.selectedTournamentId.set(snapshot.tournament.id);
          }
          return;
        }

        case SocketMessageTypes.tournamentChanged: {
          const payload = envelope.payload as TournamentChangedEventPayload | undefined;
          const snapshot = payload?.tournament;
          if (snapshot?.tournament?.id) {
            this.currentTournament.set(snapshot);
            this.selectedTournamentId.set(snapshot.tournament.id);
          }
          return;
        }

        case SocketMessageTypes.error: {
          const err = envelope.payload as SocketErrorResponsePayload | undefined;
          this.errorSubject.next(err?.message || 'Server reported a tournament error.');
          return;
        }
      }
    } catch {
      // Ignore non-JSON or malformed messages
    }
  }
}