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
}

export interface UpdateTournamentInput {
  tournamentId: number;
  name: string;
  swissRoundsTotal: number;
  topCutSize: number;
  includeThirdPlaceMatch: boolean;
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
  winnerEntryId?: number | null;
}

export interface UpdateMatchBeybladesInput {
  tournamentId: number;
  matchId: number;
  entryId: number;
  beyblades: string;
}

const REPLY_TIMEOUT_MS = 8000;

@Injectable({
  providedIn: 'root',
})
export class TournamentService {
  private readonly ws = inject(WebSocketService);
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

  private replyTimer: ReturnType<typeof setTimeout> | null = null;

  readonly tournamentCreated$ = this.createdSubject.asObservable();
  readonly errors$ = this.errorSubject.asObservable();

  constructor() {
    this.ws.status$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((status) => {
        this.connectionStatus.set(status);
        if (status !== 'connected' && this.replyTimer) {
          this.clearReplyTimer();
          this.errorSubject.next('Connection lost while saving. Check the result once the app reconnects.');
        }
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

    this.destroyRef.onDestroy(() => this.clearReplyTimer());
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
      includeThirdPlaceMatch: Boolean(input.includeThirdPlaceMatch),
    };

    return this.sendCommand(SocketMessageTypes.startTournament, payload) ? payload : null;
  }

  updateTournament(input: UpdateTournamentInput): boolean {
    const cleanName = input.name.trim();
    if (!cleanName) {
      this.errorSubject.next('Tournament name cannot be empty.');
      return false;
    }

    if (input.tournamentId <= 0) {
      this.errorSubject.next('Select an active tournament to edit.');
      return false;
    }

    const payload: UpdateTournamentRequestPayload = {
      tournamentId: input.tournamentId,
      name: cleanName,
      swissRoundsTotal: Math.max(0, Number(input.swissRoundsTotal)),
      topCutSize: Math.max(0, Number(input.topCutSize)),
      includeThirdPlaceMatch: Boolean(input.includeThirdPlaceMatch),
    };

    return this.sendCommand(SocketMessageTypes.updateTournament, payload);
  }

  dropTournamentPlayer(tournamentId: number, entryId: number): boolean {
    if (tournamentId <= 0 || entryId <= 0) {
      this.errorSubject.next('Select a player in an active tournament to drop.');
      return false;
    }

    const payload: DropTournamentPlayerRequestPayload = {
      tournamentId,
      entryId,
    };
    return this.sendCommand(SocketMessageTypes.dropTournamentPlayer, payload);
  }

  swapTournamentPlayer(input: SwapTournamentPlayerInput): boolean {
    const userCheck = validatePlayerName(input.username);
    if (!userCheck.valid) {
      this.errorSubject.next(userCheck.error ?? 'Please enter a valid player username.');
      return false;
    }

    const cleanUsername = userCheck.value.toLowerCase();
    const rawDisplay = (input.displayName ?? '').trim();
    const displayCheck = validatePlayerName(rawDisplay || cleanUsername);
    if (!displayCheck.valid) {
      this.errorSubject.next(displayCheck.error ?? 'Please enter a valid display name.');
      return false;
    }

    const payload: SwapTournamentPlayerRequestPayload = {
      tournamentId: input.tournamentId,
      entryId: input.entryId,
      username: cleanUsername,
      displayName: displayCheck.value,
    };
    return this.sendCommand(SocketMessageTypes.swapTournamentPlayer, payload);
  }

  saveMatchResult(result: SaveMatchResultInput): boolean {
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

    return this.sendCommand(SocketMessageTypes.recordMatchResult, payload);
  }

  updateMatchBeyblades(input: UpdateMatchBeybladesInput): boolean {
    if (input.tournamentId <= 0 || input.matchId <= 0 || input.entryId <= 0) {
      this.errorSubject.next('Select a player in a valid match before editing beyblades.');
      return false;
    }

    const beyblades = input.beyblades.trim();
    if (beyblades.length > 2000) {
      this.errorSubject.next('Beyblades text cannot exceed 2000 characters.');
      return false;
    }

    const payload: UpdateMatchBeybladesRequestPayload = {
      tournamentId: input.tournamentId,
      matchId: input.matchId,
      entryId: input.entryId,
      beyblades,
    };
    return this.sendCommand(SocketMessageTypes.updateMatchBeyblades, payload);
  }

  /**
   * Sends a change that must not be lost silently: the operator gets an error if we are
   * offline, or if the server does not answer in time.
   */
  private sendCommand<TPayload>(type: string, payload: TPayload): boolean {
    if (!this.sendEnvelope(type, payload)) {
      this.errorSubject.next('Not connected to the tournament server, so nothing was saved. Try again once reconnected.');
      return false;
    }

    this.clearReplyTimer();
    this.replyTimer = setTimeout(() => {
      this.replyTimer = null;
      this.errorSubject.next('The server did not answer. Reconnecting — check the result before saving again.');
      this.ws.restart();
    }, REPLY_TIMEOUT_MS);
    return true;
  }

  private clearReplyTimer(): void {
    if (this.replyTimer) {
      clearTimeout(this.replyTimer);
      this.replyTimer = null;
    }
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
          this.clearReplyTimer();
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
          this.clearReplyTimer();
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
          this.clearReplyTimer();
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