import { Component, OnInit, OnDestroy } from '@angular/core';
import { WebSocketService } from '../services/web-socket.service';
import { Subscription } from 'rxjs';
import { RouterOutlet } from '@angular/router'
import { TournamentSetupComponent } from '../components/tournament-setup.component';

@Component({
  imports: [TournamentSetupComponent],
  selector: 'app-root',
  styleUrl: './app.less',
  templateUrl: './app.html',
})
export class App implements OnInit, OnDestroy {
  status = 'disconnected';
  messages: string[] = [];
  private subs = new Subscription();

  constructor(private ws: WebSocketService) {}

  ngOnInit(): void {
    this.ws.connect();

    this.subs.add(
      this.ws.status$.subscribe(s => this.status = s)
    );

    this.subs.add(
      this.ws.messages$.subscribe(msg => {
        this.messages.push(msg);
      })
    );
  }

  sendTest(): void {
    this.ws.send('Hello from Angular!');
  }

  ngOnDestroy(): void {
    this.subs.unsubscribe();
  }
}
