import { computed, signal } from '@angular/core';
import { TournamentMatch } from '../../../generated/socket-message';
import { TournamentService } from '../../../services/tournament-service';
import { EMPTY_SCORE, reconciled, ScoreDraft, withFinish, withTypedPoints } from './scoring.util';

/** The two sides of a match, in the server's order. */
export type PlayerNumber = 1 | 2;

/**
 * A result being entered for one match: both scores, whether it is being saved, and what went
 * wrong. Shared by the Swiss rows and the top-cut bracket. Starts from the saved result, so a
 * correction keeps every detail that is not changed.
 */
export class ScoreEntry {
  private readonly scores;
  private readonly isSaving = signal(false);
  private readonly problem = signal<string | null>(null);

  readonly saving = this.isSaving.asReadonly();
  readonly error = this.problem.asReadonly();

  /** Who is ahead; null while the scores are tied, which cannot be saved. */
  readonly leader = computed<PlayerNumber | null>(() => {
    const difference = this.scores[1]().points - this.scores[2]().points;
    return difference === 0 ? null : difference > 0 ? 1 : 2;
  });

  constructor(
    private readonly tournaments: TournamentService,
    private readonly match: TournamentMatch,
  ) {
    this.scores = {
      1: signal<ScoreDraft>({
        points: match.player1Points ?? 0,
        three: match.player1ThreePointFinishes,
        two: match.player1TwoPointFinishes,
        one: match.player1OnePointFinishes,
      }),
      2: signal<ScoreDraft>({
        points: match.player2Points ?? 0,
        three: match.player2ThreePointFinishes,
        two: match.player2TwoPointFinishes,
        one: match.player2OnePointFinishes,
      }),
    };
  }

  points(player: PlayerNumber): number {
    return this.scores[player]().points;
  }

  addFinish(player: PlayerNumber, points: 3 | 2 | 1): void {
    this.change(player, (score) => withFinish(score, points));
  }

  type(player: PlayerNumber, value: string): void {
    this.change(player, (score) => withTypedPoints(score, value));
  }

  reset(player: PlayerNumber): void {
    this.change(player, () => EMPTY_SCORE);
  }

  /** Returns true once the server has saved it. Otherwise the score stays, ready to try again. */
  async save(): Promise<boolean> {
    if (this.isSaving()) return false;
    if (this.leader() === null) {
      this.problem.set('A battle needs a winner. Scores cannot be tied.');
      return false;
    }

    const one = reconciled(this.scores[1]());
    const two = reconciled(this.scores[2]());
    this.problem.set(null);
    this.isSaving.set(true);
    const result = await this.tournaments.saveMatchResult({
      tournamentId: this.match.tournamentId,
      matchId: this.match.id,
      player1Points: one.points,
      player2Points: two.points,
      player1ThreePointFinishes: one.three,
      player1TwoPointFinishes: one.two,
      player1OnePointFinishes: one.one,
      player2ThreePointFinishes: two.three,
      player2TwoPointFinishes: two.two,
      player2OnePointFinishes: two.one,
    });
    this.isSaving.set(false);
    if (!result.ok) this.problem.set(result.message);
    return result.ok;
  }

  private change(player: PlayerNumber, update: (score: ScoreDraft) => ScoreDraft): void {
    if (this.isSaving()) return;
    this.scores[player].update(update);
    this.problem.set(null);
  }
}
