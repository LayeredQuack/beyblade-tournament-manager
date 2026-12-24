import { ComponentFixture, TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { CommandResult } from '../../../services/socket-command.service';
import { TournamentService } from '../../../services/tournament-service';
import { PlayerBeybladesComponent } from './player-beyblades.component';

describe('PlayerBeybladesComponent', () => {
  let fixture: ComponentFixture<PlayerBeybladesComponent>;
  let answer: (result: CommandResult) => Promise<void>;
  const updateMatchBeyblades = vi.fn((_input: unknown) => new Promise<CommandResult>((resolve) => {
    answer = async (result) => {
      resolve(result);
      await new Promise((done) => setTimeout(done));
      await fixture.whenStable();
    };
  }));

  const editor = () => document.querySelector<HTMLTextAreaElement>('.beyblades-popover textarea');
  const click = async (label: string) => {
    [...document.querySelectorAll<HTMLButtonElement>('.beyblades-popover button')]
      .find((button) => button.textContent?.includes(label))!.click();
    await fixture.whenStable();
  };
  const type = async (text: string) => {
    editor()!.value = text;
    editor()!.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  };

  beforeEach(async () => {
    updateMatchBeyblades.mockClear();
    await TestBed.configureTestingModule({
      imports: [PlayerBeybladesComponent],
      providers: [{ provide: TournamentService, useValue: { updateMatchBeyblades } }],
    }).compileComponents();
    fixture = TestBed.createComponent(PlayerBeybladesComponent);
    const inputs = { playerName: 'Kai', tournamentId: 7, matchId: 1, entryId: 2, beyblades: 'Old combo' };
    for (const [name, value] of Object.entries(inputs)) fixture.componentRef.setInput(name, value);
    await fixture.whenStable();
    fixture.nativeElement.querySelector('.player-name-trigger').click();
    await fixture.whenStable();
    await click('EDIT');
  });

  afterEach(() => fixture.destroy());

  it('closes only once the server has the new text', async () => {
    await type('Wizard Rod');
    await click('SAVE');
    expect(updateMatchBeyblades).toHaveBeenCalledWith({ tournamentId: 7, matchId: 1, entryId: 2, beyblades: 'Wizard Rod' });
    expect(editor()?.value).toBe('Wizard Rod');

    fixture.componentRef.setInput('beyblades', 'Wizard Rod');
    await answer({ ok: true });
    expect(editor()).toBeNull();
  });

  it('keeps the text and allows another try when the save fails', async () => {
    await type('Wizard Rod');
    await click('SAVE');
    await answer({ ok: false, message: 'The server did not answer.' });
    expect(document.querySelector('.beyblades-popover [role=alert]')?.textContent).toContain('did not answer');
    expect(editor()?.value).toBe('Wizard Rod');
    await click('SAVE');
    expect(updateMatchBeyblades).toHaveBeenCalledTimes(2);
  });

  it('closes without saving when nothing changed', async () => {
    await click('SAVE');
    expect(updateMatchBeyblades).not.toHaveBeenCalled();
    expect(editor()).toBeNull();
  });
});
