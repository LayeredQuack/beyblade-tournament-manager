import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { SocketMessageTypes } from '../generated/socket-message';
import { FakeServer, settle } from '../testing/fake-server';
import { App } from './app';
import { routes } from './app.routes';

const access = (isOperator: boolean, more = {}) =>
  ({ isOperator, operatorName: isOperator ? 'Kai' : null, isPinSet: true, canSetPin: false, ...more });

describe('App', () => {
  let server: FakeServer;

  const start = async (url: string, greeting = access(false)) => {
    server = new FakeServer();
    server.answers.set(SocketMessageTypes.operatorResume, () => ({ type: SocketMessageTypes.accessState, payload: access(true) }));
    server.answers.set(SocketMessageTypes.operatorLogout, () => ({ type: SocketMessageTypes.accessState, payload: access(false) }));
    server.answers.set(SocketMessageTypes.operatorLogin, () => (
      { type: SocketMessageTypes.operatorLoggedIn, payload: { token: 't', access: access(true) } }));
    TestBed.configureTestingModule({ providers: [server.provider, provideHttpClient(), provideRouter(routes)] });
    const fixture = TestBed.createComponent(App);
    server.status$.next('connected');
    server.push({ type: SocketMessageTypes.accessState, payload: greeting });
    await TestBed.inject(Router).navigateByUrl(url);
    const page = fixture.nativeElement as HTMLElement;
    const refresh = async () => { await settle(); await fixture.whenStable(); };
    const click = async (name: string) => {
      [...document.querySelectorAll('button')].find((item) => item.textContent!.trim() === name)!.click();
      await refresh();
    };
    await refresh();
    return { fixture, page, refresh, click, url: () => TestBed.inject(Router).url };
  };

  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());

  it('shows players their own page and none of the operator pages', async () => {
    const app = await start('/');
    expect(app.url()).toBe('/play');
    expect(app.page.querySelector('[aria-label=Operator]')).toBeNull();

    for (const path of ['/manage-tournament', '/manage-players', '/changes', '/backups']) {
      await TestBed.inject(Router).navigateByUrl(path);
      expect(app.url()).toBe('/play');
    }
  });

  it('opens the operator pages after the PIN, and closes them on logout', async () => {
    const app = await start('/');
    await app.click('Operator login…');
    const pin = document.querySelector<HTMLInputElement>('#operator-pin')!;
    pin.value = '2468';
    pin.dispatchEvent(new Event('input'));
    await app.click('Log in');

    expect(server.requests(SocketMessageTypes.operatorLogin)[0].payload.pin).toBe('2468');
    expect(app.url()).toBe('/manage-tournament');
    expect(app.page.querySelector('[aria-label=Operator]')!.textContent).toContain('Backups');

    await app.click('Log out');
    expect(app.url()).toBe('/play');
    expect(app.page.querySelector('[aria-label=Operator]')).toBeNull();
  });

  it('offers to set the first PIN only on the server computer', async () => {
    const phone = await start('/', access(false, { isPinSet: false }));
    expect(phone.page.textContent).toContain('no operator PIN yet');
    TestBed.resetTestingModule();

    const host = await start('/', access(false, { isPinSet: false, canSetPin: true }));
    expect(host.page.textContent).toContain('Set the operator PIN');
  });
});
