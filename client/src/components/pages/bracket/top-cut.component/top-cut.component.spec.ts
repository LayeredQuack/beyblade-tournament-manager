import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TopCutComponent } from './top-cut.component';
import type { BracketMatch } from './bracket.util';

describe('TopCutComponent', () => {
  let component: TopCutComponent;
  let fixture: ComponentFixture<TopCutComponent>;

  const createMatch = (): BracketMatch => ({
    id: 'r0-m0',
    backendMatchId: 42,
    locked: false,
    slotA: { player: { entryId: 1 }, score: null },
    slotB: { player: { entryId: 2 }, score: null },
  } as unknown as BracketMatch);

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TopCutComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(TopCutComponent);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('requires both match scores before allowing advancement', () => {
    const match = createMatch();
    component.draftScores.set({ [match.id]: { a: '', b: '3' } });

    expect(component.canConfirm(match)).toBe(false);
  });

  it('requires an explicit winner selection when the entered scores are tied', () => {
    const match = createMatch();
    component.draftScores.set({ [match.id]: { a: '3', b: '3' } });

    expect(component.needsTieBreak(match)).toBe(true);
    expect(component.canConfirm(match)).toBe(false);

    component.onTieWinnerChange(match, 'B');

    expect(component.selectedSideByMatch()[match.id]).toBe('B');
    expect(component.canConfirm(match)).toBe(true);
  });

  it('allows advancement when entered scores identify a winner', () => {
    const match = createMatch();
    component.draftScores.set({ [match.id]: { a: '4', b: '2' } });

    expect(component.needsTieBreak(match)).toBe(false);
    expect(component.canConfirm(match)).toBe(true);
  });
});
