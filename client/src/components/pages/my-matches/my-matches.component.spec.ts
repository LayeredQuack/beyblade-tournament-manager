import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SocketMessageTypes } from '../../../generated/socket-message';
import { FakeServer } from '../../../testing/fake-server';
import { testMatch, testSnapshot } from '../../../testing/snapshot';
import { MyMatchesComponent } from './my-matches.component';

describe('MyMatchesComponent', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());

  it('asks who you are once, then follows your matches as results come in', async () => {
    const server = new FakeServer();
    TestBed.configureTestingModule({ providers: [server.provider, provideRouter([])] });
    const fixture = TestBed.createComponent(MyMatchesComponent);
    const text = () => (fixture.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');
    const push = async (snapshot: unknown) => {
      server.push({ type: SocketMessageTypes.tournamentChanged, payload: { changeType: 'x', tournament: snapshot } });
      await fixture.whenStable();
    };
    server.status$.next('connected');
    server.push({ type: SocketMessageTypes.activeTournamentsLoaded, payload: { tournaments: [] } });
    await fixture.whenStable();
    expect(text()).toContain('No tournament is running');

    const first = testMatch(1, 'Swiss', 1, 1, [1, 2]);
    const second = testMatch(2, 'Swiss', 1, 2, [3, 4]);
    await push(testSnapshot('Swiss', 1, [{ ...first, stadium: 1 }, { ...second, queuePosition: 1 }]));
    const names = [...fixture.nativeElement.querySelectorAll('.names button')] as HTMLButtonElement[];
    names.find((button) => button.textContent!.includes('Player 3'))!.click();
    await fixture.whenStable();
    expect(text()).toContain('Player 1 vs Player 2');
    expect(text()).toMatch(/You are next\s*against Player 4/);

    await push(testSnapshot('Swiss', 1, [testMatch(1, 'Swiss', 1, 1, [1, 2], [4, 0]), { ...second, stadium: 1 }]));
    expect(text()).toMatch(/You are up!\s*Stadium 1\s*against Player 4/);

    await push(testSnapshot('Swiss', 1, [testMatch(1, 'Swiss', 1, 1, [1, 2], [4, 0]), testMatch(2, 'Swiss', 1, 2, [3, 4], [1, 4])]));
    expect(text()).toMatch(/Lost 1–4\s*against Player 4/);

    const again = TestBed.createComponent(MyMatchesComponent);
    await again.whenStable();
    expect((again.nativeElement as HTMLElement).textContent).not.toContain('Who are you?');
  });
});
