#!/usr/bin/env node
// Credentials arrive on stdin from check-rauthy-recovery.py. The runner owns
// the disposable accounts and deletes both installations even on failure.
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { readFileSync } from 'node:fs';
import { parseArgs } from 'node:util';
import { setTimeout as delay } from 'node:timers/promises';

const { chromium, request } = createRequire(new URL('../../Frontend/package.json', import.meta.url))('@playwright/test');
const { values } = parseArgs({ options: {
  'media-url': { type: 'string' }, 'media-file': { type: 'string' }, 'import-media-file': { type: 'string' },
}});
const { origin, issuer, users, stage, previous, collectTicket } = JSON.parse(readFileSync(0));
for (const url of [origin, issuer]) assert.equal(new URL(url).hostname, 'localhost');
const browser = await chromium.launch();
const actors = {}, state = {};
const playlists = '/api/user/playlists';
const access = '/api/global/access-control';
let step = 'anonymous session';

function expect(response, status) {
  assert.equal(response.status(), status, `${step} returned HTTP ${response.status()} instead of ${status}`);
  return response;
}

async function login(label) {
  const { email, password } = users[label];
  const context = await browser.newContext({ baseURL: origin });
  const page = await context.newPage();
  step = label + ' login';
  expect(await context.request.get('/api/auth/me'), 401);
  await page.goto('/auth/login?returnTo=%2Fapi%2Fauth%2Fme');
  assert.equal(new URL(page.url()).origin, new URL(issuer).origin);
  const username = page.locator('input[name=email]');
  await username.fill(email);
  await username.press('Enter');
  step = label + ' password';
  const field = page.locator('input[name=password]:visible');
  await field.fill(password);
  await field.press('Enter');
  step = label + ' callback';
  await page.waitForURL(origin + '/api/auth/me').catch(error => {
    const url = new URL(page.url());
    console.error('Callback ended on', url.origin === origin ? 'application' : 'provider',
      ['/auth/callback', '/auth/login', '/api/auth/me', '/'].includes(url.pathname) ? url.pathname : 'other path');
    throw error;
  });
  const session = await expect(await context.request.get('/api/auth/me'), 200).json();
  assert(session.authenticated);
  const subject = session.profile.subject;
  assert.match(subject, /^[a-f0-9-]{36}$/);
  if (previous) assert.equal(subject, previous[label].subject);
  state[label] = { subject };
  step = label + ' access control';
  const admin = label === 'alice' || (label === 'bob' && stage !== 'demoted');
  expect(await context.request.get(access + '/catalog'), admin ? 200 : 403);
  const { token } = await expect(await context.request.get('/api/auth/csrf'), 200).json();
  return { context, headers: { 'X-CSRF-TOKEN': token }, expires: Date.parse(session.expiresAt) };
}

async function playlist(label) {
  step = label + ' private playlists';
  const { context: { request: api }, headers } = actors[label];
  const id = previous?.[label].playlist ?? (await expect(await api.post(playlists, {
    headers, data: { name: 'Recovery ' + label },
  }), 201).json()).playlistId;
  assert(id);
  state[label].playlist = id;
  expect(await api.get(playlists + '/' + id), 200);
}

async function isolation(label, other) {
  step = label + ' playlist isolation';
  const { context: { request: api }, headers } = actors[label];
  const id = state[label].playlist;
  const foreign = state[other].playlist;
  const list = await expect(await api.get(playlists), 200).json();
  assert(list.some(p => p.playlistId === id));
  assert(!list.some(p => p.playlistId === foreign));
  expect(await api.get(playlists + '/' + foreign), 404);
  expect(await api.patch(playlists + '/' + foreign, { headers, data: { name: 'unauthorized' } }), 404);
}

try {
  if (stage === 'restart') {
    step = 'ticket invalidation at cutover';
    assert(previous.ticket);
    const stale = await request.newContext({ baseURL: origin, extraHTTPHeaders: { Cookie: 'fs_session=' + previous.ticket } });
    try { expect(await stale.get('/api/auth/me'), 401); }
    finally { await stale.dispose(); }
  }
  for (const label of ['alice', 'bob', 'member']) actors[label] = await login(label);
  const { alice } = actors;
  const api = alice.context.request;
  step = 'directory lookup';
  const results = await expect(await api.get(access + '/directory?type=user&q=bob'), 200).json();
  assert(results.some(user => user.id === state.bob.subject));
  if (stage !== 'demoted') {
    await playlist('alice');
    await playlist('bob');
    await isolation('alice', 'bob');
    await isolation('bob', 'alice');
  }
  if (stage === 'restart') {
    step = 'token refresh';
    const wait = alice.expires - Date.now() - 57000;
    assert(wait < 25000, 'The recovery fixture requires a short-lived test client');
    await delay(Math.max(0, wait));
    const refreshed = await expect(await api.get('/api/auth/me'), 200).json();
    assert(Date.parse(refreshed.expiresAt) > alice.expires);
  }
  if (values['media-url']) {
    assert(values['media-file']);
    const { verifyMedia } = await import('./check-full-media.mjs');
    const media = await verifyMedia(alice, origin, values['media-url'], values['media-file'], values['import-media-file']);
    assert(media.passed);
  }
  if (stage === 'rollback' || stage === 'restore') {
    for (const name of ['alice', 'bob']) {
      const { context, headers } = actors[name];
      expect(await context.request.delete(playlists + '/' + state[name].playlist, { headers }), 204);
    }
  }
  step = 'logout and replay';
  const cookie = (await alice.context.cookies()).find(c => c.name === 'fs_session');
  expect(await api.post('/auth/logout'), 403);
  expect(await api.post('/auth/logout', { headers: alice.headers }), 200);
  expect(await api.get('/api/auth/me'), 401);
  const replay = await request.newContext({ baseURL: origin, extraHTTPHeaders: { Cookie: 'fs_session=' + cookie.value } });
  try { expect(await replay.get('/api/auth/me'), 401); }
  finally { await replay.dispose(); }
  if (stage === 'seed' && collectTicket) {
    // Only the private pipe to the fixture receives this still-valid ticket.
    state.ticket = (await actors.bob.context.cookies()).find(c => c.name === 'fs_session').value;
    expect(await actors.bob.context.request.get('/api/auth/me'), 200);
  }
  console.error('PASS browser', stage);
  console.log(JSON.stringify(state));
} catch (error) {
  // Never print Playwright traces, credential fields or callback URLs.
  console.error(stage, step, error instanceof assert.AssertionError ? error.message : error.name);
  process.exitCode = 1;
} finally {
  await browser.close();
}
