import { TestBed } from '@angular/core/testing';
import { SocketMessageTypes } from '../generated/socket-message';
import { FakeServer, settle } from '../testing/fake-server';
import { AccessService } from './access.service';

const state = (isOperator: boolean) => ({ isOperator, operatorName: isOperator ? 'Kai' : null, isPinSet: true, canSetPin: false });
const greeting = { type: SocketMessageTypes.accessState, payload: state(false) };

describe('AccessService', () => {
  let server: FakeServer;

  const open = () => {
    TestBed.resetTestingModule();
    server = new FakeServer();
    server.answers.set(SocketMessageTypes.operatorLogin, ({ pin }) => pin === '2468'
      ? { type: SocketMessageTypes.operatorLoggedIn, payload: { token: 'secret', access: state(true) } }
      : { type: SocketMessageTypes.error, payload: { code: 'INVALID_STATE', message: 'Wrong PIN.' } });
    server.answers.set(SocketMessageTypes.operatorResume, ({ token }) => (
      { type: SocketMessageTypes.accessState, payload: state(token === 'secret') }));
    TestBed.configureTestingModule({ providers: [server.provider] });
    return TestBed.inject(AccessService);
  };
  const connect = async () => {
    server.status$.next('connected');
    server.push(greeting);
    await settle();
  };

  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());

  it('starts everyone as a player and explains a wrong PIN', async () => {
    const access = open();
    await connect();

    expect(access.isOperator()).toBe(false);
    expect(await access.logIn('0000', '')).toEqual({ ok: false, message: 'Wrong PIN.' });
    expect(access.isOperator()).toBe(false);
  });

  it('keeps the operator logged in through a reload and a dropped connection', async () => {
    let access = open();
    await connect();
    await access.logIn('2468', 'Kai');

    access = open();
    expect(access.isOperator()).toBe(true);
    await connect();
    expect(server.requests(SocketMessageTypes.operatorResume)).toHaveLength(1);
    expect(access.isOperator()).toBe(true);
    expect(access.operatorName()).toBe('Kai');

    server.status$.next('disconnected');
    expect(access.isOperator()).toBe(true);
    await connect();
    expect(access.isOperator()).toBe(true);
  });

  it('goes back to the player view when the PIN was changed elsewhere', async () => {
    const access = open();
    await connect();
    await access.logIn('2468', 'Kai');
    server.answers.set(SocketMessageTypes.operatorResume, () => ({ type: SocketMessageTypes.accessState, payload: state(false) }));

    server.push({ type: SocketMessageTypes.accessChanged, payload: { isPinSet: true } });
    await settle();

    expect(access.isOperator()).toBe(false);
    expect(localStorage.length).toBe(0);
  });

  it('forgets the login on this device when logging out, even while offline', async () => {
    const access = open();
    await connect();
    await access.logIn('2468', 'Kai');
    server.status$.next('disconnected');

    await access.logOut();

    expect(access.isOperator()).toBe(false);
    expect(open().isOperator()).toBe(false);
  });
});
