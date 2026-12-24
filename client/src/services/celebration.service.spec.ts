import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { TournamentSnapshot } from '../generated/socket-message';
import { testMatch as match, testSnapshot as snapshot } from '../testing/snapshot';
import { CelebrationService } from './celebration.service';
import { SoundService } from './sound.service';
import { TournamentService } from './tournament-service';

describe('CelebrationService', () => {
  const currentTournament = signal<TournamentSnapshot | null>(null);
  let service: CelebrationService;

  const show = (next: TournamentSnapshot) => { currentTournament.set(next); TestBed.tick(); };
  const swiss = (...scores: ([number, number] | undefined)[]) =>
    scores.map((score, i) => match(i + 1, 'Swiss', 1, i + 1, [i * 2 + 1, i * 2 + 2], score));

  beforeEach(() => {
    vi.useFakeTimers();
    currentTournament.set(null);
    TestBed.configureTestingModule({
      providers: [
        { provide: TournamentService, useValue: { currentTournament, tournamentCreated$: new Subject() } },
        { provide: SoundService, useValue: { play: () => { throw new Error('no audio device'); }, stop: () => undefined } },
      ],
    });
    service = TestBed.inject(CelebrationService);
    TestBed.tick();
  });
  afterEach(() => vi.useRealTimers());

  it('shows the newest win, never a backlog, and clears itself even without audio', () => {
    show(snapshot('Swiss', 1, swiss(undefined, undefined, undefined)));
    show(snapshot('Swiss', 1, swiss([3, 1], undefined, undefined)));
    show(snapshot('Swiss', 1, swiss([3, 1], [3, 1], undefined)));
    expect(service.current()).toMatchObject({ kind: 'victory', player: { entryId: 3 } });
    vi.advanceTimersByTime(10_000);
    expect(service.current()).toBeNull();
  });

  it('holds the champion on screen until it is closed', () => {
    const semis = [match(1, 'TopCut', 1, 1, [1, 4], [3, 0]), match(2, 'TopCut', 1, 2, [2, 3], [3, 0])];
    show(snapshot('TopCut', 2, [...semis, match(3, 'TopCut', 2, 1, [1, 2])]));
    show(snapshot('Completed', 2, [...semis, match(3, 'TopCut', 2, 1, [1, 2], [7, 5])]));
    expect(service.current()?.kind).toBe('champion');
    vi.advanceTimersByTime(600_000);
    expect(service.current()?.kind).toBe('champion');
    service.dismiss();
    expect(service.current()).toBeNull();
  });
});
