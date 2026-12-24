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
    isDropped: false, externalUsername: null, platform: null, combo: null,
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

    expect((component as any).draft1()).toEqual({ points: 8, three: 2, two: 1, one: 0 });
    expect((component as any).draft2()).toEqual({ points: 5, three: 1, two: 1, one: 0 });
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

  it('drops finish counters that no longer explain a typed score', () => {
    let saved: SwissMatchSaveEvent | undefined;
    component.saveMatch.subscribe((event) => saved = event);

    (component as any).enterEdit();
    (component as any).typeScore(1, { target: { value: '9' } });
    (component as any).onSave();

    expect(saved).toEqual(expect.objectContaining({
      player1Points: 9, player1ThreePointFinishes: 0, player1TwoPointFinishes: 0, player1OnePointFinishes: 0,
      player2Points: 5, player2ThreePointFinishes: 1,
    }));
  });

  it('refuses to save a tie', () => {
    let saves = 0;
    component.saveMatch.subscribe(() => saves++);

    (component as any).enterEdit();
    (component as any).typeScore(1, { target: { value: '5' } });
    (component as any).onSave();

    expect(saves).toBe(0);
    expect((component as any).errorMessage()).toContain('tied');
  });

  it('keeps the editor open until the server confirms the submitted score', async () => {
    (component as any).enterEdit();
    (component as any).typeScore(1, { target: { value: '9' } });
    (component as any).onSave();

    // An unrelated update arrives first.
    fixture.componentRef.setInput('match', { ...completedMatch });
    await fixture.whenStable();
    expect((component as any).isEditing()).toBe(true);
    expect((component as any).draft1().points).toBe(9);

    fixture.componentRef.setInput('match', { ...completedMatch, player1Points: 9 });
    await fixture.whenStable();
    expect((component as any).isEditing()).toBe(false);
  });
});
