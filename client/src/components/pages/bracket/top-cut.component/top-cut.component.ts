import { Component, input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { TournamentMatchItem } from '../../../../model/tournament-detail.model';

@Component({
  selector: 'app-top-cut',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './top-cut.component.html',
  styleUrl: './top-cut.component.less'
})
export class TopCutComponent {
  readonly matches = input.required<TournamentMatchItem[]>();
  readonly topCutSize = input<number>(0);
  readonly includeThirdPlaceMatch = input<boolean>(false);
}