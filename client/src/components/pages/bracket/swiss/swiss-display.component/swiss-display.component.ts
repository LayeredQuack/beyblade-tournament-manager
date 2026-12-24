import { Component, computed, input, output } from '@angular/core';
import { SwissMatchSaveEvent, SwissRowComponent } from '../swiss-row.component/swiss-row.component';
import { TournamentMatch } from '../../../../../generated/socket-message';

export interface SwissRoundGroup {
  roundNumber: number;
  isComplete: boolean;
  finished: number;
  matches: TournamentMatch[];
}

@Component({
  selector: 'app-swiss-display',
  imports: [SwissRowComponent],
  templateUrl: './swiss-display.component.html',
  styleUrl: './swiss-display.component.less'
})
export class SwissDisplayComponent {
  readonly matches = input.required<TournamentMatch[]>();
  readonly swissRoundsTotal = input<number>(0);
  readonly readOnly = input<boolean>(false);

  readonly saveMatch = output<SwissMatchSaveEvent>();
  readonly cancelEdit = output<number>();

  protected readonly roundGroups = computed<SwissRoundGroup[]>(() => {
    const swissMatches = this.matches()
      .filter((m) => m.stage.toLowerCase() === 'swiss')
      .sort((a, b) => a.roundNumber - b.roundNumber || a.bracketSlot - b.bracketSlot);

    const byRound = new Map<number, TournamentMatch[]>();
    for (const match of swissMatches) {
      const list = byRound.get(match.roundNumber) ?? [];
      list.push(match);
      byRound.set(match.roundNumber, list);
    }

    const sortedRounds = Array.from(byRound.keys()).sort((a, b) => a - b);
    const groups: SwissRoundGroup[] = [];

    for (let i = 0; i < sortedRounds.length; i++) {
      const roundNum = sortedRounds[i];
      const roundMatches = byRound.get(roundNum) ?? [];
      const isComplete =
        roundMatches.length > 0 && roundMatches.every((m) => m.isCompleted);

      groups.push({
        roundNumber: roundNum,
        isComplete,
        finished: roundMatches.filter((m) => m.isCompleted).length,
        matches: roundMatches
      });

      const hasNextRoundInData =
        i + 1 < sortedRounds.length && sortedRounds[i + 1] === roundNum + 1;
      const canHaveMoreSwissRounds =
        this.swissRoundsTotal() <= 0 || roundNum + 1 <= this.swissRoundsTotal();

      if (isComplete && !hasNextRoundInData && canHaveMoreSwissRounds) {
        groups.push({
          roundNumber: roundNum + 1,
          isComplete: false,
          finished: 0,
          matches: []
        });
      }
    }

    // Live events put the round being played on top; archives read in order.
    return this.readOnly() ? groups : groups.reverse();
  });
}