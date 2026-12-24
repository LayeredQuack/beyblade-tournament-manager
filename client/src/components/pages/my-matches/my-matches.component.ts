import { DOCUMENT } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TournamentMatch, TournamentPlayer, TournamentSnapshot } from '../../../generated/socket-message';
import { TournamentService } from '../../../services/tournament-service';
import { isIn } from '../../../utils/match-queue';
import { matchStageName } from '../../../utils/tournament-stage';
import { ActiveTournamentSelectorComponent } from '../../shared/active-tournament-selector.component';
import { PlayerAvatarComponent } from '../../shared/player-avatar.component';
import { StadiumBoardComponent } from '../../shared/stadium-board.component';
import { sortTournamentStandings } from '../bracket/standings.util';
import { BladerStatusComponent } from './blader-status.component';

const STORAGE_KEY = 'beyblade-tournament-manager.my-player';

/** A player's own page: pick your name once, then see where to be. */
@Component({
  selector: 'app-my-matches',
  imports: [RouterLink, ActiveTournamentSelectorComponent, PlayerAvatarComponent, StadiumBoardComponent, BladerStatusComponent],
  templateUrl: './my-matches.component.html',
  styleUrl: './my-matches.component.less',
})
export class MyMatchesComponent implements OnInit {
  private readonly tournaments = inject(TournamentService);
  private readonly storage = inject(DOCUMENT).defaultView?.localStorage;

  protected readonly snapshot = this.tournaments.currentTournament;
  protected readonly activeTournaments = this.tournaments.activeTournaments;
  protected readonly selectedTournamentId = this.tournaments.selectedTournamentId;
  protected readonly connected = computed(() => this.tournaments.connectionStatus() === 'connected');

  private readonly playerId = signal(this.load());

  protected readonly me = computed<TournamentPlayer | null>(
    () => this.snapshot()?.players.find((player) => player.playerId === this.playerId()) ?? null,
  );
  protected readonly roster = computed(() =>
    [...(this.snapshot()?.players ?? [])].sort((a, b) => a.displayName.localeCompare(b.displayName)),
  );
  protected readonly standing = computed(() => {
    const rows = sortTournamentStandings(this.snapshot()?.standings ?? []);
    const index = rows.findIndex((row) => row.player.entryId === this.me()?.entryId);
    return index < 0 ? null : { ...rows[index], place: index + 1, of: rows.length };
  });
  protected readonly results = computed(() => {
    const [snapshot, me] = [this.snapshot(), this.me()];
    if (!snapshot || !me) return [];
    return snapshot.matches
      .filter((match) => match.isCompleted && isIn(match, me.entryId))
      .map((match) => describe(snapshot, match, me.entryId))
      .reverse();
  });

  ngOnInit(): void {
    this.tournaments.connect();
  }

  protected choose(player: TournamentPlayer | null): void {
    this.playerId.set(player?.playerId ?? null);
    try {
      if (player) this.storage?.setItem(STORAGE_KEY, String(player.playerId));
      else this.storage?.removeItem(STORAGE_KEY);
    } catch {
      // Remembered until the page is reloaded.
    }
  }

  protected selectTournament(id: number | null): void {
    this.tournaments.selectTournament(id);
  }

  private load(): number | null {
    try {
      return Number(this.storage?.getItem(STORAGE_KEY)) || null;
    } catch {
      return null;
    }
  }
}

function describe(snapshot: TournamentSnapshot, match: TournamentMatch, entryId: number) {
  const first = match.player1.entryId === entryId;
  return {
    id: match.id,
    stage: matchStageName(snapshot, match),
    opponent: first ? match.player2 : match.player1,
    won: match.winnerEntryId === entryId,
    score: first
      ? `${match.player1Points ?? 0}–${match.player2Points ?? 0}`
      : `${match.player2Points ?? 0}–${match.player1Points ?? 0}`,
  };
}
