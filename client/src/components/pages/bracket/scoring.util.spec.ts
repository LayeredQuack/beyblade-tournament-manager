import { addFinishPoints, calculateFinishPoints } from './scoring.util';

describe('match scoring utilities', () => {
  it('adds each supported finish value to a non-negative score', () => {
    expect(addFinishPoints(2, 3)).toBe(5);
    expect(addFinishPoints(2, 2)).toBe(4);
    expect(addFinishPoints(2, 1)).toBe(3);
  });

  it('treats invalid score input as zero', () => {
    expect(addFinishPoints(Number.NaN, 3)).toBe(3);
  });

  it('calculates the score represented by finish counters', () => {
    expect(calculateFinishPoints(2, 1, 3)).toBe(11);
  });
});
