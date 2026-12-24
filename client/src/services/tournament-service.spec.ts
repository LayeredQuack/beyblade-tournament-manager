import { TestBed } from "@angular/core/testing";
import { BehaviorSubject, Subject } from "rxjs";
import { vi } from "vitest";
import { SocketMessageTypes, TournamentSnapshot, TournamentSummary } from "../generated/socket-message";
import { TournamentService } from "./tournament-service";
import { ConnectionStatus, WebSocketService } from "./web-socket.service";

describe("TournamentService", () => {
  let service: TournamentService;
  let messages: Subject<string>;
  let status: BehaviorSubject<ConnectionStatus>;
  let sendJson: ReturnType<typeof vi.fn>;

  function summary(id: number): TournamentSummary {
    return {
      id,
      name: `Tournament ${id}`,
      status: "TopCut",
      swissRoundsTotal: 0,
      currentRound: 1,
      topCutSize: 4,
      playerCount: 4,
      createdAt: "2026-01-01T00:00:00Z",
      completedAt: null,
      includeThirdPlaceMatch: false,
      championName: null,
      shouldPostRestUpdates: false,
      stadiumCount: 1,
    };
  }

  function snapshot(id: number): TournamentSnapshot {
    return { tournament: summary(id), players: [], standings: [], matches: [] };
  }

  beforeEach(() => {
    messages = new Subject<string>();
    status = new BehaviorSubject<ConnectionStatus>("disconnected");
    sendJson = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        TournamentService,
        {
          provide: WebSocketService,
          useValue: {
            messages$: messages.asObservable(),
            status$: status.asObservable(),
            sendJson,
            send: vi.fn(),
            connect: vi.fn(),
          },
        },
      ],
    });
    service = TestBed.inject(TournamentService);
  });

  it("should be created", () => {
    expect(service).toBeTruthy();
  });


  it("preserves shouldPostRestUpdates from the server's tournament-created response", () => {
    messages.next(JSON.stringify({
      type: SocketMessageTypes.tournamentCreated,
      requestId: null,
      payload: {
        tournamentId: 17,
        tournamentName: "REST Tournament",
        swissRounds: 0,
        topCutSize: 8,
        playerCount: 8,
        shouldPostRestUpdates: true,
      },
    }));

    expect(service.activeTournaments()[0]?.shouldPostRestUpdates).toBe(true);
  });

  it("does not let a stale snapshot replace the currently selected tournament", () => {
    service.selectTournament(2);
    messages.next(JSON.stringify({
      type: SocketMessageTypes.tournamentState,
      requestId: null,
      payload: { tournament: snapshot(1) },
    }));

    expect(service.selectedTournamentId()).toBe(2);
    expect(service.currentTournament()).toBeNull();
    expect(service.activeTournaments().some((item) => item.id === 1)).toBe(true);
  });

  it("applies a snapshot when it belongs to the selected tournament", () => {
    service.selectTournament(2);
    const selected = snapshot(2);
    messages.next(JSON.stringify({
      type: SocketMessageTypes.tournamentState,
      requestId: null,
      payload: { tournament: selected },
    }));

    expect(service.currentTournament()?.tournament.id).toBe(2);
    expect(service.selectedTournamentId()).toBe(2);
  });


  it("requests past tournaments and the next match using their canonical message types", () => {
    service.requestPastTournaments(15, 30);
    service.requestNextMatch(42);

    expect(sendJson).toHaveBeenNthCalledWith(1, expect.objectContaining({
      type: SocketMessageTypes.getPastTournaments,
      payload: { limit: 15, offset: 30 },
    }));
    expect(sendJson).toHaveBeenNthCalledWith(2, expect.objectContaining({
      type: SocketMessageTypes.getNextMatch,
      payload: { tournamentId: 42 },
    }));
  });

  it("stores responses for past tournaments and next-match queries", () => {
    messages.next(JSON.stringify({
      type: SocketMessageTypes.pastTournamentsLoaded,
      requestId: null,
      payload: { tournaments: [summary(7)], totalCount: 1, limit: 20, offset: 0 },
    }));
    messages.next(JSON.stringify({
      type: SocketMessageTypes.nextMatchLoaded,
      requestId: null,
      payload: { tournamentId: 7, status: "match-available", nextMatch: null },
    }));

    expect(service.pastTournaments()?.tournaments[0].id).toBe(7);
    expect(service.nextMatch()?.tournamentId).toBe(7);
  });

  it("applies unsolicited tournament-changed broadcasts", () => {
    service.selectTournament(3);
    messages.next(JSON.stringify({
      type: SocketMessageTypes.tournamentChanged,
      requestId: null,
      payload: { changeType: "player-dropped", tournament: snapshot(3) },
    }));

    expect(service.currentTournament()?.tournament.id).toBe(3);
  });

  it("clears the previous detail while a different tournament is loading", () => {
    service.selectTournament(1);
    messages.next(JSON.stringify({
      type: SocketMessageTypes.tournamentState,
      requestId: null,
      payload: { tournament: snapshot(1) },
    }));

    service.selectTournament(2);
    expect(service.currentTournament()).toBeNull();
  });

  it("never skips Swiss on its own when the top cut is larger than the roster", async () => {
    const players = ["a1", "b2", "c3"].map((username) => ({ username, displayName: username }));

    const result = await service.startTournament({ name: "Cup", swissRoundsTotal: 3, topCutSize: 8, players });

    expect(result).toEqual({ ok: false, message: expect.stringContaining("at least 8 bladers") });
    expect(sendJson).not.toHaveBeenCalledWith(expect.objectContaining({ type: SocketMessageTypes.startTournament }));
  });
});
