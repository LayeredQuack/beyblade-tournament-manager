import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TournamentMatch } from '../../../../../generated/socket-message';
import { CommandResult } from '../../../../../services/socket-command.service';
import { SaveMatchResultInput, TournamentService } from '../../../../../services/tournament-service';
import { testMatch } from '../../../../../testing/snapshot';
import { SwissRowComponent } from './swiss-row.component';

describe('SwissRowComponent', () => {
  let fixture: ComponentFixture<SwissRowComponent>;
  let saved: SaveMatchResultInput[];
  let answer: (result: CommandResult) => void;

  const completed = testMatch(42, 'Swiss', 1, 1, [1, 2], [8, 5]);
  const button = (label: string) =>
    [...fixture.nativeElement.querySelectorAll('button')].find((item: HTMLElement) =>
      item.textContent?.includes(label)) as HTMLButtonElement | undefined;
  const scores = () => [...fixture.nativeElement.querySelectorAll('input.score-box')] as HTMLInputElement[];
  const click = async (label: string) => {
    button(label)?.click();
    await fixture.whenStable();
  };
  const type = async (index: number, value: string) => {
    scores()[index].value = value;
    scores()[index].dispatchEvent(new Event('input'));
    await fixture.whenStable();
  };
  const show = async (match: TournamentMatch) => {
    fixture.componentRef.setInput('match', match);
    await fixture.whenStable();
  };

  beforeEach(async () => {
    saved = [];
    await TestBed.configureTestingModule({
      imports: [SwissRowComponent],
      providers: [{
        provide: TournamentService,
        useValue: {
          saveMatchResult: (input: SaveMatchResultInput) => {
            saved.push(input);
            return new Promise<CommandResult>((resolve) => (answer = resolve));
          },
        },
      }],
    }).compileComponents();
    fixture = TestBed.createComponent(SwissRowComponent);
    await show(completed);
  });

  it('shows the saved result until it is corrected', async () => {
    expect(scores()).toEqual([]);
    await click('Correct');
    expect(scores().map((input) => input.value)).toEqual(['8', '5']);
  });

  it('cannot save a tie', async () => {
    await click('Correct');
    await type(0, '5');
    expect(button('Save result')?.disabled).toBe(true);
  });

  it('keeps the editor open until the server has saved the score', async () => {
    await click('Correct');
    await type(0, '9');
    await click('Save result');
    expect(saved).toEqual([expect.objectContaining({ matchId: 42, player1Points: 9, player2Points: 5 })]);

    // An unrelated update arrives first.
    await show({ ...completed });
    expect(scores()[0].value).toBe('9');
    expect(button('Saving…')?.disabled).toBe(true);

    answer({ ok: true });
    await show({ ...completed, player1Points: 9 });
    expect(scores()).toEqual([]);
  });

  it('shows why a save failed and keeps the score', async () => {
    await click('Correct');
    await type(0, '9');
    await click('Save result');
    answer({ ok: false, message: 'Not connected' });
    await fixture.whenStable();
    await fixture.whenStable();
    expect(fixture.nativeElement.querySelector('[role=alert]').textContent).toContain('Not connected');
    expect(scores()[0].value).toBe('9');
  });

  it('closes the editor when the opponent drops', async () => {
    await show(testMatch(42, 'Swiss', 1, 1, [1, 2]));
    await click('Enter result');
    expect(scores().length).toBe(2);
    await show(testMatch(42, 'Swiss', 1, 1, [1, null]));
    expect(scores()).toEqual([]);
  });
});
