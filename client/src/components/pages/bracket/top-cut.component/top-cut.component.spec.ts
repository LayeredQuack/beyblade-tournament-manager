import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TournamentMatch } from '../../../../generated/socket-message';
import { CommandResult } from '../../../../services/socket-command.service';
import { SaveMatchResultInput, TournamentService } from '../../../../services/tournament-service';
import { testMatch as match } from '../../../../testing/snapshot';
import { TopCutComponent } from './top-cut.component';

describe('TopCutComponent', () => {
  let component: TopCutComponent;
  let fixture: ComponentFixture<TopCutComponent>;
  let saved: SaveMatchResultInput[];
  let answer: (result: CommandResult) => Promise<void>;

  const semis = (): TournamentMatch[] => [match(10, 'TopCut', 1, 1, [1, 4]), match(11, 'TopCut', 1, 2, [2, 3])];
  const card = (index: number, round = 0) => component.rounds()[round].matches[index];
  const show = async (matches: TournamentMatch[]) => {
    fixture.componentRef.setInput('matches', matches);
    await fixture.whenStable();
  };

  beforeEach(async () => {
    saved = [];
    await TestBed.configureTestingModule({
      imports: [TopCutComponent],
      providers: [{
        provide: TournamentService,
        useValue: {
          saveMatchResult: (input: SaveMatchResultInput) => {
            saved.push(input);
            return new Promise<CommandResult>((resolve) => (answer = async (result) => {
              resolve(result);
              await fixture.whenStable();
            }));
          },
        },
      }],
    }).compileComponents();

    fixture = TestBed.createComponent(TopCutComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('topCutSize', 4);
    await show(semis());
  });

  it('only advances a winner once the scores differ', () => {
    expect(component.canConfirm(card(0))).toBe(false);
    component.typeScore(card(0), 'A', '3');
    component.typeScore(card(0), 'B', '3');
    expect(component.canConfirm(card(0))).toBe(false);
    component.addFinish(card(0), 'B', 1);
    expect(component.canConfirm(card(0))).toBe(true);
    expect(component.leader(card(0))).toBe('B');
  });

  it('sends the score with matching finishes', () => {
    component.addFinish(card(0), 'A', 3);
    component.addFinish(card(0), 'A', 2);
    component.addFinish(card(0), 'B', 1);
    component.confirm(card(0));
    expect(saved).toEqual([expect.objectContaining({
      matchId: 10, player1Points: 5, player2Points: 1,
      player1ThreePointFinishes: 1, player1TwoPointFinishes: 1, player2OnePointFinishes: 1,
    })]);
  });

  it('keeps an unsaved score when another match is updated', async () => {
    component.typeScore(card(1), 'A', '4');
    await show([match(10, 'TopCut', 1, 1, [1, 4], [5, 2]), semis()[1]]);
    expect(component.pointsFor(card(1), 'A')).toBe(4);
  });

  it('ignores a second click while saving, and allows a retry after an error', async () => {
    component.typeScore(card(0), 'A', '5');
    component.confirm(card(0));
    component.confirm(card(0));
    expect(saved.length).toBe(1);

    await answer({ ok: false, message: 'Not connected' });
    expect(component.errorFor(card(0))).toBe('Not connected');
    expect(component.pointsFor(card(0), 'A')).toBe(5);
    component.confirm(card(0));
    expect(saved.length).toBe(2);
  });

  it('can correct a saved result', async () => {
    await show([match(10, 'TopCut', 1, 1, [1, 4], [5, 2]), semis()[1]]);
    expect(component.isOpen(card(0))).toBe(false);
    component.startCorrection(card(0));
    component.typeScore(card(0), 'B', '6');
    component.confirm(card(0));
    expect(saved[0]).toEqual(expect.objectContaining({ matchId: 10, player1Points: 5, player2Points: 6 }));

    await answer({ ok: true });
    await show([match(10, 'TopCut', 1, 1, [1, 4], [5, 6]), semis()[1]]);
    expect(component.isCorrecting(card(0))).toBe(false);
    expect(component.leader(card(0))).toBe('B');
  });

  it('sends scores to the right player when the server lists them the other way round', async () => {
    await show([
      match(10, 'TopCut', 1, 1, [1, 4], [5, 2]),
      match(11, 'TopCut', 1, 2, [2, 3], [5, 2]),
      match(12, 'TopCut', 2, 1, [2, 1]),
    ]);
    const final = card(0, 1);
    expect([final.slotA.player?.entryId, final.slotB.player?.entryId]).toEqual([1, 2]);
    component.addFinish(final, 'A', 3);
    component.addFinish(final, 'B', 1);
    expect([component.pointsFor(final, 'A'), component.leader(final)]).toEqual([3, 'A']);
    component.confirm(final);
    expect(saved).toEqual([expect.objectContaining({
      matchId: 12, player1Points: 1, player2Points: 3, player1OnePointFinishes: 1, player2ThreePointFinishes: 1,
    })]);
  });

  it('gives way to a result recorded by another operator', async () => {
    component.typeScore(card(0), 'A', '4');
    await show([match(10, 'TopCut', 1, 1, [1, 4], [2, 5]), semis()[1]]);
    expect([component.pointsFor(card(0), 'A'), component.pointsFor(card(0), 'B')]).toEqual([2, 5]);
  });

  it('keeps opening seeds when live standings re-rank the players', async () => {
    fixture.componentRef.setInput('standings', [3, 1, 2, 4].map((id) => ({ player: match(0, 'Swiss', 1, 1, [id, null]).player1 })));
    await fixture.whenStable();
    const seeds = new Map(component.players().map((player) => [player.entryId, player.seed]));
    expect([1, 2, 3, 4].map((id) => seeds.get(id))).toEqual([1, 2, 3, 4]);
  });
});
