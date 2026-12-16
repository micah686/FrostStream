// The runner sends fixture credentials over stdin. Stdout is a synchronization
// channel so the fixture can change membership and revoke sessions between steps.
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { createInterface } from 'node:readline';

const require = createRequire(new URL('../../Frontend/package.json', import.meta.url));
const { chromium } = require('@playwright/test');
const input = createInterface({ input: process.stdin });
const lines = input[Symbol.asyncIterator]();
let stage = 'startup';

async function checkpoint(result, command) {
  stage = `waiting for ${command}`;
  console.log(result);
  assert.equal((await lines.next()).value, command);
}

async function profile(actor, groups) {
  const response = await actor.context.request.get('/api/auth/me', { maxRedirects: 0 });
  assert.equal(response.status(), 200);
  const session = await response.json();
  assert.equal(session.authenticated, true);
  assert.equal(session.profile.subject, 'local-' + actor.user.id);
  assert.deepEqual(session.profile.groups.toSorted(), groups.toSorted());
  const expires = Date.parse(session.expiresAt);
  assert.ok(expires > Date.now());
  return expires;
}

async function requestPassword(page, user) {
  const email = page.locator('input[name=email]');
  await email.fill(user.email);
  await email.press('Enter');
  const password = page.locator('input[name=password]:visible');
  await password.waitFor();
  return password;
}

async function login(browser, config, label) {
  stage = `${label} challenge`;
  const { origin, issuer, users } = config;
  const omitGroups = label === 'noneNoScope';
  const user = omitGroups ? users.none : users[label];
  const context = await browser.newContext({ baseURL: origin });
  context.setDefaultTimeout(20_000);
  const page = await context.newPage();
  await page.goto('/auth/login?returnTo=%2F' + (omitGroups ? '&omitGroups=1' : ''));

  stage = `${label} authorization parameters`;
  const url = new URL(page.url());
  assert.equal(url.origin + url.pathname, new URL('oidc/authorize', issuer).href);
  const query = url.searchParams;
  assert.equal(query.get('client_id'), 'froststream-bff');
  assert.equal(query.get('redirect_uri'), origin + '/auth/callback');
  assert.equal(query.get('response_type'), 'code');
  assert.equal(query.get('response_mode') ?? 'query', 'query');
  assert.equal(query.get('code_challenge_method'), 'S256');
  assert.match(query.get('code_challenge'), /^[A-Za-z0-9_-]{43}$/);
  assert.ok(query.get('state') && query.get('nonce'));
  const scopes = omitGroups ? ['email', 'openid', 'profile'] : ['email', 'groups', 'openid', 'profile'];
  assert.deepEqual(query.get('scope').split(' ').sort(), scopes);

  stage = `${label} correlation and nonce cookies`;
  const cookies = await context.cookies(origin + '/auth/callback');
  for (const prefix of ['.AspNetCore.Correlation.', '.AspNetCore.OpenIdConnect.Nonce.']) {
    const cookie = cookies.find(c => c.name.startsWith(prefix));
    assert.ok(cookie?.httpOnly && cookie.sameSite === 'Lax');
  }

  stage = `${label} password challenge`;
  const password = await requestPassword(page, user);
  await password.fill(user.password);
  stage = `${label} callback`;
  const [callback] = await Promise.all([
    page.waitForRequest(r => r.url().startsWith(origin + '/auth/callback?')),
    password.press('Enter'),
  ]);
  assert.equal(callback.method(), 'GET');
  const returned = new URL(callback.url()).searchParams;
  assert.ok(returned.get('code'));
  assert.equal(returned.get('state'), query.get('state'));
  assert.equal(returned.get('iss'), issuer);
  stage = `${label} session`;
  if (omitGroups) {
    const result = await callback.response();
    assert.equal(result.status(), 401);
    assert.equal((await context.request.get('/api/auth/me')).status(), 401);
    await context.close();
    return;
  }
  await page.waitForURL(origin + '/');
  const session = (await context.cookies(origin)).find(c => c.name === 'fs_session');
  assert.ok(session?.httpOnly && session.sameSite === 'Lax');
  const actor = { user, context, page };
  actor.expires = await profile(actor, user.groups);
  return actor;
}

async function logout({ context, page, user }, { origin, issuer }) {
  stage = 'CSRF token';
  const csrf = await context.request.get('/api/auth/csrf');
  assert.equal(csrf.status(), 200);
  const { token } = await csrf.json();
  assert.ok(token);
  stage = 'CSRF rejection';
  assert.equal((await context.request.post('/auth/logout')).status(), 403);
  stage = 'local logout';
  const response = await context.request.post('/auth/logout', {
    headers: { 'X-CSRF-TOKEN': token }, maxRedirects: 0,
  });
  assert.equal(response.status(), 200);
  const { providerLogoutUrl } = await response.json();
  const url = new URL(providerLogoutUrl);
  assert.equal(url.origin + url.pathname, new URL('oidc/logout', issuer).href);
  assert.equal(url.searchParams.get('post_logout_redirect_uri'), origin + '/');
  assert.ok(url.searchParams.get('id_token_hint'));
  assert.equal((await context.request.get('/api/auth/me', { maxRedirects: 0 })).status(), 401);

  stage = 'provider logout and return';
  await page.goto(providerLogoutUrl);
  assert.equal(page.url(), origin + '/');
  stage = 'reauthentication after logout';
  await page.goto('/auth/login?returnTo=%2F');
  await requestPassword(page, user);
  assert.equal((await context.request.get('/api/auth/me', { maxRedirects: 0 })).status(), 401);
}

let browser;
try {
  const config = JSON.parse((await lines.next()).value);
  browser = await chromium.launch();
  const actors = {};
  for (const label of ['admin', 'member', 'none']) {
    actors[label] = await login(browser, config, label);
  }

  await login(browser, config, 'noneNoScope');
  await checkpoint('logged-in', 'demoted');
  stage = 'stale cookie after demotion';
  assert.equal(await profile(actors.member, []), actors.member.expires);
  await checkpoint('demotion-verified', 'refresh');
  stage = 'transient refresh outage';
  assert.equal(await profile(actors.admin, actors.admin.user.groups), actors.admin.expires);
  stage = 'concurrent refresh and group removal';
  await Promise.all(Object.entries(actors).map(async ([label, actor]) => {
    const groups = label === 'member' ? [] : actor.user.groups;
    const [first, second] = await Promise.all([profile(actor, groups), profile(actor, groups)]);
    assert.ok(first > actor.expires);
    assert.equal(first, second);
  }));

  await checkpoint('refreshed', 'logout');
  stage = 'member revocation';
  const revoked = await actors.member.context.request.get('/api/auth/me', { maxRedirects: 0 });
  assert.equal(revoked.status(), 401);
  await logout(actors.admin, config);
  stage = 'offline logout and ticket replay';
  const { context } = actors.none;
  const saved = await context.cookies(config.origin);
  const csrf = await (await context.request.get('/api/auth/csrf')).json();
  const offline = await context.request.post('/auth/logout', {
    headers: { 'X-CSRF-TOKEN': csrf.token, 'X-Test-Offline': 'true' },
  });
  assert.equal(offline.status(), 204);
  await context.addCookies(saved);
  assert.equal((await context.request.get('/api/auth/me')).status(), 401);
  console.log('done');
} catch {
  // Playwright errors can include typed credentials, callback codes and logout URLs.
  console.error(`Rauthy browser check failed during ${stage}`);
  process.exitCode = 1;
} finally {
  input.close();
  await browser?.close();
}
