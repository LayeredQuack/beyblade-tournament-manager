import { TestBed } from '@angular/core/testing';
import { BehaviorSubject, Subject } from 'rxjs';
import { vi } from 'vitest';
import { SocketEnvelope, SocketMessageTypes } from '../generated/socket-message';
import { SocketCommandService } from './socket-command.service';
import { ConnectionStatus, WebSocketService } from './web-socket.service';

describe('SocketCommandService', () => {
  let commands: SocketCommandService;
  let messages: Subject<string>;
  let status: BehaviorSubject<ConnectionStatus>;
  let sent: SocketEnvelope<unknown>[];
  let online: boolean;
  const restart = vi.fn();

  const reply = (request: SocketEnvelope<unknown>, type: string, payload: unknown = {}) =>
    messages.next(JSON.stringify({ type, requestId: request.requestId, payload }));

  beforeEach(() => {
    vi.useFakeTimers();
    restart.mockClear();
    messages = new Subject();
    status = new BehaviorSubject<ConnectionStatus>('connected');
    sent = [];
    online = true;
    TestBed.configureTestingModule({
      providers: [{
        provide: WebSocketService,
        useValue: {
          messages$: messages, status$: status, restart,
          sendJson: (envelope: SocketEnvelope<unknown>) => { if (online) sent.push(envelope); return online; },
        },
      }],
    });
    commands = TestBed.inject(SocketCommandService);
  });

  afterEach(() => vi.useRealTimers());

  it('gives every save a different, server-readable request ID', () => {
    void commands.send('a', {});
    void commands.send('b', {});
    const ids = sent.map((envelope) => envelope.requestId);
    expect(ids[0]).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
    expect(ids[1]).not.toBe(ids[0]);
  });

  it('matches replies to the save they belong to, in any order', async () => {
    const first = commands.send('a', {});
    const second = commands.send('b', {});
    reply(sent[1], SocketMessageTypes.error, { code: 'INVALID_STATE', message: 'Too late.' });
    reply(sent[0], SocketMessageTypes.tournamentState);
    expect(await first).toEqual({ ok: true });
    expect(await second).toEqual({ ok: false, message: 'Too late.' });
  });

  it('is not settled by broadcasts or broken messages', async () => {
    let settled = false;
    void commands.send('a', {}).then(() => (settled = true));
    messages.next(JSON.stringify({ type: SocketMessageTypes.tournamentChanged, requestId: null, payload: {} }));
    messages.next('not json');
    messages.next('null');
    await Promise.resolve();
    expect(settled).toBe(false);
  });

  it('reports being offline straight away', async () => {
    online = false;
    expect(await commands.send('a', {})).toEqual({ ok: false, message: expect.stringContaining('Not connected') });
  });

  it('fails every open save when the connection drops', async () => {
    const saves = [commands.send('a', {}), commands.send('b', {})];
    status.next('disconnected');
    for (const result of await Promise.all(saves)) {
      expect(result).toEqual({ ok: false, message: expect.stringContaining('Connection lost') });
    }
  });

  it('reconnects when the server never answers', async () => {
    const save = commands.send('a', {});
    vi.advanceTimersByTime(8000);
    expect(await save).toEqual({ ok: false, message: expect.stringContaining('did not answer') });
    expect(restart).toHaveBeenCalledTimes(1);
  });

  it('does not reconnect after an answer', async () => {
    const save = commands.send('a', {});
    reply(sent[0], SocketMessageTypes.tournamentState);
    await save;
    vi.advanceTimersByTime(20000);
    expect(restart).not.toHaveBeenCalled();
  });
});
