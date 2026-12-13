// node --test scripts/discord/broadcast-worker/test/timers.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { TIMERS, dispatchesFor } from '../src/timers.js';

const toml = readFileSync(new URL('../wrangler.toml', import.meta.url), 'utf8');
const crons = JSON.parse(toml.match(/^crons\s*=\s*(\[.*\])\s*$/m)[1]);

test('every cron in wrangler.toml has dispatches and every timer has a cron', () => {
  assert.deepEqual([...crons].sort(), Object.keys(TIMERS).sort());
});

test('the nightly audit is dispatched as a timer run and alerts on failure', () => {
  const [audit] = dispatchesFor('17 8 * * *');
  assert.equal(audit.workflow, 'nightly-audit.yml');
  assert.deepEqual(audit.inputs, { scheduled: 'true' });
  assert.equal(audit.alert, true);
});

test('forum sync every 20 minutes; unknown crons dispatch nothing', () => {
  assert.deepEqual(dispatchesFor('*/20 * * * *').map((d) => d.workflow), ['discord-sync.yml']);
  assert.deepEqual(dispatchesFor('0 0 * * *'), []);
});

