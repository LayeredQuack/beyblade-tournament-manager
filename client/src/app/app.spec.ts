import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { BehaviorSubject, Subject } from 'rxjs';
import { App } from './app';
import { WebSocketService, ConnectionStatus } from '../services/web-socket.service';

describe('App', () => {
  const webSocketStub = {
    status$: new BehaviorSubject<ConnectionStatus>('disconnected'),
    messages$: new Subject<string>(),
    connect: () => undefined,
    send: () => undefined,
    sendJson: () => undefined,
    disconnect: () => undefined,
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideRouter([]),
        { provide: WebSocketService, useValue: webSocketStub },
      ],
    }).compileComponents();
  });

  it('should create the app', () => {
    const fixture = TestBed.createComponent(App);
    expect(fixture.componentInstance).toBeTruthy();
  });

  it('should render the tournament manager shell and settings menu', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.textContent).toContain('Beyblade Tournament Manager');
    expect(compiled.textContent).toContain('THEME:');
    expect(compiled.textContent).toContain('VERSION:');
  });
});
