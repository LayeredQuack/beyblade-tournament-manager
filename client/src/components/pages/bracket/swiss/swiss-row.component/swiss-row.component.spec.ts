import { ComponentFixture, TestBed } from "@angular/core/testing";
import { SwissRowComponent } from "./swiss-row.component";

describe("SwissRowComponent", () => {
  let component: SwissRowComponent;
  let fixture: ComponentFixture<SwissRowComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SwissRowComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(SwissRowComponent);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it("should create", () => {
    expect(component).toBeTruthy();
  });
});
