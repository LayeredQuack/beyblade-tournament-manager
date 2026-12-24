// AUTO-GENERATED from server/BeybladeTournamentServer/SocketMessage - DO NOT EDIT

export const TournamentStatusValues = {
  swiss: 'Swiss',
  topCut: 'TopCut',
  completed: 'Completed',
} as const;

export type TournamentStatusValuesValue = (typeof TournamentStatusValues)[keyof typeof TournamentStatusValues];

export const MatchStageValues = {
  swiss: 'Swiss',
  quarterfinal: 'Quarterfinal',
  semifinal: 'Semifinal',
  final: 'Final',
  thirdPlace: 'ThirdPlace',
  topCut: 'TopCut',
} as const;

export type MatchStageValuesValue = (typeof MatchStageValues)[keyof typeof MatchStageValues];

export const NextMatchStatusValues = {
  matchAvailable: 'match-available',
  roundComplete: 'round-complete',
  nextRoundRequired: 'next-round-required',
  topCutRequired: 'top-cut-required',
  tournamentCompleted: 'tournament-completed',
} as const;

export type NextMatchStatusValuesValue = (typeof NextMatchStatusValues)[keyof typeof NextMatchStatusValues];

export const TournamentChangeTypeValues = {
  tournamentCreated: 'tournament-created',
  matchResultRecorded: 'match-result-recorded',
  roundGenerated: 'round-generated',
  topCutStarted: 'top-cut-started',
  tournamentCompleted: 'tournament-completed',
  tournamentUpdated: 'tournament-updated',
  matchBeybladesUpdated: 'match-beyblades-updated',
  playerDropped: 'player-dropped',
  playerSwapped: 'player-swapped',
  changeUndone: 'change-undone',
} as const;

export type TournamentChangeTypeValuesValue = (typeof TournamentChangeTypeValues)[keyof typeof TournamentChangeTypeValues];

export const SocketMessageTypes = {
  startTournament: 'start-tournament',
  setRestTarget: 'set-rest-target',
  getPlayers: 'get-players',
  createPlayer: 'create-player',
  updatePlayer: 'update-player',
  setPlayerDisabled: 'set-player-disabled',
  getPastTournaments: 'get-past-tournaments',
  getActiveTournaments: 'get-active-tournaments',
  getTournament: 'get-tournament',
  recordMatchResult: 'record-match-result',
  updateMatchBeyblades: 'update-match-beyblades',
  getNextMatch: 'get-next-match',
  generateNextRound: 'generate-next-round',
  updateTournament: 'update-tournament',
  dropTournamentPlayer: 'drop-tournament-player',
  swapTournamentPlayer: 'swap-tournament-player',
  getBladerProfile: 'get-blader-profile',
  operatorLogin: 'operator-login',
  operatorResume: 'operator-resume',
  operatorLogout: 'operator-logout',
  setOperatorPin: 'set-operator-pin',
  getTournamentChanges: 'get-tournament-changes',
  undoTournamentChange: 'undo-tournament-change',
  getBackups: 'get-backups',
  createBackup: 'create-backup',
  restoreBackup: 'restore-backup',
  tournamentCreated: 'tournament-created',
  tournamentState: 'tournament-state',
  playersLoaded: 'players-loaded',
  playerCreated: 'player-created',
  playerUpdated: 'player-updated',
  pastTournamentsLoaded: 'past-tournaments-loaded',
  activeTournamentsLoaded: 'active-tournaments-loaded',
  nextMatchLoaded: 'next-match-loaded',
  bladerProfileLoaded: 'blader-profile-loaded',
  accessState: 'access-state',
  operatorLoggedIn: 'operator-logged-in',
  tournamentChangesLoaded: 'tournament-changes-loaded',
  backupsLoaded: 'backups-loaded',
  dataRestored: 'data-restored',
  accessChanged: 'access-changed',
  tournamentChanged: 'tournament-changed',
  error: 'error',
  serverVersion: 'server-version',
  restTargetUpdated: 'rest-target-updated',
} as const;

export type SocketMessageTypesValue = (typeof SocketMessageTypes)[keyof typeof SocketMessageTypes];

export interface GetBladerProfileRequestPayload {
  playerId: number;
}

export interface FinishTotals {
  threePoint: number;
  twoPoint: number;
  onePoint: number;
}

export interface HeadToHeadRecord {
  opponentId: number;
  opponentName: string;
  opponentPictureUrl: string | null;
  wins: number;
  losses: number;
  pointsGiven: number;
  pointsReceived: number;
}

export interface ComboRecord {
  combo: string;
  wins: number;
  losses: number;
}

export interface BladerTournamentResult {
  tournamentId: number;
  tournamentName: string;
  createdAt: string;
  playerCount: number;
  placement: number | null;
  isChampion: boolean;
  wins: number;
  losses: number;
}

export interface BladerProfileLoadedResponsePayload {
  player: PlayerListItem;
  finishes: FinishTotals;
  opponents: HeadToHeadRecord[];
  combos: ComboRecord[];
  tournaments: BladerTournamentResult[];
}

export interface OperatorLoginRequestPayload {
  pin: string;
  name: string | null;
}

export interface OperatorResumeRequestPayload {
  token: string;
}

export interface SetOperatorPinRequestPayload {
  pin: string;
  name: string | null;
}

export interface AccessStateResponsePayload {
  isOperator: boolean;
  operatorName: string | null;
  isPinSet: boolean;
  canSetPin: boolean;
}

export interface OperatorLoggedInResponsePayload {
  token: string;
  access: AccessStateResponsePayload;
}

export interface AccessChangedResponsePayload {
  isPinSet: boolean;
}

export interface GetTournamentChangesRequestPayload {
  tournamentId: number;
}

export interface UndoTournamentChangeRequestPayload {
  tournamentId: number;
  changeId: number;
}

export interface TournamentChangeEntry {
  id: number;
  createdAt: string;
  operatorName: string;
  description: string;
  canUndo: boolean;
  undoneAt: string | null;
  undoneBy: string | null;
}

export interface TournamentChangesLoadedResponsePayload {
  tournamentId: number;
  changes: TournamentChangeEntry[];
}

export interface BackupInfo {
  fileName: string;
  label: string;
  createdAt: string;
  sizeBytes: number;
}

export interface RestoreBackupRequestPayload {
  fileName: string;
}

export interface BackupsLoadedResponsePayload {
  folder: string;
  backups: BackupInfo[];
}

export interface DataRestoredResponsePayload {
  label: string;
}

export interface PlayerProfile {
  id: number;
  username: string;
  displayName: string;
  contactInfo: string | null;
  profilePictureUrl: string | null;
  createdAt: string;
  isDisabled: boolean;
}

export interface PlayerRecord {
  tournamentsPlayed: number;
  tournamentsWon: number;
  matchWins: number;
  matchLosses: number;
  byes: number;
  pointsGiven: number;
  pointsReceived: number;
}

export interface PlayerListItem {
  player: PlayerProfile;
  record: PlayerRecord;
}

export interface SocketEnvelope<TPayload> {
  type: string;
  requestId: string | null;
  payload: TPayload;
}

export interface TournamentSetupPlayer {
  username: string;
  displayName: string;
}

export interface StartTournamentRequestPayload {
  name: string;
  swissRoundsTotal: number;
  topCutSize: number;
  players: TournamentSetupPlayer[];
  includeThirdPlaceMatch: boolean;
  stadiumCount: number;
}

export interface GetPlayersRequestPayload {
  searchText: string | null;
  limit: number | null;
  offset: number | null;
  includeRecords: boolean | null;
  isDisabled: boolean | null;
}

export interface CreatePlayerRequestPayload {
  username: string;
  displayName: string;
  profilePictureUrl: string | null;
  contactInfo: string | null;
}

export interface UpdatePlayerRequestPayload {
  playerId: number;
  displayName: string;
  profilePictureUrl: string | null;
  contactInfo: string | null;
}

export interface SetPlayerDisabledRequestPayload {
  playerId: number;
  isDisabled: boolean;
}

export interface GetPastTournamentsRequestPayload {
  limit: number | null;
  offset: number | null;
}

export interface GetActiveTournamentsRequestPayload {
  includeCompletedMatches: boolean | null;
}

export interface GetTournamentRequestPayload {
  tournamentId: number;
  includeMatches: boolean | null;
  includeStandings: boolean | null;
}

export interface RecordMatchResultRequestPayload {
  tournamentId: number;
  matchId: number;
  player1Points: number;
  player2Points: number;
  player1ThreePointFinishes: number;
  player1TwoPointFinishes: number;
  player1OnePointFinishes: number;
  player2ThreePointFinishes: number;
  player2TwoPointFinishes: number;
  player2OnePointFinishes: number;
}

export interface UpdateMatchBeybladesRequestPayload {
  tournamentId: number;
  matchId: number;
  entryId: number;
  beyblades: string;
}

export interface GetNextMatchRequestPayload {
  tournamentId: number;
}

export interface GenerateNextRoundRequestPayload {
  tournamentId: number;
}

export interface UpdateTournamentRequestPayload {
  tournamentId: number;
  name: string;
  swissRoundsTotal: number;
  topCutSize: number;
  includeThirdPlaceMatch: boolean;
  stadiumCount: number | null;
}

export interface DropTournamentPlayerRequestPayload {
  tournamentId: number;
  entryId: number;
}

export interface SwapTournamentPlayerRequestPayload {
  tournamentId: number;
  entryId: number;
  username: string;
  displayName: string;
}

export interface SetRestTargetRequestPayload {
  ip: string;
  port: number;
}

export interface PlayersLoadedResponsePayload {
  players: PlayerListItem[];
  totalCount: number;
  limit: number;
  offset: number;
}

export interface PlayerChangedResponsePayload {
  player: PlayerListItem;
}

export interface PastTournamentsLoadedResponsePayload {
  tournaments: TournamentSummary[];
  totalCount: number;
  limit: number;
  offset: number;
}

export interface ActiveTournamentsLoadedResponsePayload {
  tournaments: TournamentSnapshot[];
}

export interface CreatedTournamentResult {
  tournamentId: number;
  tournamentName: string;
  swissRounds: number;
  topCutSize: number;
  playerCount: number;
  shouldPostRestUpdates: boolean;
}

export interface TournamentStateResponsePayload {
  tournament: TournamentSnapshot;
}

export interface NextMatchLoadedResponsePayload {
  tournamentId: number;
  status: string;
  nextMatch: TournamentMatch | null;
}

export interface TournamentChangedEventPayload {
  changeType: string;
  tournament: TournamentSnapshot;
}

export interface SocketErrorResponsePayload {
  code: string;
  message: string;
  details: Record<string, string[]> | null;
}

export interface ServerVersionResponsePayload {
  version: string;
  joinUrls: string[];
}

export interface RestTargetUpdatedResponsePayload {
  ip: string;
  port: number;
}

export interface TournamentSummary {
  id: number;
  name: string;
  status: string;
  swissRoundsTotal: number;
  currentRound: number;
  topCutSize: number;
  playerCount: number;
  createdAt: string;
  completedAt: string | null;
  includeThirdPlaceMatch: boolean;
  championName: string | null;
  shouldPostRestUpdates: boolean;
  stadiumCount: number;
}

export interface TournamentPlayer {
  entryId: number;
  playerId: number;
  username: string;
  displayName: string;
  profilePictureUrl: string | null;
  seed: number;
  isEliminated: boolean;
  isDropped: boolean;
  externalUsername: string | null;
  platform: string | null;
  combo: string | null;
}

export interface TournamentStanding {
  rank: number;
  player: TournamentPlayer;
  wins: number;
  losses: number;
  byes: number;
  pointsGiven: number;
  pointsReceived: number;
  pointDifferential: number;
  threePointFinishes: number;
  twoPointFinishes: number;
  onePointFinishes: number;
}

export interface TournamentMatch {
  id: number;
  tournamentId: number;
  stage: string;
  roundNumber: number;
  bracketSlot: number;
  player1: TournamentPlayer;
  player2: TournamentPlayer | null;
  winnerEntryId: number | null;
  player1Points: number | null;
  player2Points: number | null;
  isBye: boolean;
  isCompleted: boolean;
  completedAt: string | null;
  player1ThreePointFinishes: number;
  player1TwoPointFinishes: number;
  player1OnePointFinishes: number;
  player2ThreePointFinishes: number;
  player2TwoPointFinishes: number;
  player2OnePointFinishes: number;
  player1Beyblades: string;
  player2Beyblades: string;
  stadium: number | null;
  queuePosition: number | null;
}

export interface TournamentSnapshot {
  tournament: TournamentSummary;
  players: TournamentPlayer[];
  standings: TournamentStanding[];
  matches: TournamentMatch[];
}
