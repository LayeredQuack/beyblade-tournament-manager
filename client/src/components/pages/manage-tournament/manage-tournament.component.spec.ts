import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CreateDraftService } from '../../../services/create-draft.service';
import { FakeServer } from '../../../testing/fake-server';
import { ManageTournamentComponent } from './manage-tournament.component';

describe('ManageTournamentComponent', () => {
  it('asks before skipping Swiss when the top cut is larger than the roster', async () => {
    const server = new FakeServer();
    server.status$.next('connected');
    TestBed.configureTestingModule({ providers: [server.provider, provideRouter([])] });
    TestBed.inject(CreateDraftService).value = {
      name: 'Cup', swissRounds: 3, topCutSize: 8, includeThirdPlaceMatch: false, stadiumCount: 1,
      players: [1, 2, 3, 4, 5, 6].map((id) => ({ playerId: id, username: `p${id}`, displayName: `P ${id}`, profilePictureUrl: null })),
    };
    const fixture = TestBed.createComponent(ManageTournamentComponent);
    const page = fixture.nativeElement as HTMLElement;
    const button = (name: string) => [...page.querySelectorAll('button')].find((item) => item.textContent!.includes(name));
    const value = (id: string) => page.querySelector<HTMLInputElement>(`#${id}`)!.value;
    await fixture.whenStable();
    expect(button('Start Tournament')!.disabled).toBe(true);

    button('Keep Swiss, top cut of 4')!.click();
    await fixture.whenStable();
    expect([value('swissRounds'), value('topCutSize')]).toEqual(['3', '4']);
    expect(button('Start Tournament')!.disabled).toBe(false);

    const topCut = page.querySelector<HTMLInputElement>('#topCutSize')!;
    topCut.value = '16';
    topCut.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(value('swissRounds')).toBe('3');

    button('Skip Swiss, all 6 in the bracket')!.click();
    await fixture.whenStable();
    expect([value('swissRounds'), value('topCutSize')]).toEqual(['0', '6']);
    expect(button('Start Tournament')!.disabled).toBe(false);
  });
});
