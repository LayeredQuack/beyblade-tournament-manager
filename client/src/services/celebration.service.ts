import { effect, inject, Service, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { TournamentSnapshot } from '../generated/socket-message';
import { Celebration, championCelebration, detectCelebrations } from '../utils/celebrations';
import { SoundService } from './sound.service';
import { TournamentService } from './tournament-service';

/** Seconds of drum roll before the champion's name lands. The overlay uses the same value. */
export const CHAMPION_REVEAL_SECONDS = 2.2;

const DURATION_MS: Record<Exclude<Celebration['kind'], 'champion'>, number> = {
  victory: 1700,
  advance: 2600,
  stage: 3000,
  start: 3600,
};

/** Turns tournament updates into a queue of on-screen celebrations with matching sound. */
@Service()
export class CelebrationService {
  private readonly tournaments = inject(TournamentService);
  private readonly sound = inject(SoundService);
  private previous: TournamentSnapshot | null = null;
  private queue: Celebration[] = [];
  private timer: ReturnType<typeof setTimeout> | null = null;

  readonly current = signal<Celebration | null>(null);

  constructor() {
    effect(() => {
      const next = this.tournaments.currentTournament();
      untracked(() => this.onSnapshot(next));
    });

    this.tournaments.tournamentCreated$.pipe(takeUntilDestroyed()).subscribe(({ tournament }) => {
      if (this.tournaments.selectedTournamentId() !== tournament.id) return;
      this.enqueue([{
        kind: 'start',
        title: tournament.name,
        kanji: '大会開始',
        subtitle: `${tournament.playerCount} bladers. One champion.`,
      }]);
    });
  }

  /** Runs the crowning ceremony again, for photos or a late projector. */
  crown(snapshot: TournamentSnapshot): void {
    const celebration = championCelebration(snapshot);
    if (celebration) this.enqueue([celebration]);
  }

  /** Clears whatever is on screen; the next queued celebration, if any, follows. */
  dismiss(): void {
    if (this.current()?.kind === 'champion') this.sound.stop();
    this.advanceQueue();
  }

  private onSnapshot(next: TournamentSnapshot | null): void {
    const previous = this.previous;
    // Keep the last good snapshot through a reload of the same event.
    if (next) this.previous = next;
    try {
      this.enqueue(detectCelebrations(previous, next));
    } catch (error) {
      console.warn('Celebration skipped', error);
    }
  }

  private enqueue(celebrations: Celebration[]): void {
    if (celebrations.length === 0) return;
    if (celebrations.some((item) => item.kind === 'champion')) {
      // Nothing upstages the champion.
      this.queue = [...celebrations];
      this.advanceQueue();
      return;
    }

    // When results come in quickly, show the newest instead of building a backlog.
    const stages = this.queue.filter((item) => item.kind === 'stage');
    this.queue = [...stages, ...celebrations];
    const showing = this.current()?.kind;
    if (showing === undefined || showing === 'victory' || showing === 'advance') this.advanceQueue();
  }

  private advanceQueue(): void {
    if (this.timer) {
      clearTimeout(this.timer);
      this.timer = null;
    }

    const next = this.queue.shift() ?? null;
    this.current.set(next);
    if (!next) return;

    // Schedule the exit before playing: a broken audio device must not leave a banner stuck on screen.
    if (next.kind !== 'champion') {
      this.timer = setTimeout(() => this.advanceQueue(), DURATION_MS[next.kind]);
    }

    this.sound.play((board) => {
      switch (next.kind) {
        case 'champion': return board.champion(CHAMPION_REVEAL_SECONDS);
        case 'stage': return board.stage(next.stage.kind === 'final');
        case 'start': return board.start();
        case 'advance': return board.advance();
        case 'victory': return board.victory();
      }
    });
  }
}
