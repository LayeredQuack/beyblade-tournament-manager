import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { TournamentMatch, TournamentStanding } from '../../../../generated/socket-message';
import { TournamentService } from '../../../../services/tournament-service';
import { PlayerAvatarComponent } from '../../../shared/player-avatar.component';
import { PlayerBeybladesComponent } from '../../../shared/player-beyblades/player-beyblades.component';
import { FinishPointValue, PointButtonsComponent } from '../../../shared/point-buttons.component';
import { ScoreEntry } from '../score-entry';
import {
  BracketMatch,
  buildEmptyBracket,
  clampTopCutSize,
  hydrateBracketFromMatches,
  nextPowerOfTwo,
  playerNumber,
  seedPlayersIntoBracket,
  Side,
} from './bracket.util';
import { extractPlayers } from './player.adapter';

type ViewMode = 'bracket' | 'table';

interface OpenEntry {
  score: ScoreEntry;
  /** Reopened to correct a result that was already saved. */
  correcting: boolean;
}

@Component({
  selector: 'app-top-cut',
  imports: [NgTemplateOutlet, PlayerAvatarComponent, PointButtonsComponent, PlayerBeybladesComponent],
  templateUrl: './top-cut.component.html',
  styleUrl: './top-cut.component.less',
})
export class TopCutComponent {
  private readonly tournamentService = inject(TournamentService);

  readonly matches = input.required<TournamentMatch[]>();
  readonly standings = input<TournamentStanding[]>([]);
  readonly topCutSize = input<number>(0);
  readonly includeThirdPlaceMatch = input<boolean>(false);
  readonly readOnly = input<boolean>(false);

  readonly viewMode = signal<ViewMode>('bracket');
  /** Scores being entered, by server match id. A match without one shows its saved result. */
  private readonly entries = signal<ReadonlyMap<number, OpenEntry>>(new Map());

  readonly players = computed(() => extractPlayers(this.matches() ?? [], this.standings() ?? []));

  readonly size = computed(() => {
    // Persisted opening slots preserve the original size after drops.
    const openingSlots = Math.max(0, ...(this.matches() ?? [])
      .filter((match) => match.stage.toLowerCase() === 'topcut' && match.roundNumber === 1)
      .map((match) => match.bracketSlot));
    return openingSlots > 0
      ? nextPowerOfTwo(openingSlots * 2)
      : clampTopCutSize(this.topCutSize() ?? 0, this.players().length);
  });

  readonly state = computed(() => hydrateBracketFromMatches(
    seedPlayersIntoBracket(
      buildEmptyBracket(this.size(), this.includeThirdPlaceMatch()),
      this.players().slice(0, this.size()),
    ),
    this.matches() ?? [],
  ));

  readonly rounds = computed(() => this.state().rounds);
  readonly thirdPlace = computed(() => this.state().thirdPlace);
  readonly champion = computed(() => this.state().champion);
  readonly hasPlayers = computed(() => this.players().length >= 2);
  readonly tableMatches = computed(() => {
    const { rounds, thirdPlace } = this.state();
    const rows = rounds.flatMap((round) => round.matches.map((match) => ({ match, roundName: round.name })));
    return thirdPlace ? [...rows, { match: thirdPlace, roundName: '3rd place' }] : rows;
  });

  constructor() {
    // Unsaved scores survive other people's updates, unless the match is gone or someone
    // else has already recorded its result.
    effect(() => {
      const byId = new Map(this.matches().map((match) => [match.id, match]));
      untracked(() => this.entries.update((entries) => new Map([...entries].filter(([id, entry]) => {
        const match = byId.get(id);
        if (!match || match.player2 === null) return false;
        return !match.isCompleted || entry.correcting || entry.score.saving();
      }))));
    });
  }

  setView(mode: ViewMode): void {
    this.viewMode.set(mode);
  }

  pointsFor(match: BracketMatch, side: Side): number {
    const player = playerNumber(match, side);
    const score = this.entryFor(match)?.score;
    if (score && player) return score.points(player);
    return (side === 'A' ? match.slotA : match.slotB).score ?? 0;
  }

  errorFor(match: BracketMatch): string | null {
    return this.entryFor(match)?.score.error() ?? null;
  }

  isPending(match: BracketMatch): boolean {
    return this.entryFor(match)?.score.saving() ?? false;
  }

  isCorrecting(match: BracketMatch): boolean {
    return this.entryFor(match)?.correcting ?? false;
  }

  /** The server has created this match and its score can be entered now. */
  isOpen(match: BracketMatch): boolean {
    return !this.readOnly() && match.backendMatchId !== null &&
      (!match.locked || this.isCorrecting(match)) &&
      playerNumber(match, 'A') !== null && playerNumber(match, 'B') !== null &&
      !match.slotA.isBye && !match.slotB.isBye;
  }

  canCorrect(match: BracketMatch): boolean {
    return !this.readOnly() && match.locked && !this.isCorrecting(match) && match.backendMatchId !== null &&
      match.backendPlayer2EntryId !== null;
  }

  canConfirm(match: BracketMatch): boolean {
    return this.isOpen(match) && !this.isPending(match) && this.leader(match) !== null;
  }

  /** The side that won, or that is ahead in the score being entered. */
  leader(match: BracketMatch): Side | null {
    if (this.isOpen(match)) {
      const lead = this.pointsFor(match, 'A') - this.pointsFor(match, 'B');
      return lead === 0 ? null : lead > 0 ? 'A' : 'B';
    }
    return match.slotA.isWinner ? 'A' : match.slotB.isWinner ? 'B' : null;
  }

  addFinish(match: BracketMatch, side: Side, points: FinishPointValue): void {
    this.scoreFor(match)?.addFinish(playerNumber(match, side)!, points);
  }

  typeScore(match: BracketMatch, side: Side, value: string): void {
    this.scoreFor(match)?.type(playerNumber(match, side)!, value);
  }

  resetSide(match: BracketMatch, side: Side): void {
    this.scoreFor(match)?.reset(playerNumber(match, side)!);
  }

  startCorrection(match: BracketMatch): void {
    if (this.canCorrect(match)) this.openEntry(match, true);
  }

  cancelCorrection(match: BracketMatch): void {
    this.closeEntry(match.backendMatchId);
  }

  async confirm(match: BracketMatch): Promise<void> {
    if (!this.canConfirm(match)) return;
    if (await this.scoreFor(match)?.save()) this.closeEntry(match.backendMatchId);
  }

  private entryFor(match: BracketMatch): OpenEntry | undefined {
    return match.backendMatchId === null ? undefined : this.entries().get(match.backendMatchId);
  }

  /** The score being entered, started on first use. Nothing if this match cannot be scored now. */
  private scoreFor(match: BracketMatch): ScoreEntry | undefined {
    if (!this.isOpen(match)) return undefined;
    return (this.entryFor(match) ?? this.openEntry(match, false))?.score;
  }

  private openEntry(match: BracketMatch, correcting: boolean): OpenEntry | undefined {
    const saved = this.matches().find((item) => item.id === match.backendMatchId);
    if (!saved) return undefined;
    const entry = { score: new ScoreEntry(this.tournamentService, saved), correcting };
    this.entries.update((entries) => new Map(entries).set(saved.id, entry));
    return entry;
  }

  private closeEntry(id: number | null): void {
    this.entries.update((entries) => new Map([...entries].filter(([key]) => key !== id)));
  }
}
