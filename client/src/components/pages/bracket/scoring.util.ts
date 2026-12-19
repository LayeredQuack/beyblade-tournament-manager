/** Adds a legal finish value to a non-negative match score. */
export function addFinishPoints(currentScore: number, finishPoints: 3 | 2 | 1): number {
  return Math.max(0, Number.isFinite(currentScore) ? currentScore : 0) + finishPoints;
}

/** Converts finish counters into their corresponding score contribution. */
export function calculateFinishPoints(three: number, two: number, one: number): number {
  return Math.max(0, three) * 3 + Math.max(0, two) * 2 + Math.max(0, one);
}
