import { DatePipe, DOCUMENT } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  BackupInfo,
  BackupsLoadedResponsePayload,
  RestoreBackupRequestPayload,
  SocketMessageTypes,
} from '../../../generated/socket-message';
import { PageReloadService } from '../../../services/page-reload.service';
import { SocketCommandService } from '../../../services/socket-command.service';

/** Copies of all tournament data, and the way back to them. */
@Component({
  selector: 'app-backups',
  imports: [DatePipe],
  template: `
    <header>
      <div>
        <h1>Backups</h1>
        <p>
          All tournament data is copied at the start of every round and at the end of an event. The newest 60 copies are kept.
          Photos are not included.
        </p>
      </div>
      <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="create()">Back up now</button>
    </header>

    @if (problem()) { <p class="problem" role="alert">{{ problem() }}</p> }
    <p class="note" role="status">{{ message() }}</p>

    <ul>
      @for (backup of loaded()?.backups; track backup.fileName) {
        <li>
          <div class="what">
            <strong>{{ backup.label }}</strong>
            <span>{{ backup.createdAt | date: 'MMM d, HH:mm:ss' }}, {{ size(backup) }}</span>
          </div>
          @if (confirming() === backup.fileName) {
            <div class="sure">
              <p>
                All tournaments and bladers go back to {{ backup.createdAt | date: 'HH:mm:ss' }}. The current data is backed up
                first, and every open screen reloads.
              </p>
              <button type="button" class="btn btn-danger btn-sm" [disabled]="busy()" (click)="restore(backup)">
                {{ busy() ? 'Restoring…' : 'Yes, restore this' }}
              </button>
              <button type="button" class="btn btn-outline-secondary btn-sm" [disabled]="busy()" (click)="confirming.set(null)">Cancel</button>
            </div>
          } @else {
            <button type="button" class="btn btn-outline-secondary btn-sm" [attr.aria-label]="'Download ' + backup.label"
              (click)="download(backup)">Download</button>
            <button type="button" class="btn btn-outline-danger btn-sm" [attr.aria-label]="'Restore ' + backup.label"
              (click)="confirming.set(backup.fileName)">Restore…</button>
          }
        </li>
      } @empty {
        <li>{{ loaded() ? 'No backups yet. The first one is made when a tournament starts.' : 'Loading…' }}</li>
      }
    </ul>
    @if (loaded(); as list) { <p class="folder">Saved on the server computer in {{ list.folder }}</p> }
  `,
  styles: `
    header { display: flex; flex-wrap: wrap; align-items: end; justify-content: space-between; gap: 1rem; margin-bottom: 1rem; }
    header > div { max-width: 44rem; }
    h1 { margin: 0; color: var(--arena-text-bright); font-family: var(--arena-display); font-size: 1.9rem; }
    p { margin: 0; }
    .note:not(:empty) { margin-bottom: 1rem; font-weight: 700; }
    ul { margin: 0; padding: 0; list-style: none; background: var(--arena-surface); border: var(--arena-card-border); box-shadow: var(--arena-card-shadow); }
    li { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem .7rem; padding: .7rem 1.1rem; }
    li + li { border-top: 1px solid var(--arena-border); }
    .what { flex: 1 1 14rem; min-width: 0; line-height: 1.2; }
    .what strong { display: block; color: var(--arena-text-bright); font-size: 1.25rem; overflow-wrap: anywhere; }
    .what span, .folder { color: var(--arena-muted); }
    .sure { flex: 1 1 24rem; }
    .sure p { margin-bottom: .5rem; }
    .sure .btn { margin-right: .5rem; }
    .folder { margin-top: 1rem; overflow-wrap: anywhere; }
    .problem { margin-bottom: 1rem; padding: .6rem 1rem; color: #fff; background: #b3172a; font-weight: 700; }
  `,
})
export class BackupsComponent implements OnInit {
  private readonly commands = inject(SocketCommandService);
  private readonly http = inject(HttpClient);
  private readonly document = inject(DOCUMENT);
  private readonly page = inject(PageReloadService);

  protected readonly loaded = signal<BackupsLoadedResponsePayload | null>(null);
  protected readonly confirming = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly problem = signal('');
  protected readonly message = signal('');

  ngOnInit(): void {
    void this.ask(SocketMessageTypes.getBackups);
  }

  protected async create(): Promise<void> {
    if (await this.ask(SocketMessageTypes.createBackup)) this.message.set('Backup saved.');
  }

  protected async restore(backup: BackupInfo): Promise<void> {
    const payload: RestoreBackupRequestPayload = { fileName: backup.fileName };
    // The other screens are told by the server. This one starts afresh on the restored event.
    if (await this.ask(SocketMessageTypes.restoreBackup, payload)) this.page.open('/bracket');
  }

  protected async download(backup: BackupInfo): Promise<void> {
    this.problem.set('');
    try {
      const file = await firstValueFrom(
        this.http.get(`/api/backups/${encodeURIComponent(backup.fileName)}`, { responseType: 'blob' }));
      const link = this.document.createElement('a');
      link.href = URL.createObjectURL(file);
      link.download = backup.fileName;
      link.click();
      setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
    } catch {
      this.problem.set('The backup could not be downloaded.');
    }
  }

  protected size(backup: BackupInfo): string {
    return backup.sizeBytes < 1_000_000
      ? `${Math.ceil(backup.sizeBytes / 1000)} kB`
      : `${(backup.sizeBytes / 1_000_000).toFixed(1)} MB`;
  }

  private async ask(type: string, payload: object = {}): Promise<boolean> {
    this.busy.set(true);
    this.problem.set('');
    this.message.set('');
    const reply = await this.commands.request<BackupsLoadedResponsePayload>(type, payload);
    this.busy.set(false);
    if (reply.ok) this.loaded.set(reply.payload);
    else this.problem.set(reply.message);
    return reply.ok;
  }
}
