/** One side of a result being entered. Finishes are optional detail behind the score. */
export interface ScoreDraft {
  points: number;
  three: number;
  two: number;
  one: number;
}

export const EMPTY_SCORE: ScoreDraft = { points: 0, three: 0, two: 0, one: 0 };

/** Adds a legal finish value to a non-negative match score. */
export function addFinishPoints(currentScore: number, finishPoints: 3 | 2 | 1): number {
  return Math.max(0, Number.isFinite(currentScore) ? currentScore : 0) + finishPoints;
}

/** Converts finish counters into their corresponding score contribution. */
export function calculateFinishPoints(three: number, two: number, one: number): number {
  return Math.max(0, three) * 3 + Math.max(0, two) * 2 + Math.max(0, one);
}

export function withFinish(draft: ScoreDraft, points: 3 | 2 | 1): ScoreDraft {
  return {
    points: addFinishPoints(draft.points, points),
    three: draft.three + (points === 3 ? 1 : 0),
    two: draft.two + (points === 2 ? 1 : 0),
    one: draft.one + (points === 1 ? 1 : 0),
  };
}

/**
 * Applies a typed score. The server rejects finishes that do not add up to the score, so
 * they are dropped when the typed number no longer matches them.
 */
export function withTypedPoints(draft: ScoreDraft, value: string | number): ScoreDraft {
  const points = Math.min(999, Math.max(0, Math.floor(Number(value) || 0)));
  return calculateFinishPoints(draft.three, draft.two, draft.one) === points
    ? { ...draft, points }
    : { ...EMPTY_SCORE, points };
}

/** Finishes only count when they explain the whole score. */
export function reconciled(draft: ScoreDraft): ScoreDraft {
  return withTypedPoints(draft, draft.points);
}
