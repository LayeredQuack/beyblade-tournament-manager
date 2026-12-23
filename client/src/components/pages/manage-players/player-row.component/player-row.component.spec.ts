import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PlayerRowComponent } from './player-row.component';

describe('PlayerRowComponent', () => {
  let component: PlayerRowComponent;
  let fixture: ComponentFixture<PlayerRowComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PlayerRowComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(PlayerRowComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('item', {
      player: {
        id: 1,
        username: 'blade',
        displayName: 'Blade',
        contactInfo: null,
        profilePictureUrl: null,
        createdAt: '2026-01-01T00:00:00Z',
        isDisabled: false,
      },
      record: {
        tournamentsPlayed: 0,
        tournamentsWon: 0,
        matchWins: 0,
        matchLosses: 0,
        byes: 0,
        pointsGiven: 0,
        pointsReceived: 0,
      },
    });
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });
});
