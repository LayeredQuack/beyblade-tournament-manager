#!/usr/bin/env node
import { readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';

const versionPath = resolve(process.cwd(), 'Version.txt');
const current = readFileSync(versionPath, 'utf8').trim();
const match = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/.exec(current);
if (!match) {
  throw new Error(`Version.txt must contain a semantic version (major.minor.patch); found: ${current}`);
}

const major = Number(match[1]);
const minor = Number(match[2]);
const patch = Number(match[3]) + 1;
const next = `${major}.${minor}.${patch}`;
writeFileSync(versionPath, `${next}\n`, 'utf8');
console.log(next);
