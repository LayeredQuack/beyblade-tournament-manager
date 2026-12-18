import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ManagePlayersComponent } from './manage-players.component';

describe('ManagePlayersComponent', () => {
  let component: ManagePlayersComponent;
  let fixture: ComponentFixture<ManagePlayersComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ManagePlayersComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(ManagePlayersComponent);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });
});
