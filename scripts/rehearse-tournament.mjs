#!/usr/bin/env node
/**
 * Dress rehearsal for a real event. Starts the actual server against throwaway databases,
 * plays complete tournaments over real WebSockets, and audits SQLite independently.
 * Your real beyblade.db is never touched.
 *
 *   npm run server:build && npm run rehearse            run everything
 *   npm run rehearse -- drops fuzz                      run selected scenarios
 *
 * Requires Node 22.13+ (built-in WebSocket client and node:sqlite).
 */
import { spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { mkdtempSync, rmSync, existsSync } from 'node:fs';
import net from 'node:net';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { DatabaseSync } from 'node:sqlite';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const projectDir = path.join(root, 'server/BeybladeTournamentServer');
const serverDll = path.join(projectDir, 'bin/Debug/net10.0/BeybladeTournamentManager.dll');
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

function check(condition, message) {
  if (!condition) throw new Error(message);
}

/** Small deterministic PRNG so a failing run can be replayed from its seed. */
function rng(seed) {
  let s = seed >>> 0;
  return () => {
    s = (s + 0x6d2b79f5) >>> 0;
    let t = Math.imul(s ^ (s >>> 15), 1 | s);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const freePort = () =>
  new Promise((resolve, reject) => {
    const probe = net.createServer();
    probe.on('error', reject);
    probe.listen(0, '127.0.0.1', () => {
      const { port } = probe.address();
      probe.close(() => resolve(port));
    });
  });

class Server {
  static async start() {
    const server = new Server();
    server.dir = mkdtempSync(path.join(tmpdir(), 'bbtm-rehearsal-'));
    server.db = path.join(server.dir, 'rehearsal.db');
    await server.launch();
    return server;
  }

  async launch() {
    this.port = await freePort();
    this.log = '';
    this.process = spawn('dotnet', [serverDll], {
      cwd: projectDir,
      env: {
        ...process.env,
        Port: String(this.port),
        OpenBrowser: 'false',
        ConnectionStrings__TournamentDb: `Data Source=${this.db}`,
        Logging__LogLevel__Default: 'Warning',
      },
    });
    const capture = (chunk) => { this.log = (this.log + chunk).slice(-20000); };
    this.process.stdout.on('data', capture);
    this.process.stderr.on('data', capture);
    for (let i = 0; i < 150; i++) {
      if (this.process.exitCode !== null) break;
      if (this.log.includes('is running')) return;
      await sleep(100);
    }
    throw new Error(`Server did not start:\n${this.log}`);
  }

  async kill(signal = 'SIGTERM') {
    if (this.process.exitCode !== null || this.process.signalCode !== null) return;
    const exited = new Promise((resolve) => this.process.once('exit', resolve));
    this.process.kill(signal);
    await exited;
  }

  async dispose() {
    await this.kill('SIGKILL');
    rmSync(this.dir, { recursive: true, force: true });
  }
}

class Client {
  /** Logged in as the operator. The first one sets the PIN, as on the host computer. */
  static async open(server) {
    const client = await Client.watch(server);
    if (server.token) {
      const access = await client.ok('operator-resume', { token: server.token });
      check(access.isOperator, 'The operator was not logged back in');
    } else {
      server.token = (await client.ok('set-operator-pin', { pin: '2468', name: 'Rehearsal' })).token;
    }
    return client;
  }

  /** A player's phone or the big screen: no PIN. */
  static async watch(server) {
    const client = new Client();
    client.pending = new Map();
    client.unsolicited = [];
    client.latest = new Map();
    client.closed = false;
    client.ws = new WebSocket(`ws://127.0.0.1:${server.port}/ws`);
    client.ws.onmessage = ({ data }) => {
      const message = JSON.parse(data);
      const snapshot = message.payload?.tournament;
      if (snapshot?.matches) client.latest.set(snapshot.tournament.id, snapshot);
      const waiter = client.pending.get(message.requestId);
      if (waiter) {
        client.pending.delete(message.requestId);
        waiter(message);
      } else {
        client.unsolicited.push(message);
      }
    };
    client.ws.onclose = () => { client.closed = true; };
    await new Promise((resolve, reject) => {
      client.ws.onopen = resolve;
      client.ws.onerror = () => reject(new Error('WebSocket failed to open'));
    });
    return client;
  }

  raw(type, payload, timeoutMs = 10000) {
    const requestId = crypto.randomUUID();
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pending.delete(requestId);
        reject(new Error(`No reply to ${type} within ${timeoutMs}ms`));
      }, timeoutMs);
      this.pending.set(requestId, (message) => { clearTimeout(timer); resolve(message); });
      this.ws.send(JSON.stringify({ type, requestId, payload }));
    });
  }

  async ok(type, payload, timeoutMs) {
    const reply = await this.raw(type, payload, timeoutMs);
    if (reply.type === 'error') throw new Error(`${type} rejected: ${reply.payload.code} ${reply.payload.message}`);
    return reply.payload;
  }

  async fails(type, payload, code) {
    const reply = await this.raw(type, payload);
    check(reply.type === 'error', `${type} should have been rejected but got ${reply.type}`);
    if (code) check(reply.payload.code === code, `${type}: expected ${code}, got ${reply.payload.code}`);
    check(reply.payload.code !== 'INTERNAL_ERROR', `${type} caused an internal server error`);
    return reply.payload.message;
  }

  async start(count, swissRoundsTotal, topCutSize, includeThirdPlaceMatch = true, prefix = 'blader', stadiumCount = 2) {
    const created = await this.ok('start-tournament', {
      name: `Rehearsal ${count}p`, swissRoundsTotal, topCutSize, includeThirdPlaceMatch, stadiumCount,
      players: Array.from({ length: count }, (_, i) => ({ username: `${prefix}${i + 1}`, displayName: `${prefix} ${i + 1}` })),
    });
    return this.state(created.tournamentId);
  }

  async state(tournamentId) {
    return (await this.ok('get-tournament', { tournamentId, includeMatches: true, includeStandings: true })).tournament;
  }

  async record(match, a, b, extra = {}) {
    return (await this.ok('record-match-result', {
      tournamentId: match.tournamentId, matchId: match.id, player1Points: a, player2Points: b, ...finishes(a, b), ...extra,
    })).tournament;
  }

  async drop(snapshot, entryId) {
    return (await this.ok('drop-tournament-player', { tournamentId: snapshot.tournament.id, entryId })).tournament;
  }

  async changes(tournamentId) {
    return (await this.ok('get-tournament-changes', { tournamentId })).changes;
  }

  /** Takes back the newest change. Returns null if there is nothing left to undo. */
  async undo(tournamentId) {
    const newest = (await this.changes(tournamentId)).find((change) => change.canUndo);
    if (!newest) return null;
    return (await this.ok('undo-tournament-change', { tournamentId, changeId: newest.id })).tournament;
  }

  close() { this.ws.close(); }
}

/** Splits a score into 3/2/1-point finishes the way the operator buttons would. */
function finishes(a, b) {
  const split = (n) => [Math.floor(n / 3), n % 3 === 2 ? 1 : 0, n % 3 === 1 ? 1 : 0];
  const [a3, a2, a1] = split(a);
  const [b3, b2, b1] = split(b);
  return {
    player1ThreePointFinishes: a3, player1TwoPointFinishes: a2, player1OnePointFinishes: a1,
    player2ThreePointFinishes: b3, player2TwoPointFinishes: b2, player2OnePointFinishes: b1,
  };
}

const open = (snap) => snap.matches.filter((m) => !m.isCompleted && m.player2);
const inRound = (snap, stage, round) => snap.matches.filter((m) => m.stage === stage && m.roundNumber === round);
const randomScore = (random) => {
  const loser = Math.floor(random() * 4);
  return random() < 0.5 ? [4, loser] : [loser, 4];
};

/** The one property that matters most: there is always something the operator can do next. */
function assertNotStalled(snap, context) {
  const done = snap.tournament.status === 'Completed';
  check(done || open(snap).length > 0,
    `STALLED (${context}): status ${snap.tournament.status} round ${snap.tournament.currentRound} with no playable match`);
  // The stadium board must always send someone to a stadium, and never two matches to the same one.
  const stadiums = open(snap).map((m) => m.stadium).filter((stadium) => stadium !== null);
  check(done || stadiums.length > 0, `Nobody was called to a stadium (${context})`);
  check(new Set(stadiums).size === stadiums.length && stadiums.every((n) => n >= 1 && n <= snap.tournament.stadiumCount),
    `Stadiums are double-booked (${context}): ${stadiums}`);
}

async function playUntil(client, snap, random, stop = () => false) {
  for (let guard = 0; guard < 600; guard++) {
    assertNotStalled(snap, `after ${guard} results`);
    if (snap.tournament.status === 'Completed' || stop(snap)) return snap;
    const choices = open(snap);
    const match = choices[Math.floor(random() * choices.length)];
    snap = await client.record(match, ...randomScore(random));
  }
  throw new Error('Tournament never finished');
}

/** Recomputes every statistic from the match rows and compares it with what was stored. */
function auditDatabase(file) {
  const db = new DatabaseSync(file, { readOnly: true });
  try {
    check(db.prepare('PRAGMA integrity_check').get().integrity_check === 'ok', 'SQLite integrity_check failed');
    check(db.prepare('PRAGMA foreign_key_check').all().length === 0, 'Foreign key violations');
    const zero = () => ({ wins: 0, losses: 0, byes: 0, points_given: 0, points_received: 0, three_point_finishes: 0, two_point_finishes: 0, one_point_finishes: 0 });
    const expected = new Map();
    const entries = db.prepare('SELECT * FROM tournament_entries').all();
    for (const entry of entries) expected.set(entry.id, zero());
    for (const m of db.prepare('SELECT * FROM matches WHERE is_completed = 1 AND winner_entry_id IS NOT NULL').all()) {
      if (m.player2_entry_id === null) {
        expected.get(m.winner_entry_id).wins++;
        expected.get(m.winner_entry_id).byes++;
        continue;
      }
      for (const [side, other] of [[1, 2], [2, 1]]) {
        const id = m[`player${side}_entry_id`];
        const e = expected.get(id);
        e[m.winner_entry_id === id ? 'wins' : 'losses']++;
        e.points_given += m[`player${side}_points`];
        e.points_received += m[`player${other}_points`];
        for (const kind of ['three', 'two', 'one']) e[`${kind}_point_finishes`] += m[`player${side}_${kind}_point_finishes`];
      }
      const p1Won = m.player1_points > m.player2_points;
      check((m.winner_entry_id === m.player1_entry_id) === p1Won, `Match ${m.id} winner contradicts its score`);
    }
    const lifetime = new Map();
    for (const entry of entries) {
      const e = expected.get(entry.id);
      for (const key of Object.keys(e)) {
        check(entry[key] === e[key], `Entry ${entry.id} ${key}: stored ${entry[key]}, matches say ${e[key]}`);
      }
      const total = lifetime.get(entry.player_id) ?? zero();
      for (const key of Object.keys(e)) total[key] += e[key];
      lifetime.set(entry.player_id, total);
    }
    for (const [playerId, total] of lifetime) {
      const row = db.prepare('SELECT * FROM player_lifetime_stats WHERE player_id = ?').get(playerId);
      for (const key of Object.keys(total)) {
        check(row[key] === total[key], `Player ${playerId} career ${key}: stored ${row[key]}, matches say ${total[key]}`);
      }
    }
  } finally {
    db.close();
  }
}

function championOf(snap) {
  const cut = snap.matches.filter((m) => m.stage === 'TopCut');
  const last = Math.max(...cut.map((m) => m.roundNumber));
  const finals = cut.filter((m) => m.roundNumber === last);
  check(finals.length === 1, `Expected one final, found ${finals.length}`);
  return finals[0].winnerEntryId;
}

function rematches(snap) {
  const seen = new Set();
  let count = 0;
  for (const m of snap.matches.filter((x) => x.stage === 'Swiss' && x.player2)) {
    const key = [m.player1.entryId, m.player2.entryId].sort((a, b) => a - b).join('-');
    if (seen.has(key)) count++;
    seen.add(key);
  }
  return count;
}

const toTopCut = (client, snap, random) => playUntil(client, snap, random, (s) => s.tournament.status === 'TopCut');

async function fuzz(server, firstSeed, lastSeed) {
  const client = await Client.open(server);
  const deadline = Date.now() + 180_000;
  let runs = 0;
  for (let seed = firstSeed; seed <= lastSeed && Date.now() < deadline; seed++, runs++) {
    const random = rng(seed * 7919);
    const count = 3 + Math.floor(random() * 16);
    const swiss = Math.floor(random() * 5);
    const cut = swiss === 0 ? count : random() < 0.2 ? 0 : 2 + Math.floor(random() * (count - 1));
    let snap = await client.start(count, swiss, cut, random() < 0.5);
    try {
      for (let step = 0; snap.tournament.status !== 'Completed'; step++) {
        check(step < 500, 'never finished');
        assertNotStalled(snap, `step ${step}`);
        const active = snap.players.filter((p) => !p.isDropped);
        const roll = random();
        if (roll < 0.02) {
          for (let i = 0; i < 1 + Math.floor(random() * 6); i++) snap = (await client.undo(snap.tournament.id)) ?? snap;
        } else if (roll < 0.06 && active.length > 1) {
          snap = await client.drop(snap, active[Math.floor(random() * active.length)].entryId);
        } else if (roll < 0.15) {
          const done = snap.matches.filter((m) => m.isCompleted && m.player2);
          if (done.length === 0) continue;
          const m = done[Math.floor(random() * done.length)];
          const [a, b] = randomScore(random);
          const reply = await client.raw('record-match-result', { tournamentId: snap.tournament.id, matchId: m.id, player1Points: a, player2Points: b });
          check(reply.type !== 'error' || reply.payload.code === 'INVALID_STATE', `Unexpected ${reply.payload.code}: ${reply.payload.message}`);
          snap = await client.state(snap.tournament.id);
        } else {
          const choices = open(snap);
          snap = await client.record(choices[Math.floor(random() * choices.length)], ...randomScore(random));
        }
      }
    } catch (error) {
      throw new Error(`seed ${seed} (${count}p, ${swiss} swiss, cut ${cut}): ${error.message}`);
    }
  }
  auditDatabase(server.db);
  check(runs === lastSeed - firstSeed + 1, `Too slow: only ${runs} tournaments in 3 minutes`);
  return `${runs} random tournaments`;
}

const scenarios = {
  async 'tomorrow: 12 players, 3 swiss, top 8, with spectators'(server) {
    const operator = await Client.open(server);
    const viewers = await Promise.all([1, 2, 3].map(() => Client.watch(server)));
    const runs = 25;
    for (let run = 1; run <= runs; run++) {
      const random = rng(run);
      let snap = await operator.start(12, 3, 8, run % 2 === 0);
      check(inRound(snap, 'Swiss', 1).length === 6, 'Round 1 should have 6 matches');
      snap = await toTopCut(operator, snap, random);
      for (const round of [1, 2, 3]) check(inRound(snap, 'Swiss', round).length === 6, `Swiss round ${round} should have 6 matches`);
      check(rematches(snap) === 0, `Run ${run}: Swiss produced ${rematches(snap)} avoidable rematch(es)`);
      const cut = inRound(snap, 'TopCut', 1);
      check(cut.length === 4 && cut.every((m) => m.player2), 'Top 8 should open with 4 full matches');
      const top8 = snap.standings.slice(0, 8).map((s) => s.player.entryId);
      const pairs = cut.map((m) => [top8.indexOf(m.player1.entryId) + 1, top8.indexOf(m.player2.entryId) + 1].join('v'));
      check(pairs.join() === '1v8,4v5,2v7,3v6', `Wrong top-cut seeding: ${pairs}`);
      snap = await playUntil(operator, snap, random);
      check(inRound(snap, 'TopCut', 2).length === 2 && inRound(snap, 'TopCut', 3).length === 1, 'Bad bracket shape');
      check(snap.matches.filter((m) => m.stage === 'ThirdPlace').length === (run % 2 === 0 ? 1 : 0), 'Bad 3rd-place match count');
      const champion = championOf(snap);
      const alive = snap.players.filter((p) => !p.isEliminated);
      check(alive.length === 1 && alive[0].entryId === champion, 'Champion is not the only surviving player');
      const past = await operator.ok('get-past-tournaments', { limit: 1, offset: 0 });
      check(past.tournaments[0].championName === alive[0].displayName, 'History shows the wrong champion');
      await sleep(20);
      for (const viewer of viewers) {
        check(JSON.stringify(viewer.latest.get(snap.tournament.id)) === JSON.stringify(snap), 'A spectator screen fell out of sync');
      }
    }
    auditDatabase(server.db);
    return `${runs} full tournaments`;
  },

  async 'corrections: fix a mis-entered result after the next round appears'(server) {
    const client = await Client.open(server);
    const random = rng(99);
    let snap = await client.start(12, 3, 8, true);
    snap = await toTopCut(client, snap, random);

    // Last Swiss result was wrong, but the top cut has already been generated.
    const lastSwiss = inRound(snap, 'Swiss', 3).at(-1);
    snap = await client.record(lastSwiss, lastSwiss.player1Points > lastSwiss.player2Points ? 0 : 4, lastSwiss.player1Points > lastSwiss.player2Points ? 4 : 0);
    auditDatabase(server.db);
    const top8 = snap.standings.slice(0, 8).map((s) => s.player.entryId).sort().join();
    const seeded = inRound(snap, 'TopCut', 1).flatMap((m) => [m.player1.entryId, m.player2.entryId]).sort().join();
    check(top8 === seeded, 'Top cut was not re-seeded after correcting the last Swiss result');
    check(snap.players.filter((p) => !p.isEliminated).length === 8, 'Exactly 8 players should be alive in the top cut');

    // Quarterfinal entered backwards; semifinals exist but nobody has played yet.
    for (const m of inRound(snap, 'TopCut', 1)) snap = await client.record(m, 4, 1);
    const qf = inRound(snap, 'TopCut', 1)[0];
    snap = await client.record(qf, 1, 4);
    check(inRound(snap, 'TopCut', 2).some((m) => m.player1.entryId === qf.player2.entryId), 'Corrected winner did not reach the semifinal');
    check(inRound(snap, 'TopCut', 2).length === 2, 'Semifinals were not rebuilt cleanly');
    auditDatabase(server.db);

    // Once a semifinal is played the winner is locked, but a score typo is still fixable.
    snap = await client.record(inRound(snap, 'TopCut', 2)[0], 4, 2);
    await client.fails('record-match-result', { tournamentId: snap.tournament.id, matchId: qf.id, player1Points: 4, player2Points: 1 }, 'INVALID_STATE');
    snap = await client.record(qf, 2, 4);
    check(inRound(snap, 'TopCut', 2)[0].isCompleted, 'A score-only correction must not disturb the semifinal');
    auditDatabase(server.db);

    // Crown a champion, then discover the final was entered backwards.
    snap = await playUntil(client, snap, random);
    const final = inRound(snap, 'TopCut', 3)[0];
    const other = final.winnerEntryId === final.player1.entryId ? final.player2.entryId : final.player1.entryId;
    snap = await client.record(final, final.player2Points, final.player1Points);
    check(championOf(snap) === other, 'Correcting the final did not change the champion');
    auditDatabase(server.db);
  },

  async 'drops: players leave at the worst moments'(server) {
    const client = await Client.open(server);
    // 12 -> 11 mid-round, odd field needs byes.
    let snap = await client.start(12, 3, 8);
    snap = await client.drop(snap, open(snap)[0].player1.entryId);
    snap = await playUntil(client, snap, rng(1));
    // Everyone but a handful leaves; top cut shrinks.
    snap = await client.start(12, 3, 8);
    for (let i = 0; i < 6; i++) snap = await client.drop(snap, snap.players.filter((p) => !p.isDropped)[0].entryId);
    snap = await playUntil(client, snap, rng(2));
    // Quarterfinal player leaves before playing, and a winner leaves before the semifinal.
    snap = await toTopCut(client, await client.start(12, 3, 8), rng(3));
    snap = await client.drop(snap, inRound(snap, 'TopCut', 1)[0].player1.entryId);
    snap = await client.record(open(snap)[0], 4, 0);
    snap = await client.drop(snap, inRound(snap, 'TopCut', 1).filter((m) => m.isCompleted).at(-1).winnerEntryId);
    snap = await playUntil(client, snap, rng(4));
    auditDatabase(server.db);
    // Both winners feeding one semifinal leave (8 cut) / both feeding one quarterfinal leave (16 cut).
    for (const size of [8, 16]) {
      snap = await client.start(size, 0, size, true);
      const [a, b] = inRound(snap, 'TopCut', 1);
      snap = await client.record(a, 4, 0);
      snap = await client.record(b, 4, 0);
      snap = await client.drop(snap, a.player1.entryId);
      snap = await client.drop(snap, b.player1.entryId);
      assertNotStalled(snap, `double drop, ${size} cut`);
      snap = await playUntil(client, snap, rng(5));
      const lastRound = Math.log2(size);
      check(inRound(snap, 'TopCut', lastRound).length === 1, `${size} cut ended without reaching the final round`);
    }
    // Finalist walks out.
    snap = await toTopCut(client, await client.start(4, 1, 4, true), rng(6));
    snap = await playUntil(client, snap, rng(7), (s) => inRound(s, 'TopCut', 2).length === 1);
    snap = await client.drop(snap, inRound(snap, 'TopCut', 2)[0].player1.entryId);
    snap = await playUntil(client, snap, rng(8));
    // Two-player Swiss where one leaves must end, not error.
    snap = await client.start(2, 3, 2, false);
    snap = await client.drop(snap, snap.players[0].entryId);
    assertNotStalled(snap, 'two-player drop');
    auditDatabase(server.db);
  },

  'fuzz 1: random formats, results, corrections, drops and undos': (server) => fuzz(server, 1, 50),
  'fuzz 2: random formats, results, corrections, drops and undos': (server) => fuzz(server, 51, 100),
  'fuzz 3: random formats, results, corrections, drops and undos': (server) => fuzz(server, 101, 150),

  async 'undo: a whole event is taken back step by step, then played again'(server) {
    const client = await Client.open(server);
    const watcher = await Client.watch(server);
    const random = rng(4242);
    let snap = await client.start(12, 3, 8, true);
    const history = [];
    while (snap.tournament.status !== 'Completed') {
      history.push(JSON.stringify(snap));
      snap = history.length === 5
        ? await client.drop(snap, open(snap)[0].player1.entryId)
        : await client.record(open(snap)[0], ...randomScore(random));
    }
    const steps = history.length;
    while (history.length > 0) {
      snap = await client.undo(snap.tournament.id);
      check(JSON.stringify(snap) === history.pop(), `Undo did not restore step ${history.length}`);
      if (history.length % 6 === 0) auditDatabase(server.db);
    }
    check((await client.undo(snap.tournament.id)) === null, 'The start of an event cannot be undone');
    await sleep(50);
    check(JSON.stringify(watcher.latest.get(snap.tournament.id)) === JSON.stringify(snap), 'A spectator missed an undo');
    await playUntil(client, snap, random);
    auditDatabase(server.db);
    return `${steps} changes`;
  },

  async 'backups: restore an earlier round and carry on, even after a restart'(server) {
    let client = await Client.open(server);
    const watcher = await Client.watch(server);
    const random = rng(31);
    let snap = await client.start(12, 3, 8, true);
    const id = snap.tournament.id;
    snap = await playUntil(client, snap, random, (s) => s.tournament.currentRound === 3);
    const roundThree = JSON.stringify(snap);
    await playUntil(client, snap, random);
    const { backups } = await client.ok('get-backups', {});
    check(backups.length === 7, `Expected a backup per round and one at the end, found ${backups.length}`);
    const backup = backups.find((item) => item.label.endsWith('Swiss round 3'));

    await client.ok('restore-backup', { fileName: backup.fileName });
    check(JSON.stringify(await client.state(id)) === roundThree, 'The restored event is not the one that was backed up');
    await sleep(50);
    check(watcher.unsolicited.some((message) => message.type === 'data-restored'), 'Other screens were not told to reload');
    await server.kill('SIGKILL');
    await server.launch();
    client = await Client.open(server);
    check(JSON.stringify(await client.state(id)) === roundThree, 'The restored event did not survive a restart');
    await playUntil(client, await client.state(id), random);
    auditDatabase(server.db);

    const url = `http://127.0.0.1:${server.port}/api/backups/${encodeURIComponent(backup.fileName)}`;
    check((await fetch(url)).status === 401, 'Backups hold phone numbers and must not be public');
    const file = await fetch(url, { headers: { 'X-Operator-Token': server.token } });
    check(Buffer.from(await file.arrayBuffer()).subarray(0, 15).toString() === 'SQLite format 3', 'The download is not a database');
  },

  async 'players: can watch everything and change nothing'(server) {
    const operator = await Client.open(server);
    const player = await Client.watch(server);
    const snap = await operator.start(12, 3, 8);
    const [m] = open(snap);
    const { players } = await operator.ok('get-players', { limit: 1 });
    const { id: playerId } = players[0].player;
    await operator.ok('update-player', { playerId, displayName: 'Kai', contactInfo: '555-0100' });
    const tournamentId = snap.tournament.id;
    const attempts = {
      'record-match-result': { tournamentId, matchId: m.id, player1Points: 4, player2Points: 0 },
      'drop-tournament-player': { tournamentId, entryId: m.player1.entryId },
      'start-tournament': { name: 'Mine', swissRoundsTotal: 0, topCutSize: 2, players: [{ username: 'aa', displayName: 'A' }, { username: 'bb', displayName: 'B' }] },
      'update-player': { playerId, displayName: 'Hacked' },
      'get-tournament-changes': { tournamentId },
      'get-backups': {},
    };
    for (const [type, payload] of Object.entries(attempts)) await player.fails(type, payload, 'OPERATOR_ONLY');
    await player.ok('get-players', { limit: 100 });
    await player.ok('get-blader-profile', { playerId });
    const upload = await fetch(`http://127.0.0.1:${server.port}/api/uploads/profile-picture`, { method: 'POST' });
    check(upload.status === 401, 'Photos can be uploaded without the PIN');

    // Another website that is open on the host computer must not be able to set the PIN.
    const accept = (origin) => new Promise((resolve) => {
      const socket = net.connect(server.port, '127.0.0.1');
      let received = '';
      socket.on('data', (data) => {
        received += data.toString('latin1');
        const found = /"canSetPin":(true|false)/.exec(received);
        if (found) { socket.destroy(); resolve(found[1] === 'true'); }
      });
      socket.write(`GET /ws HTTP/1.1\r\nHost: 127.0.0.1\r\nOrigin: ${origin}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: ${randomBytes(16).toString('base64')}\r\nSec-WebSocket-Version: 13\r\n\r\n`);
    });
    check(await accept(`http://localhost:${server.port}`), 'The host computer cannot set the PIN');
    check(!(await accept('https://example.com')), 'Another website could set the PIN');

    for (let i = 0; i < 5; i++) await player.fails('operator-login', { pin: '1111' }, 'INVALID_STATE');
    check((await player.fails('operator-login', { pin: '2468' })).includes('Too many'), 'PIN guessing is not slowed down');
    check(JSON.stringify(await player.state(tournamentId)) === JSON.stringify(await operator.state(tournamentId)), 'A player changed something');
    check(!player.unsolicited.concat([...player.latest.values()]).some((x) => JSON.stringify(x).includes('555-0100')), 'A phone number leaked');
  },

  async 'large messages: long combo lists and big rosters'(server) {
    const client = await Client.open(server);
    const snap = await client.start(80, 3, 8, true, 'a-rather-long-blader-name-');
    const match = open(snap)[0];
    const text = 'ウィザードロッド 1-60 Hexa\n'.repeat(80).trim();
    const saved = await client.ok('update-match-beyblades', { tournamentId: snap.tournament.id, matchId: match.id, entryId: match.player1.entryId, beyblades: text });
    check(saved.tournament.matches.find((m) => m.id === match.id).player1Beyblades === text, 'Combo text was corrupted');
  },

  async 'bad input: rejected cleanly without breaking the connection'(server) {
    const client = await Client.open(server);
    const snap = await client.start(12, 3, 8);
    const m = open(snap)[0];
    const base = { tournamentId: snap.tournament.id, matchId: m.id };
    await client.fails('record-match-result', { ...base, player1Points: 3, player2Points: 3 }, 'VALIDATION_ERROR');
    await client.fails('record-match-result', { ...base, player1Points: -1, player2Points: 3 }, 'VALIDATION_ERROR');
    await client.fails('record-match-result', { ...base, player1Points: 4, player2Points: 0, player1ThreePointFinishes: 1 }, 'VALIDATION_ERROR');
    await client.fails('record-match-result', { ...base, matchId: 999999, player1Points: 4, player2Points: 0 }, 'NOT_FOUND');
    await client.fails('record-match-result', { ...base, player1Points: 'four', player2Points: 0 });
    await client.fails('get-tournament', { tournamentId: 424242 }, 'NOT_FOUND');
    await client.fails('generate-next-round', { tournamentId: snap.tournament.id }, 'INVALID_STATE');
    await client.fails('drop-tournament-player', { tournamentId: snap.tournament.id, entryId: 424242 }, 'NOT_FOUND');
    await client.fails('start-tournament', { name: '', swissRoundsTotal: 3, topCutSize: 8, players: [] });
    await client.fails('start-tournament', null);
    await client.fails('no-such-message', {}, 'UNSUPPORTED_MESSAGE_TYPE');
    for (const junk of ['{oops', '[]', 'null', '42', '{}', '']) client.ws.send(junk);
    client.ws.send(new Uint8Array([1, 2, 3]));
    await sleep(200);
    const after = await client.state(snap.tournament.id);
    check(JSON.stringify(after) === JSON.stringify(snap), 'Rejected input changed the tournament');
    auditDatabase(server.db);
  },

  async 'two operators: simultaneous results, every screen converges'(server) {
    const clients = [await Client.open(server)];
    while (clients.length < 6) clients.push(await Client.open(server));
    for (let run = 1; run <= 8; run++) {
      const random = rng(run + 500);
      let snap = await clients[0].start(12, 3, 8, true);
      const id = snap.tournament.id;
      while (snap.tournament.status !== 'Completed') {
        assertNotStalled(snap, 'concurrent play');
        // Every open match is submitted at once, and the first one twice by different operators.
        const matches = open(snap);
        const jobs = matches.map((m, i) => clients[i % clients.length].record(m, ...randomScore(random)));
        jobs.push(clients[5].raw('record-match-result', { tournamentId: id, matchId: matches[0].id, player1Points: 4, player2Points: 2 }));
        await Promise.all(jobs);
        await sleep(30);
        snap = await clients[0].state(id);
        const truth = JSON.stringify(snap);
        clients.forEach((c, i) => check(JSON.stringify(c.latest.get(id)) === truth, `Screen ${i + 1} is showing stale data in run ${run}`));
      }
    }
    auditDatabase(server.db);
  },

  async 'frozen screen: one asleep device cannot block the operator'(server) {
    const operator = await Client.open(server);
    const frozen = net.connect({ port: server.port, host: '127.0.0.1' });
    frozen.on('error', () => {});
    await new Promise((resolve) => frozen.once('connect', resolve));
    frozen.write(`GET /ws HTTP/1.1\r\nHost: 127.0.0.1:${server.port}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: ${randomBytes(16).toString('base64')}\r\nSec-WebSocket-Version: 13\r\n\r\n`);
    await new Promise((resolve) => frozen.once('data', resolve));
    frozen.pause();
    const snap = await operator.start(64, 5, 8);
    const [m] = open(snap);
    let slowest = 0;
    for (let i = 0; i < 400; i++) {
      const began = performance.now();
      await operator.ok('update-match-beyblades', { tournamentId: snap.tournament.id, matchId: m.id, entryId: m.player1.entryId, beyblades: `combo ${i}` }, 12000);
      slowest = Math.max(slowest, performance.now() - began);
    }
    frozen.destroy();
    check(slowest < 6000, `Operator waited ${Math.round(slowest)}ms because of a frozen device`);
    return `slowest save ${Math.round(slowest)}ms`;
  },

  async 'crash recovery: server killed mid-tournament resumes exactly'(server) {
    let client = await Client.open(server);
    const random = rng(77);
    let snap = await client.start(12, 3, 8, true);
    for (let crash = 0; snap.tournament.status !== 'Completed'; crash++) {
      let budget = 5;
      snap = await playUntil(client, snap, random, () => budget-- <= 0);
      await server.kill('SIGKILL');
      auditDatabase(server.db);
      await server.launch();
      client = await Client.open(server);
      const resumed = await client.state(snap.tournament.id);
      check(JSON.stringify(resumed) === JSON.stringify(snap), 'State changed across a crash');
      snap = resumed;
      check(crash < 20, 'never finished');
    }
    auditDatabase(server.db);
  },
};

if (!existsSync(serverDll)) {
  console.error('Build the server first: npm run server:build');
  process.exit(2);
}

const filters = process.argv.slice(2).map((f) => f.toLowerCase());
const queue = Object.entries(scenarios).filter(([name]) => filters.length === 0 || filters.some((f) => name.includes(f)));
let failures = 0;

async function worker() {
  for (let job = queue.shift(); job; job = queue.shift()) {
    const [name, run] = job;
    const began = Date.now();
    let server;
    try {
      server = await Server.start();
      const detail = await run(server);
      const internal = server.log.match(/Error handling WebSocket message/);
      check(!internal, `Server logged an internal error:\n${server.log.slice(-1500)}`);
      console.log(`PASS  ${name}${detail ? ` — ${detail}` : ''} (${((Date.now() - began) / 1000).toFixed(1)}s)`);
    } catch (error) {
      failures++;
      console.log(`FAIL  ${name}\n      ${error.message}`);
    } finally {
      await server?.dispose();
    }
  }
}

await Promise.all(Array.from({ length: 5 }, worker));
console.log(failures ? `\n${failures} scenario(s) failed` : '\nAll scenarios passed');
process.exit(failures ? 1 : 0);
