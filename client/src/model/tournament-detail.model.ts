import { TournamentStatus } from './active-tournament-summary.model';

export interface TournamentStandingEntry {
  entryId: number;
  playerId: number;
  username: string;
  displayName: string;
  seed: number;
  wins: number;
  losses: number;
  byes: number;
  pointsGiven: number;
  pointsReceived: number;
  isEliminated: boolean;
}

export interface TournamentMatchItem {
  id: number;
  tournamentId: number;
  stage: string;
  roundNumber: number;
  bracketSlot: number;
  player1EntryId: number;
  player1Name: string;
  player2EntryId: number | null;
  player2Name: string;
  winnerEntryId: number | null;
  player1Points: number;
  player2Points: number;
  isCompleted: boolean;
}

export interface TournamentDetail {
  id: number;
  name: string;
  status: TournamentStatus;
  currentRound: number;
  swissRoundsTotal: number;
  topCutSize: number;
  includeThirdPlaceMatch: boolean;
  standings: TournamentStandingEntry[];
  matches: TournamentMatchItem[];
}