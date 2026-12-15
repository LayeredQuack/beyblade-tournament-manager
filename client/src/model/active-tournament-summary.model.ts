export type TournamentStatus = 'Swiss' | 'TopCut' | 'Completed';

export interface ActiveTournamentSummary {
  id: number;
  name: string;
  status: TournamentStatus;
  currentRound: number;
  swissRoundsTotal: number;
  topCutSize: number;
  includeThirdPlaceMatch?: boolean;
  playerCount: number;
}