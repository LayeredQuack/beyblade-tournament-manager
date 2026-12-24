import { TestBed } from '@angular/core/testing';
import { SocketMessageTypes } from '../../../generated/socket-message';
import { FakeServer, settle } from '../../../testing/fake-server';
import { testSnapshot } from '../../../testing/snapshot';
import { ChangeLogComponent } from './change-log.component';

describe('ChangeLogComponent', () => {
  it('undoes the newest change of a finished event only after a second click', async () => {
    const server = new FakeServer();
    const entry = (id: number, canUndo: boolean) => ({
      id, canUndo, createdAt: '2026-01-01T12:00:00Z', operatorName: 'Kai', description: `Change ${id}`, undoneAt: null, undoneBy: null,
    });
    server.answers.set(SocketMessageTypes.getPastTournaments, () => ({
      type: SocketMessageTypes.pastTournamentsLoaded,
      payload: { tournaments: [testSnapshot('Completed', 3, []).tournament], totalCount: 1, limit: 25, offset: 0 },
    }));
    server.answers.set(SocketMessageTypes.getTournamentChanges, () => ({
      type: SocketMessageTypes.tournamentChangesLoaded,
      payload: { tournamentId: 7, changes: [entry(2, true), entry(1, false)] },
    }));
    server.answers.set(SocketMessageTypes.undoTournamentChange, () => ({
      type: SocketMessageTypes.error, payload: { code: 'INVALID_STATE', message: 'Something has changed since.' },
    }));
    server.status$.next('connected');
    TestBed.configureTestingModule({ providers: [server.provider] });
    const fixture = TestBed.createComponent(ChangeLogComponent);
    const page = fixture.nativeElement as HTMLElement;
    const refresh = async () => { await settle(); await fixture.whenStable(); };
    const button = (name: string) => [...page.querySelectorAll('button')].filter((item) => item.textContent!.trim() === name);
    await refresh();
    await refresh();

    expect(button('Undo')).toHaveLength(1);
    button('Undo')[0].click();
    await refresh();
    expect(server.requests(SocketMessageTypes.undoTournamentChange)).toHaveLength(0);

    button('Yes, undo this')[0].click();
    await refresh();
    expect(server.requests(SocketMessageTypes.undoTournamentChange)[0].payload).toEqual({ tournamentId: 7, changeId: 2 });
    expect(page.querySelector('[role=alert]')?.textContent).toContain('Something has changed since.');
  });
});
