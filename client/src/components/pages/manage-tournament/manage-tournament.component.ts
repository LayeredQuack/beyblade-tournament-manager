import { Component, computed, effect, inject, OnInit, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { NgbAlertModule } from '@ng-bootstrap/ng-bootstrap';
import {
  TournamentPlayer,
  TournamentSnapshot,
} from '../../../generated/socket-message';
import { CreateDraftService, RosterDraftPlayer } from '../../../services/create-draft.service';
import { PlayerService } from '../../../services/player-service';
import { TournamentService } from '../../../services/tournament-service';
import { validatePlayerList } from '../../../utils/username-validation';
import {
  PickerPlayer,
  PlayerPickerComponent,
} from '../../shared/player-picker.component';
import { PlayerAvatarComponent } from '../../shared/player-avatar.component';

type ManageMode = 'create' | 'edit';

@Component({
  selector: 'app-manage-tournament',
  imports: [
    FormsModule,
    NgbAlertModule,
    RouterLink,
    PlayerPickerComponent,
    PlayerAvatarComponent,
  ],
  templateUrl: './manage-tournament.component.html',
  styleUrl: './manage-tournament.component.less'
})
export class ManageTournamentComponent implements OnInit {
  private readonly tournamentService = inject(TournamentService);
  private readonly playerService = inject(PlayerService);
  private readonly createDraft = inject(CreateDraftService);
  private readonly router = inject(Router);

  protected readonly mode = signal<ManageMode>('create');

  protected readonly tournamentName = signal(this.createDraft.value.name);
  protected readonly swissRounds = signal(this.createDraft.value.swissRounds);
  protected readonly topCutSize = signal(this.createDraft.value.topCutSize);
  protected readonly includeThirdPlaceMatch = signal(this.createDraft.value.includeThirdPlaceMatch);

  protected readonly players = signal<RosterDraftPlayer[]>(this.createDraft.value.players);

  /** Entry whose drop is waiting for a second, confirming click. */
  protected readonly dropEntryId = signal<number | null>(null);

  protected readonly swapEntryId = signal<number | null>(null);
  protected readonly swapCandidate = signal<PickerPlayer | null>(null);

  protected readonly directory = computed<PickerPlayer[]>(() =>
    this.playerService.players().map((row) => ({
      playerId: row.player.id,
      username: row.player.username,
      displayName: row.player.displayName,
      profilePictureUrl: row.player.profilePictureUrl,
    }))
  );

  protected readonly rosterUsernames = computed(() =>
    this.players().map((player) => player.username)
  );

  protected readonly activeRosterUsernames = computed(() =>
    this.rosterPlayers()
      .filter((player) => !player.isDropped)
      .map((player) => player.username)
  );

  protected readonly activeTournaments = this.tournamentService.activeTournaments;
  protected readonly selectedTournamentId = this.tournamentService.selectedTournamentId;
  protected readonly currentTournament = this.tournamentService.currentTournament;

  protected readonly isConnected = computed(
    () => this.tournamentService.connectionStatus() === 'connected'
  );
  protected readonly isSubmitting = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly statusMessage = signal<string | null>(null);

  protected readonly isCreate = computed(() => this.mode() === 'create');
  protected readonly isEdit = computed(() => this.mode() === 'edit');

  protected readonly selectedSummary = computed(() => {
    const id = this.selectedTournamentId();
    return this.activeTournaments().find((t) => t.id === id) ?? this.currentTournament()?.tournament ?? null;
  });

  protected readonly rosterPlayers = computed<TournamentPlayer[]>(() => {
    const snap = this.currentTournament();
    if (!snap || this.selectedTournamentId() !== snap.tournament.id) {
      return [];
    }
    return [...snap.players].sort((a, b) => a.seed - b.seed);
  });

  protected readonly activeRosterCount = computed(
    () => this.rosterPlayers().filter((p) => !p.isDropped).length
  );

  protected readonly settingsLocked = computed(() => {
    const status = this.currentTournament()?.tournament.status;
    return this.isEdit() && (status === 'TopCut' || status === 'Completed');
  });

  protected readonly minSwissRounds = computed(() => {
    const info = this.currentTournament()?.tournament;
    if (!info || this.isCreate()) {
      return 0;
    }
    if (info.status !== 'Swiss') {
      return info.swissRoundsTotal;
    }
    if (info.swissRoundsTotal === 0) {
      return 0;
    }
    return Math.max(info.currentRound, 1);
  });

  protected readonly formatSummary = computed(() => {
    const swiss = Number(this.swissRounds());
    const topCut = Number(this.topCutSize());
    const count = this.isCreate() ? this.players().length : this.activeRosterCount();
    const third = this.includeThirdPlaceMatch() ? ' + 3rd Place' : '';

    if (swiss === 0) {
      return `Direct Single Elimination (${count} bracket slots${third})`;
    }
    if (topCut >= 2) {
      return `Swiss (${swiss} rounds) -> Top ${topCut} Cut${third}`;
    }
    return `Swiss Only (${swiss} rounds)`;
  });

  protected readonly canStart = computed(() => {
    const swiss = Number(this.swissRounds());
    const topCut = Number(this.topCutSize());
    const playerCount = this.players().length;

    if (!this.isCreate() || !this.isConnected() || this.isSubmitting()) {
      return false;
    }
    if (!this.tournamentName().trim() || swiss < 0 || topCut < 0 || playerCount < 2) {
      return false;
    }
    if (swiss === 0 && topCut !== playerCount) {
      return false;
    }
    if (swiss > 0 && topCut === 1) {
      return false;
    }
    return true;
  });

  protected readonly canSave = computed(() => {
    if (!this.isEdit() || !this.isConnected() || this.isSubmitting()) {
      return false;
    }
    if (!this.selectedTournamentId() || !this.tournamentName().trim()) {
      return false;
    }
    const swiss = Number(this.swissRounds());
    const topCut = Number(this.topCutSize());
    if (swiss < this.minSwissRounds() || topCut < 0 || topCut === 1) {
      return false;
    }
    if (!this.settingsLocked() && topCut > this.activeRosterCount()) {
      return false;
    }
    return true;
  });

  constructor() {
    this.tournamentService.tournamentCreated$
      .pipe(takeUntilDestroyed())
      .subscribe(({ tournament }) => {
        const startedHere = this.isCreate() && this.isSubmitting();
        this.isSubmitting.set(false);
        if (startedHere) {
          this.createDraft.clear();
          this.restoreDraft();
          void this.router.navigateByUrl('/bracket');
        }
        this.statusMessage.set(
          `Started "${tournament.name}" (#${tournament.id}) with ${tournament.playerCount} players.`
        );
        this.tournamentService.requestActiveTournaments();
      });

    this.tournamentService.errors$
      .pipe(takeUntilDestroyed())
      .subscribe((message) => {
        this.isSubmitting.set(false);
        this.errorMessage.set(message);
      });

    // Leaving to register a late blader must not lose the roster picked so far.
    effect(() => {
      const draft = {
        name: this.tournamentName(),
        swissRounds: this.swissRounds(),
        topCutSize: this.topCutSize(),
        includeThirdPlaceMatch: this.includeThirdPlaceMatch(),
        players: this.players(),
      };
      if (untracked(this.isCreate)) this.createDraft.save(draft);
    });

    effect(() => {
      if (!this.isConnected()) this.isSubmitting.set(false);
    });

    effect(() => {
      if (this.mode() !== 'edit') {
        return;
      }
      const snap = this.currentTournament();
      this.applySnapshot(snap);
    });
  }

  ngOnInit(): void {
    this.tournamentService.connect();
    this.playerService.connect();
    if (this.isConnected()) {
      this.tournamentService.requestActiveTournaments();
      this.playerService.requestPlayers();
    }
  }

  protected setMode(next: ManageMode): void {
    if (this.mode() === next) {
      return;
    }

    this.mode.set(next);
    this.swapEntryId.set(null);
    this.dropEntryId.set(null);
    this.errorMessage.set(null);
    this.statusMessage.set(null);

    if (next === 'create') {
      this.restoreDraft();
      return;
    }

    const existingId = this.selectedTournamentId() ?? this.activeTournaments()[0]?.id ?? null;
    if (existingId) {
      this.tournamentService.selectTournament(existingId);
    } else {
      this.tournamentService.selectTournament(null);
    }
  }

  protected selectTournament(idValue: string | number | null): void {
    const parsed = Number(idValue);
    const id = Number.isFinite(parsed) && parsed > 0 ? parsed : null;
    this.swapEntryId.set(null);
    this.tournamentService.selectTournament(id);
  }

  protected onTopCutChange(value: number): void {
    if (this.settingsLocked()) {
      return;
    }

    const nextTopCut = Math.max(0, Number(value));
    const playerCount = this.isCreate() ? this.players().length : this.activeRosterCount();

    if (this.isCreate() && playerCount >= 2 && nextTopCut > playerCount) {
      this.swissRounds.set(0);
      this.topCutSize.set(playerCount);
      this.statusMessage.set(
        `Switched to Direct Single Elimination (${playerCount} slots) since Top Cut exceeded ${playerCount} players.`
      );
      return;
    }

    this.topCutSize.set(nextTopCut);
  }

  protected onSwissChange(value: number): void {
    if (this.settingsLocked()) {
      return;
    }
    const next = Math.max(this.isEdit() ? this.minSwissRounds() : 0, Number(value));
    this.swissRounds.set(next);
  }

  protected applyDirectEliminationDefaults(): void {
    if (this.isEdit()) {
      return;
    }
    this.swissRounds.set(0);
    this.topCutSize.set(Math.max(2, this.players().length));
  }

  protected addPlayer(player: PickerPlayer): void {
    const exists = this.players().some((p) => p.username === player.username);
    if (exists) {
      this.errorMessage.set(`Player "${player.username}" is already in the roster.`);
      return;
    }

    const updated = [...this.players(), player];
    this.players.set(updated);

    if (Number(this.swissRounds()) === 0) {
      this.topCutSize.set(updated.length);
    }

    this.errorMessage.set(null);
  }

  protected removePlayer(index: number): void {
    const updated = this.players().filter((_, i) => i !== index);
    this.players.set(updated);

    if (Number(this.swissRounds()) === 0) {
      this.topCutSize.set(Math.max(2, updated.length));
    }
  }

  protected startTournament(): void {
    if (!this.canStart()) {
      this.errorMessage.set(
        'Check tournament settings, add at least 2 players, and ensure /ws is connected.'
      );
      return;
    }

    const rosterError = validatePlayerList(this.players());
    if (rosterError) {
      this.errorMessage.set(rosterError);
      return;
    }

    this.isSubmitting.set(true);
    this.errorMessage.set(null);
    this.statusMessage.set(null);

    const sent = this.tournamentService.startTournament({
      name: this.tournamentName(),
      swissRoundsTotal: this.swissRounds(),
      topCutSize: this.topCutSize(),
      includeThirdPlaceMatch: this.includeThirdPlaceMatch(),
      players: this.players().map((p) => ({
        username: p.username,
        displayName: p.displayName,
      })),
    });

    if (!sent) {
      this.isSubmitting.set(false);
      return;
    }

    this.swissRounds.set(sent.swissRoundsTotal);
    this.topCutSize.set(sent.topCutSize);
  }

  protected saveTournament(): void {
    const tournamentId = this.selectedTournamentId();
    if (!this.canSave() || tournamentId === null) {
      this.errorMessage.set('Select an active tournament and check the format settings.');
      return;
    }

    this.isSubmitting.set(true);
    this.errorMessage.set(null);
    this.statusMessage.set(null);

    const sent = this.tournamentService.updateTournament({
      tournamentId,
      name: this.tournamentName(),
      swissRoundsTotal: this.swissRounds(),
      topCutSize: this.topCutSize(),
      includeThirdPlaceMatch: this.includeThirdPlaceMatch(),
    });

    if (!sent) {
      this.isSubmitting.set(false);
      return;
    }

    this.statusMessage.set('Saving tournament settings…');
  }

  protected dropPlayer(player: TournamentPlayer): void {
    const tournamentId = this.selectedTournamentId();
    if (tournamentId === null || player.isDropped) {
      return;
    }

    this.isSubmitting.set(true);
    this.errorMessage.set(null);
    this.statusMessage.set(null);
    this.swapEntryId.set(null);
    this.dropEntryId.set(null);

    const sent = this.tournamentService.dropTournamentPlayer(tournamentId, player.entryId);
    if (!sent) {
      this.isSubmitting.set(false);
      return;
    }

    this.statusMessage.set(
      `Dropping ${player.displayName}. If they have an unfinished match, the opponent receives a bye.`
    );
  }

  protected beginSwap(player: TournamentPlayer): void {
    if (player.isDropped) {
      return;
    }
    this.swapEntryId.set(player.entryId);
    this.dropEntryId.set(null);
    this.swapCandidate.set(null);
    this.errorMessage.set(null);
  }

  protected cancelSwap(): void {
    this.swapEntryId.set(null);
    this.swapCandidate.set(null);
  }

  protected chooseSwapCandidate(candidate: PickerPlayer): void {
    this.swapCandidate.set(candidate);
  }

  protected confirmSwap(player: TournamentPlayer): void {
    const tournamentId = this.selectedTournamentId();
    const replacement = this.swapCandidate();
    if (tournamentId === null || replacement === null) {
      this.errorMessage.set('Pick a registered blader to swap in.');
      return;
    }

    this.isSubmitting.set(true);
    this.errorMessage.set(null);
    this.statusMessage.set(null);

    const sent = this.tournamentService.swapTournamentPlayer({
      tournamentId,
      entryId: player.entryId,
      username: replacement.username,
      displayName: replacement.displayName,
    });

    if (!sent) {
      this.isSubmitting.set(false);
      return;
    }

    this.statusMessage.set(`Swapping ${player.displayName} for ${replacement.displayName}…`);
    this.cancelSwap();
  }

  private applySnapshot(snap: TournamentSnapshot | null): void {
    if (!snap) {
      return;
    }

    const info = snap.tournament;
    this.tournamentName.set(info.name);
    this.swissRounds.set(info.swissRoundsTotal);
    this.topCutSize.set(info.topCutSize);
    this.includeThirdPlaceMatch.set(Boolean(info.includeThirdPlaceMatch));
    this.isSubmitting.set(false);
  }

  private restoreDraft(): void {
    const draft = this.createDraft.value;
    this.tournamentName.set(draft.name);
    this.swissRounds.set(draft.swissRounds);
    this.topCutSize.set(draft.topCutSize);
    this.includeThirdPlaceMatch.set(draft.includeThirdPlaceMatch);
    this.players.set(draft.players);
    this.swapCandidate.set(null);
  }
}
