import { PlayerDraft } from "./player-draft.model";

export interface StartTournamentPayload {
  type: 'start-tournament';
  tournamentName: string;
  swissRounds: number;
  topCutSize: number;
  includeThirdPlaceMatch: boolean;
  players: PlayerDraft[];
}