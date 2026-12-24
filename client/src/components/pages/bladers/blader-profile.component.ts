import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, resource } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  BladerProfileLoadedResponsePayload,
  GetBladerProfileRequestPayload,
  SocketMessageTypes,
} from '../../../generated/socket-message';
import { SocketCommandService } from '../../../services/socket-command.service';
import { TournamentService } from '../../../services/tournament-service';
import { PlayerAvatarComponent } from '../../shared/player-avatar.component';
import { winRate } from './bladers.component';

/** One blader's career: record, rivals, combos and tournaments. */
@Component({
  selector: 'app-blader-profile',
  imports: [DatePipe, RouterLink, PlayerAvatarComponent],
  templateUrl: './blader-profile.component.html',
  styleUrl: './blader-profile.component.less',
})
export class BladerProfileComponent {
  private readonly commands = inject(SocketCommandService);
  private readonly connection = inject(TournamentService).connectionStatus;

  /** From the address of the page. */
  readonly id = input.required<string>();

  protected readonly rate = winRate;
  protected readonly loaded = resource({
    params: () => (this.connection() === 'connected' ? Number(this.id()) : undefined),
    loader: async ({ params: playerId }) => {
      const payload: GetBladerProfileRequestPayload = { playerId };
      const reply = await this.commands.request<BladerProfileLoadedResponsePayload>(
        SocketMessageTypes.getBladerProfile, payload);
      if (!reply.ok) throw new Error(reply.message);
      return reply.payload;
    },
  });
  protected readonly profile = computed(() => (this.loaded.hasValue() ? this.loaded.value() : null));
  protected readonly finishes = computed(() => {
    const totals = this.profile()?.finishes;
    return totals
      ? [
          { label: '3-point finishes', count: totals.threePoint },
          { label: '2-point finishes', count: totals.twoPoint },
          { label: '1-point finishes', count: totals.onePoint },
        ]
      : [];
  });

  protected ordinal(place: number): string {
    const suffix = place % 100 >= 11 && place % 100 <= 13 ? 'th' : ({ 1: 'st', 2: 'nd', 3: 'rd' }[place % 10] ?? 'th');
    return `${place}${suffix}`;
  }
}
