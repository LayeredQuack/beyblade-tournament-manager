import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TournamentMatch, TournamentPlayer } from '../../../../../generated/socket-message';
import { SwissMatchSaveEvent, SwissRowComponent } from './swiss-row.component';

describe('SwissRowComponent', () => {
  let component: SwissRowComponent;
  let fixture: ComponentFixture<SwissRowComponent>;

  const player = (entryId: number): TournamentPlayer => ({
    entryId,
    playerId: entryId,
    username: `player${entryId}`,
    displayName: `Player ${entryId}`,
    profilePictureUrl: null,
    seed: entryId,
    isEliminated: false,
    isDropped: false,
  });

  const completedMatch: TournamentMatch = {
    id: 42,
    tournamentId: 7,
    stage: 'Swiss',
    roundNumber: 1,
    bracketSlot: 1,
    player1: player(1),
    player2: player(2),
    winnerEntryId: 1,
    player1Points: 8,
    player2Points: 5,
    isBye: false,
    isCompleted: true,
    completedAt: '2026-01-01T12:00:00Z',
    player1ThreePointFinishes: 2,
    player1TwoPointFinishes: 1,
    player1OnePointFinishes: 0,
    player2ThreePointFinishes: 1,
    player2TwoPointFinishes: 1,
    player2OnePointFinishes: 0,
    player1Beyblades: '',
    player2Beyblades: '',
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SwissRowComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(SwissRowComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('match', completedMatch);
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('restores persisted finish counters when editing a completed match', () => {
    (component as any).enterEdit();

    expect((component as any).draftP1ThreeFinishes()).toBe(2);
    expect((component as any).draftP1TwoFinishes()).toBe(1);
    expect((component as any).draftP1OneFinishes()).toBe(0);
    expect((component as any).draftP2ThreeFinishes()).toBe(1);
    expect((component as any).draftP2TwoFinishes()).toBe(1);
    expect((component as any).draftP2OneFinishes()).toBe(0);
  });

  it('preserves existing finish counters when a match is edited without changing its finishes', () => {
    let saved: SwissMatchSaveEvent | undefined;
    component.saveMatch.subscribe((event) => saved = event);

    (component as any).enterEdit();
    (component as any).onSave();

    expect(saved).toEqual(expect.objectContaining({
      matchId: 42,
      player1Points: 8,
      player2Points: 5,
      player1ThreePointFinishes: 2,
      player1TwoPointFinishes: 1,
      player1OnePointFinishes: 0,
      player2ThreePointFinishes: 1,
      player2TwoPointFinishes: 1,
      player2OnePointFinishes: 0,
      winnerEntryId: 1,
    }));
  });
});
