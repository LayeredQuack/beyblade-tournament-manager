import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject } from 'rxjs';
import { CommandResult, failed, SocketCommandService } from './socket-command.service';
import { ConnectionStatus, WebSocketService } from './web-socket.service';
import {
  validatePlayerList,
  validatePlayerName,
} from '../utils/username-validation';
import {
  ActiveTournamentsLoadedResponsePayload,
  CreatedTournamentResult,
  GetNextMatchRequestPayload,
  GetPastTournamentsRequestPayload,
  NextMatchLoadedResponsePayload,
  PastTournamentsLoadedResponsePayload,
  DropTournamentPlayerRequestPayload,
  GetTournamentRequestPayload,
  RecordMatchResultRequestPayload,
  SocketEnvelope,
  SocketErrorResponsePayload,
  SocketMessageTypes,
  StartTournamentRequestPayload,
  SwapTournamentPlayerRequestPayload,
  TournamentChangedEventPayload,
  TournamentSnapshot,
  TournamentStateResponsePayload,
  TournamentStatusValues,
  TournamentSummary,
  UpdateTournamentRequestPayload,
  UpdateMatchBeybladesRequestPayload,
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
  includeThirdPlaceMatch?: boolean;
  stadiumCount?: number;
}

export interface UpdateTournamentInput {
  tournamentId: number;
  name: string;
  swissRoundsTotal: number;
  topCutSize: number;
  includeThirdPlaceMatch: boolean;
  stadiumCount: number;
}

export interface SwapTournamentPlayerInput {
  tournamentId: number;
  entryId: number;
  username: string;
  displayName: string;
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
}

export interface UpdateMatchBeybladesInput {
  tournamentId: number;
  matchId: number;
  entryId: number;
  beyblades: string;
}

@Injectable({
  providedIn: 'root',
})
export class TournamentService {
  private readonly ws = inject(WebSocketService);
  private readonly commands = inject(SocketCommandService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly createdSubject = new Subject<TournamentCreatedEvent>();
  private readonly errorSubject = new Subject<string>();

  readonly activeTournaments = signal<TournamentSummary[]>([]);
  readonly pastTournaments = signal<PastTournamentsLoadedResponsePayload | null>(null);
  readonly nextMatch = signal<NextMatchLoadedResponsePayload | null>(null);
  readonly selectedTournamentId = signal<number | null>(null);
  readonly currentTournament = signal<TournamentSnapshot | null>(null);
  readonly historicalTournament = signal<TournamentSnapshot | null>(null);
  readonly selectedHistoricalTournamentId = signal<number | null>(null);
  readonly connectionStatus = signal<ConnectionStatus>('disconnected');

  readonly tournamentCreated$ = this.createdSubject.asObservable();
  /** Problems with loading. A failed save is reported to whoever asked for it instead. */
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
          const historicalId = this.selectedHistoricalTournamentId();
          if (historicalId !== null) {
            this.requestTournamentDetail(historicalId);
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

  requestPastTournaments(limit = 100, offset = 0): void {
    const payload: GetPastTournamentsRequestPayload = {
      limit: Math.max(1, Math.min(100, Math.trunc(limit))),
      offset: Math.max(0, Math.trunc(offset)),
    };
    this.sendEnvelope(SocketMessageTypes.getPastTournaments, payload);
  }

  requestNextMatch(tournamentId: number): void {
    if (!Number.isFinite(tournamentId) || tournamentId <= 0) return;
    const payload: GetNextMatchRequestPayload = { tournamentId };
    this.sendEnvelope(SocketMessageTypes.getNextMatch, payload);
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

  selectHistoricalTournament(id: number | null): void {
    this.selectedHistoricalTournamentId.set(id);
    if (id !== null && id > 0) {
      this.historicalTournament.set(null);
      this.requestTournamentDetail(id);
    } else {
      this.historicalTournament.set(null);
    }
  }

  selectTournament(id: number | null): void {
    this.selectedTournamentId.set(id);
    if (id !== null && id > 0) {
      if (this.currentTournament()?.tournament.id !== id) {
        this.currentTournament.set(null);
      }
      this.requestTournamentDetail(id);
    } else {
      this.currentTournament.set(null);
    }
  }

  async startTournament(input: StartTournamentInput): Promise<CommandResult> {
    const cleanName = input.name.trim();
    if (!cleanName) {
      return failed('Tournament name cannot be empty.');
    }

    const listError = validatePlayerList(input.players);
    if (listError) {
      return failed(listError);
    }

    const normalizedPlayers: { username: string; displayName: string }[] = [];
    const seenUsernames = new Set<string>();

    for (let i = 0; i < input.players.length; i++) {
      const rawPlayer = input.players[i];
      const userCheck = validatePlayerName(rawPlayer.username);
      if (!userCheck.valid) {
        return failed(`Player ${i + 1} username: ${userCheck.error ?? 'Invalid username.'}`);
      }

      const cleanUsername = userCheck.value.toLowerCase();
      if (seenUsernames.has(cleanUsername)) {
        return failed(`Duplicate player username "${cleanUsername}".`);
      }
      seenUsernames.add(cleanUsername);

      const rawDisplay = (rawPlayer.displayName ?? '').trim();
      const displayCheck = validatePlayerName(rawDisplay || cleanUsername);
      if (!displayCheck.valid) {
        return failed(
          `Player ${i + 1} display name: ${displayCheck.error ?? 'Invalid display name.'}`
        );
      }

      normalizedPlayers.push({
        username: cleanUsername,
        displayName: displayCheck.value,
      });
    }

    if (normalizedPlayers.length < 2) {
      return failed('Add at least 2 valid players to start a tournament.');
    }

    const playerCount = normalizedPlayers.length;
    const swissRoundsTotal = Math.max(0, Number(input.swissRoundsTotal));
    const topCutSize = Math.max(0, Number(input.topCutSize));

    // The server would skip Swiss in this case. That is the operator's decision, not ours.
    if (topCutSize > playerCount) {
      return failed(`A top cut of ${topCutSize} needs at least ${topCutSize} bladers. There are ${playerCount}.`);
    }

    const payload: StartTournamentRequestPayload = {
      name: cleanName,
      swissRoundsTotal,
      topCutSize,
      players: normalizedPlayers,
      includeThirdPlaceMatch: Boolean(input.includeThirdPlaceMatch),
      stadiumCount: input.stadiumCount ?? 1,
    };

    return this.commands.send(SocketMessageTypes.startTournament, payload);
  }

  async updateTournament(input: UpdateTournamentInput): Promise<CommandResult> {
    const cleanName = input.name.trim();
    if (!cleanName) {
      return failed('Tournament name cannot be empty.');
    }

    if (input.tournamentId <= 0) {
      return failed('Select an active tournament to edit.');
    }

    const payload: UpdateTournamentRequestPayload = {
      tournamentId: input.tournamentId,
      name: cleanName,
      swissRoundsTotal: Math.max(0, Number(input.swissRoundsTotal)),
      topCutSize: Math.max(0, Number(input.topCutSize)),
      includeThirdPlaceMatch: Boolean(input.includeThirdPlaceMatch),
      stadiumCount: input.stadiumCount,
    };

    return this.commands.send(SocketMessageTypes.updateTournament, payload);
  }

  async dropTournamentPlayer(tournamentId: number, entryId: number): Promise<CommandResult> {
    if (tournamentId <= 0 || entryId <= 0) {
      return failed('Select a player in an active tournament to drop.');
    }

    const payload: DropTournamentPlayerRequestPayload = {
      tournamentId,
      entryId,
    };
    return this.commands.send(SocketMessageTypes.dropTournamentPlayer, payload);
  }

  async swapTournamentPlayer(input: SwapTournamentPlayerInput): Promise<CommandResult> {
    const userCheck = validatePlayerName(input.username);
    if (!userCheck.valid) {
      return failed(userCheck.error ?? 'Please enter a valid player username.');
    }

    const cleanUsername = userCheck.value.toLowerCase();
    const rawDisplay = (input.displayName ?? '').trim();
    const displayCheck = validatePlayerName(rawDisplay || cleanUsername);
    if (!displayCheck.valid) {
      return failed(displayCheck.error ?? 'Please enter a valid display name.');
    }

    const payload: SwapTournamentPlayerRequestPayload = {
      tournamentId: input.tournamentId,
      entryId: input.entryId,
      username: cleanUsername,
      displayName: displayCheck.value,
    };
    return this.commands.send(SocketMessageTypes.swapTournamentPlayer, payload);
  }

  async saveMatchResult(result: SaveMatchResultInput): Promise<CommandResult> {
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

    return this.commands.send(SocketMessageTypes.recordMatchResult, payload);
  }

  async updateMatchBeyblades(input: UpdateMatchBeybladesInput): Promise<CommandResult> {
    if (input.tournamentId <= 0 || input.matchId <= 0 || input.entryId <= 0) {
      return failed('Select a player in a valid match before editing beyblades.');
    }

    const beyblades = input.beyblades.trim();
    if (beyblades.length > 2000) {
      return failed('Beyblades text cannot exceed 2000 characters.');
    }

    const payload: UpdateMatchBeybladesRequestPayload = {
      tournamentId: input.tournamentId,
      matchId: input.matchId,
      entryId: input.entryId,
      beyblades,
    };
    return this.commands.send(SocketMessageTypes.updateMatchBeyblades, payload);
  }

  private sendEnvelope<TPayload>(type: string, payload: TPayload): boolean {
    const envelope: SocketEnvelope<TPayload> = {
      type,
      requestId: null,
      payload,
    };
    return this.ws.sendJson(envelope);
  }

  /** Applies complete snapshots consistently regardless of socket event type. */
  private applyTournamentSnapshot(snapshot: TournamentSnapshot): void {
    const tournament = snapshot.tournament;
    if (!tournament || !Number.isFinite(tournament.id) || tournament.id <= 0) return;

    // Every snapshot may refresh the active-tournament list, but only the
    // currently selected tournament may replace the visible detail snapshot.
    // This prevents a delayed response or another tournament's broadcast from
    // stealing the user's current bracket.
    this.activeTournaments.update((list) => {
      if (tournament.status === TournamentStatusValues.completed) {
        return list.filter((item) => item.id !== tournament.id);
      }
      return [tournament, ...list.filter((item) => item.id !== tournament.id)];
    });

    // A spectator screen showing nothing, or a finished event, follows the event as soon as it starts.
    const watchingFinished = this.currentTournament()?.tournament.status === TournamentStatusValues.completed;
    if (
      (this.selectedTournamentId() === null || watchingFinished) &&
      tournament.status !== TournamentStatusValues.completed
    ) {
      this.selectedTournamentId.set(tournament.id);
    }

    if (this.selectedTournamentId() === tournament.id) {
      this.currentTournament.set(snapshot);
    }
    if (this.selectedHistoricalTournamentId() === tournament.id) {
      this.historicalTournament.set(snapshot);
    }
  }

  private handleSocketMessage(raw: string): void {
    try {
      const envelope = JSON.parse(raw) as SocketEnvelope<unknown>;
      if (!envelope || typeof envelope.type !== 'string') {
        return;
      }

      switch (envelope.type) {
        case SocketMessageTypes.pastTournamentsLoaded: {
          const payload = envelope.payload as PastTournamentsLoadedResponsePayload | undefined;
          if (payload && Array.isArray(payload.tournaments)) {
            this.pastTournaments.set(payload);
          }
          return;
        }

        case SocketMessageTypes.nextMatchLoaded: {
          const payload = envelope.payload as NextMatchLoadedResponsePayload | undefined;
          if (payload && Number.isFinite(payload.tournamentId)) {
            this.nextMatch.set(payload);
          }
          return;
        }

        case SocketMessageTypes.activeTournamentsLoaded: {
          const payload = envelope.payload as ActiveTournamentsLoadedResponsePayload | undefined;
          const snapshots = Array.isArray(payload?.tournaments) ? payload.tournaments : [];
          const summaries = snapshots
            .map((snap) => snap?.tournament)
            .filter((t): t is TournamentSummary => Boolean(t && typeof t.id === 'number' && t.id > 0));

          this.activeTournaments.set(summaries);

          // Keep the finished event and its champion on screen until someone picks another.
          const current = this.currentTournament()?.tournament;
          if (
            current?.status === TournamentStatusValues.completed &&
            current.id === this.selectedTournamentId()
          ) {
            return;
          }

          if (summaries.length > 0) {
            const currentSelected = this.selectedTournamentId();
            const targetId = summaries.some((t) => t.id === currentSelected)
              ? (currentSelected as number)
              : summaries[0].id;
            if (this.currentTournament()?.tournament.id !== targetId) {
              this.currentTournament.set(null);
            }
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
            includeThirdPlaceMatch: false,
            championName: null,
            shouldPostRestUpdates: created.shouldPostRestUpdates,
            stadiumCount: 1,
          };

          this.activeTournaments.update((list) => [
            summary,
            ...list.filter((item) => item.id !== summary.id),
          ]);
          this.currentTournament.set(null);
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
            this.applyTournamentSnapshot(snapshot);
          }
          return;
        }

        case SocketMessageTypes.tournamentChanged: {
          const payload = envelope.payload as TournamentChangedEventPayload | undefined;
          const snapshot = payload?.tournament;
          if (snapshot?.tournament?.id) {
            this.applyTournamentSnapshot(snapshot);
          }
          return;
        }

        case SocketMessageTypes.error: {
          if (envelope.requestId) return;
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