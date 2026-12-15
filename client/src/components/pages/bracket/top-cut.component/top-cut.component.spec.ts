import { ComponentFixture, TestBed } from "@angular/core/testing";
import { TopCutComponent } from "./top-cut.component";

describe("TopCutComponent", () => {
  let component: TopCutComponent;
  let fixture: ComponentFixture<TopCutComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TopCutComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(TopCutComponent);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it("should create", () => {
    expect(component).toBeTruthy();
  });
});
