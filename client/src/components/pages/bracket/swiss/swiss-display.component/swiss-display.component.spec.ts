import { ComponentFixture, TestBed } from "@angular/core/testing";
import { SwissDisplayComponent } from "./swiss-display.component";

describe("SwissDisplayComponent", () => {
  let component: SwissDisplayComponent;
  let fixture: ComponentFixture<SwissDisplayComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SwissDisplayComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(SwissDisplayComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('matches', []);
    await fixture.whenStable();
  });

  it("should create", () => {
    expect(component).toBeTruthy();
  });
});
