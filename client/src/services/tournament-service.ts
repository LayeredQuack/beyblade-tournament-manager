import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject } from 'rxjs';
import { ConnectionStatus, WebSocketService } from './web-socket.service';
import { ActiveTournamentSummary, TournamentStatus } from '../model/active-tournament-summary.model';
import { TournamentDetail, TournamentMatchItem, TournamentStandingEntry } from '../model/tournament-detail.model';
import { StartTournamentPayload } from '../model/start-tournament-payload.model';

export interface TournamentCreatedEvent {
  tournament: ActiveTournamentSummary;
}

export interface SaveMatchResultInput {
  tournamentId: number;
  matchId: number;
  player1Points: number;
  player2Points: number;
  winnerEntryId: number | null;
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
  readonly currentTournament = signal<TournamentDetail | null>(null);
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
    this.ws.sendJson({ type: 'get-active-tournaments' });
  }

  requestTournamentDetail(tournamentId: number): void {
    if (tournamentId <= 0) {
      return;
    }
    this.ws.sendJson({
      type: 'get-tournament',
      tournamentId
    });
  }

  selectTournament(id: number | null): void {
    this.selectedTournamentId.set(id);
    if (id !== null && id > 0) {
      this.requestTournamentDetail(id);
    } else {
      this.currentTournament.set(null);
    }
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

  saveMatchResult(result: SaveMatchResultInput): void {
    this.ws.sendJson({
      type: 'record-match-result',
      tournamentId: result.tournamentId,
      matchId: result.matchId,
      player1Points: Math.max(0, Number(result.player1Points)),
      player2Points: Math.max(0, Number(result.player2Points)),
      winnerEntryId: result.winnerEntryId
    });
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
          const targetId = loaded.some((t) => t.id === currentSelected)
            ? (currentSelected as number)
            : loaded[0].id;
          this.selectedTournamentId.set(targetId);
          this.requestTournamentDetail(targetId);
        } else {
          this.selectedTournamentId.set(null);
          this.currentTournament.set(null);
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
        this.requestTournamentDetail(id);
        this.createdSubject.next({ tournament: created });
        return;
      }

      if (type === 'tournament-state' || type === 'tournament-changed') {
        const rawTournament =
          (data['tournament'] as Record<string, unknown> | undefined) ?? data;
        const detail = this.mapTournamentDetail(rawTournament);
        if (detail) {
          this.currentTournament.set(detail);
          this.selectedTournamentId.set(detail.id);
        }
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

  private mapTournamentDetail(raw: Record<string, unknown>): TournamentDetail | null {
    // Unwrap nested `tournament` summary object if raw is a TournamentSnapshot
    const summaryObj =
      raw['tournament'] && typeof raw['tournament'] === 'object'
        ? (raw['tournament'] as Record<string, unknown>)
        : raw;

    const id = Number(
      summaryObj['id'] ?? summaryObj['Id'] ?? summaryObj['tournamentId'] ?? 0
    );
    if (!Number.isFinite(id) || id <= 0) {
      return null;
    }

    const rawStatus = String(summaryObj['status'] ?? summaryObj['Status'] ?? 'Swiss');
    const status: TournamentStatus =
      rawStatus === 'TopCut' || rawStatus === 'Completed' ? rawStatus : 'Swiss';

    const rawStandings = Array.isArray(raw['standings'])
      ? (raw['standings'] as Record<string, unknown>[])
      : [];

    const standings: TournamentStandingEntry[] = rawStandings.map((s, idx) => {
      const playerObj =
        s['player'] && typeof s['player'] === 'object'
          ? (s['player'] as Record<string, unknown>)
          : s;

      return {
        entryId: Number(playerObj['entryId'] ?? playerObj['EntryId'] ?? s['id'] ?? idx + 1),
        playerId: Number(playerObj['playerId'] ?? playerObj['PlayerId'] ?? 0),
        username: String(playerObj['username'] ?? playerObj['Username'] ?? ''),
        displayName: String(
          playerObj['displayName'] ??
          playerObj['DisplayName'] ??
          playerObj['username'] ??
          `Blader ${idx + 1}`
        ),
        seed: Number(playerObj['seed'] ?? playerObj['Seed'] ?? idx + 1),
        wins: Number(s['wins'] ?? s['Wins'] ?? 0),
        losses: Number(s['losses'] ?? s['Losses'] ?? 0),
        byes: Number(s['byes'] ?? s['Byes'] ?? 0),
        pointsGiven: Number(s['pointsGiven'] ?? s['PointsGiven'] ?? s['points_given'] ?? 0),
        pointsReceived: Number(
          s['pointsReceived'] ?? s['PointsReceived'] ?? s['points_received'] ?? 0
        ),
        isEliminated: Boolean(
          playerObj['isEliminated'] ??
          playerObj['IsEliminated'] ??
          s['isEliminated'] ??
          false
        ),
      };
    });

    const nameByEntryId = new Map<number, string>();
    for (const entry of standings) {
      nameByEntryId.set(entry.entryId, entry.displayName || entry.username);
    }

    const rawMatches = Array.isArray(raw['matches'])
      ? (raw['matches'] as Record<string, unknown>[])
      : [];

    const matches: TournamentMatchItem[] = rawMatches.map((m, idx) => {
      const p1Obj =
        m['player1'] && typeof m['player1'] === 'object'
          ? (m['player1'] as Record<string, unknown>)
          : null;
      const p2Obj =
        m['player2'] && typeof m['player2'] === 'object'
          ? (m['player2'] as Record<string, unknown>)
          : null;

      const p1EntryId = Number(
        p1Obj?.['entryId'] ?? m['player1EntryId'] ?? m['Player1EntryId'] ?? 0
      );
      const rawP2 =
        p2Obj?.['entryId'] ?? m['player2EntryId'] ?? m['Player2EntryId'];
      const p2EntryId =
        rawP2 === null || rawP2 === undefined || rawP2 === '' ? null : Number(rawP2);

      const rawWinner = m['winnerEntryId'] ?? m['WinnerEntryId'];
      const winnerEntryId =
        rawWinner === null || rawWinner === undefined || rawWinner === ''
          ? null
          : Number(rawWinner);

      return {
        id: Number(m['id'] ?? m['Id'] ?? idx + 1),
        tournamentId: id,
        stage: String(m['stage'] ?? m['Stage'] ?? 'Swiss'),
        roundNumber: Number(m['roundNumber'] ?? m['RoundNumber'] ?? 1),
        bracketSlot: Number(m['bracketSlot'] ?? m['BracketSlot'] ?? idx + 1),
        player1EntryId: p1EntryId,
        player1Name: String(
          p1Obj?.['displayName'] ??
          p1Obj?.['username'] ??
          m['player1Name'] ??
          nameByEntryId.get(p1EntryId) ??
          `Entry #${p1EntryId}`
        ),
        player2EntryId: p2EntryId,
        player2Name:
          p2EntryId === null
            ? 'BYE'
            : String(
              p2Obj?.['displayName'] ??
              p2Obj?.['username'] ??
              m['player2Name'] ??
              nameByEntryId.get(p2EntryId) ??
              `Entry #${p2EntryId}`
            ),
        winnerEntryId,
        player1Points: Number(m['player1Points'] ?? m['Player1Points'] ?? 0),
        player2Points: Number(m['player2Points'] ?? m['Player2Points'] ?? 0),
        isCompleted: Boolean(m['isCompleted'] ?? m['IsCompleted'] ?? false),
      };
    });

    return {
      id,
      name: String(summaryObj['name'] ?? summaryObj['Name'] ?? 'Untitled Tournament'),
      status,
      currentRound: Number(summaryObj['currentRound'] ?? summaryObj['CurrentRound'] ?? 1),
      swissRoundsTotal: Number(
        summaryObj['swissRoundsTotal'] ?? summaryObj['SwissRoundsTotal'] ?? 0
      ),
      topCutSize: Number(summaryObj['topCutSize'] ?? summaryObj['TopCutSize'] ?? 0),
      includeThirdPlaceMatch: Boolean(
        summaryObj['includeThirdPlaceMatch'] ??
        summaryObj['IncludeThirdPlaceMatch'] ??
        false
      ),
      standings,
      matches,
    };
  }
}
