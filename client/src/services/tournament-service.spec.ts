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
    };
  }

  function snapshot(id: number): TournamentSnapshot {
    return { tournament: summary(id), players: [], standings: [], matches: [] };
  }

  beforeEach(() => {
    messages = new Subject<string>();
    status = new BehaviorSubject<ConnectionStatus>("disconnected");
    TestBed.configureTestingModule({
      providers: [
        TournamentService,
        {
          provide: WebSocketService,
          useValue: {
            messages$: messages.asObservable(),
            status$: status.asObservable(),
            sendJson: vi.fn(),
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
});
