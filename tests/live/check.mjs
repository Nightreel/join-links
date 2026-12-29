// Every rule of the plugin against a real, throwaway Jellyfin: node tests/live/check.mjs http://127.0.0.1:18096
const base = process.argv[2];
let bad = 0;
const ok = (what, is) => { console.log((is ? 'ok   ' : 'FAIL ') + what); if (!is) bad++; };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const auth = (device, token) => `MediaBrowser Client="Check", Device="${device}", DeviceId="id-${device}", Version="1.0"` + (token ? `, Token="${token}"` : '');
async function call(method, path, { device = 'owner', token, body, headers = {} } = {}) {
  const res = await fetch(base + path, { method, headers: { Authorization: auth(device, token), ...(body === undefined ? {} : { 'Content-Type': 'application/json' }), ...headers }, body: body === undefined ? undefined : JSON.stringify(body) });
  const text = await res.text();
  let json = null;
  try { json = JSON.parse(text); } catch { /* not JSON */ }
  return { status: res.status, json, text, headers: res.headers };
}

// The first start: an owner and nothing else. (Asked again: the server may still be starting.)
for (let i = 0; i < 40; i++) {
  const up = await call('GET', '/Startup/User').catch(() => null);
  if (up && up.status === 200) break;
  await sleep(1000);
}
await call('POST', '/Startup/Configuration', { body: { UICulture: 'en-US', MetadataCountryCode: 'US', PreferredMetadataLanguage: 'en' } });
await call('POST', '/Startup/User', { body: { Name: 'owner', Password: 'owner-pass' } });
await call('POST', '/Startup/Complete');
const owner = (await call('POST', '/Users/AuthenticateByName', { body: { Username: 'owner', Pw: 'owner-pass' } })).json;
const T = { token: owner.AccessToken };
const info = (await call('GET', '/System/Info/Public')).json;
console.log('Jellyfin ' + info.Version);

const plugins = (await call('GET', '/Plugins', T)).json;
const me = plugins.find((p) => p.Name === 'Join Links');
ok('the plugin is active', me && me.Status === 'Active');
const newUser = async (Name, Password) => (await call('POST', '/Users/New', { ...T, body: Password ? { Name, Password } : { Name } })).json;
const anna = await newUser('Anna', 'anna-pass');
const nopass = await newUser('Nopass');
const policy = async (user, change) => call('POST', `/Users/${user.Id}/Policy`, { ...T, body: { ...(await call('GET', '/Users/' + user.Id, T)).json.Policy, ...change } });
const make = (UserId, Hours = 24) => call('POST', '/JoinLinks/v1/links', { ...T, body: { userId: UserId, hours: Hours } });
const start = async (device) => (await call('POST', '/QuickConnect/Initiate', { device })).json;
const redeem = (device, Ticket, Secret) => call('POST', '/JoinLinks/v1/redeem', { device, body: { ticket: Ticket, secret: Secret } });
const ticketOf = (r) => r.json.link.split('/').pop();
const list = async () => (await call('GET', '/JoinLinks/v1/links', T)).json;

ok('no address set: no link', (await make(anna.Id)).json.reason === 'address');
const setConfig = (ServerAddress, LinkPage = 'https://go.nightreel.ca/') => call('POST', `/Plugins/${me.Id}/Configuration`, { ...T, body: { ServerAddress, LinkPage } });
for (const a of ['http://media.example.org', 'https://a@media.example.org', 'https://media.example.org/?key=1', 'ftp://10.0.0.1']) { await setConfig(a); ok('address refused: ' + a, (await make(anna.Id)).status === 400); }
await setConfig('https://media.example.org/jellyfin/');

// The whole way, as the app goes it.
const made = await make(anna.Id);
const path = decodeURIComponent(made.json.link);
ok('the link names page, server id and address', path.startsWith(`https://go.nightreel.ca/#/join/1/j/${info.Id}/`) && path.includes('/https://media.example.org/jellyfin/'));
const ticket = ticketOf(made);
ok('the answer is not kept by anybody', made.headers.get('cache-control') === 'no-store');
const qc = await start('phone');
const used = await redeem('phone', ticket, qc.Secret);
ok('the link is taken (202) and answers no key', used.status === 202 && used.text === '');
ok('Quick Connect says yes', (await call('GET', '/QuickConnect/Connect?secret=' + qc.Secret, { device: 'phone' })).json.Authenticated === true);
const signed = (await call('POST', '/Users/AuthenticateWithQuickConnect', { device: 'phone', body: { Secret: qc.Secret } })).json;
ok('signed in as Anna', signed.User.Name === 'Anna' && (await call('GET', '/Users/Me', { device: 'phone', token: signed.AccessToken })).json.Name === 'Anna');
const row = (await list()).find((l) => l.id === made.json.id);
ok('the list says who used it', row.state === 'used' && row.device === 'phone' && row.person === 'Anna');

// Once only.
const other = await start('thief');
const again = await redeem('thief', ticket, other.Secret);
ok('another device: 410', again.status === 410);
ok('and its code stays unapproved', (await call('GET', '/QuickConnect/Connect?secret=' + other.Secret, { device: 'thief' })).json.Authenticated === false);
ok('the same request again is answered as before', (await redeem('phone', ticket, qc.Secret)).status === 202);
ok('the same device with a new request is not', (await redeem('phone', ticket, (await start('phone')).Secret)).status === 410);
const unknown = await redeem('thief', 'A'.repeat(22), other.Secret);
ok('unknown and used are one answer', unknown.status === 410 && unknown.text === again.text);

// Many at once: one wins.
const race = ticketOf(await make(anna.Id));
const devices = await Promise.all(Array.from({ length: 12 }, async (_, i) => ['race' + i, (await start('race' + i)).Secret]));
const wins = (await Promise.all(devices.map(([d, c]) => redeem(d, race, c)))).map((r) => r.status);
ok('12 at once: one gets in (' + wins.join(' ') + ')', wins.filter((s) => s === 202).length === 1 && wins.filter((s) => s === 410).length === 11);

// Cancelled, and cancelled after use.
const c1 = await make(anna.Id);
ok('cancel', (await call('DELETE', '/JoinLinks/v1/links/' + c1.json.id, T)).status === 204 && (await redeem('late', ticketOf(c1), (await start('late')).Secret)).status === 410);
const late = await call('DELETE', '/JoinLinks/v1/links/' + made.json.id, T);
ok('cancelled after use: the owner is told, and it stays used', late.status === 409 && late.json.reason === 'used' && (await list()).find((l) => l.id === made.json.id).state === 'used');

// Somebody else's request is never approved, and good and bad requests together sign in once.
const tv = await start('tv');
const t3 = ticketOf(await make(anna.Id));
ok('a request another device started: refused, not approved', (await redeem('mine', t3, tv.Secret)).json.reason === 'quickConnect' && (await redeem('mine', t3, tv.Code)).json.reason === 'quickConnect' && (await call('GET', '/QuickConnect/Connect?secret=' + tv.Secret, { device: 'tv' })).json.Authenticated === false);
let twice = 0;
for (let i = 0; i < 25; i++) {
  const m = await make(anna.Id);
  const [a, b] = [await start('mix'), await start('mix')];
  await Promise.all([redeem('mix', ticketOf(m), a.Secret), ...[1, 2, 3].map((n) => redeem('mix', ticketOf(m), String(n).repeat(64))), redeem('mix', ticketOf(m), b.Secret)]);
  const yes = (await Promise.all([a, b].map((q) => call('GET', '/QuickConnect/Connect?secret=' + q.Secret, { device: 'mix' })))).filter((r) => r.json.Authenticated).length;
  if (yes !== 1 || (await list()).find((l) => l.id === m.json.id).state !== 'used') twice++;
}
ok('good and bad requests together, 25 times: one sign-in each, and it stays used', twice === 0);

// Cancel and use in the same moment: the owner is told the truth.
let lied = 0;
for (let i = 0; i < 25; i++) {
  const m = await make(anna.Id);
  const q = await start('dash');
  const [c, u] = await Promise.all([call('DELETE', '/JoinLinks/v1/links/' + m.json.id, T), redeem('dash', ticketOf(m), q.Secret)]);
  if ((c.status === 204) === (u.status === 202)) lied++;
}
ok('cancel and use together, 25 times: exactly one wins', lied === 0);

// An account made an administrator while its links are being used: whoever asks after that gets nothing. (A sign-in Jellyfin had begun before
// may still end, as one of a minute earlier would stand.)
const many = await Promise.all(Array.from({ length: 60 }, async (_, n) => ['adm' + n, ticketOf(await make(anna.Id)), (await start('adm' + n)).Secret]));
const going = many.slice(0, 30).map((m) => redeem(...m));
await policy(anna, { IsAdministrator: true });
const tooLate = await Promise.all(many.slice(30).map((m) => redeem(...m)));
await Promise.all(going);
ok('made an administrator while 30 links are being used: the next 30 are refused', tooLate.every((r) => r.status === 410));
await policy(anna, { IsAdministrator: false });

// A failure does not spend it.
const t2 = ticketOf(await make(anna.Id));
ok('an unknown request is said', (await redeem('tab', t2, '0'.repeat(64))).json.reason === 'quickConnect');
ok('bad requests', (await redeem('tab', t2, '')).status === 400 && (await redeem('tab', t2, 'x'.repeat(201))).status === 400 && (await redeem('tab', '', 'x')).status === 410 && (await call('POST', '/JoinLinks/v1/redeem', { device: 'tab', body: { ticket: 'x'.repeat(3000), secret: 'x' } })).status >= 400);
const config = (await call('GET', '/System/Configuration', T)).json;
const code2 = (await start('tab')).Secret;
await call('POST', '/System/Configuration', { ...T, body: { ...config, QuickConnectAvailable: false } });
ok('Quick Connect switched off is said', (await redeem('tab', t2, code2)).json.reason === 'quickConnectOff');
await call('POST', '/System/Configuration', { ...T, body: { ...config, QuickConnectAvailable: true } });
await policy(anna, { MaxActiveSessions: 1 });
ok('too many sessions is said', (await redeem('tab', t2, (await start('tab')).Secret)).json.reason === 'account');
await policy(anna, { MaxActiveSessions: 0, AccessSchedules: [{ DayOfWeek: 'Everyday', StartHour: 0, EndHour: 0.01 }] });
ok('outside its hours is said', (await redeem('tab', t2, (await start('tab')).Secret)).json.reason === 'notNow');
await policy(anna, { AccessSchedules: [] });
await policy(anna, { IsDisabled: true });
ok('switched off after it was made: 410', (await redeem('tab', t2, (await start('tab')).Secret)).status === 410);
ok('and no new link for it', (await make(anna.Id)).json.reason === 'person');
await policy(anna, { IsDisabled: false, IsAdministrator: true });
ok('made an administrator after it was made: 410', (await redeem('tab', t2, (await start('tab')).Secret)).status === 410);
await policy(anna, { IsAdministrator: false });
ok('and it still works afterwards', (await redeem('tab', t2, (await start('tab')).Secret)).status === 202);

// Who may have one, who may make one.
ok('no link for an administrator', (await make(owner.User.Id)).json.reason === 'person');
ok('only the three lengths', (await make(anna.Id, 48)).json.reason === 'hours');
const people = (await call('GET', '/JoinLinks/v1/people', T)).json;
ok('the people to pick', people.map((p) => p.name + p.hasPassword).join() === 'Annatrue,Nopassfalse');
// An account of another sign-in (a directory) keeps its password there: it is not touched.
const ldap = await newUser('Ldap');
await policy(ldap, { AuthenticationProviderId: 'Jellyfin.Plugin.LDAP_Auth.LdapAuthenticationProviderPlugin' });
ok('an account of a directory counts as having a password, and gets a link', (await call('GET', '/JoinLinks/v1/people', T)).json.find((p) => p.name === 'Ldap').hasPassword === true && (await make(ldap.Id)).status === 200);
const blank = () => call('POST', '/Users/AuthenticateByName', { device: 'blank', body: { Username: 'Nopass', Pw: '' } });
ok('an account without a password is open to all', (await blank()).status === 200);
await make(nopass.Id, 1);
ok('until it gets one', (await blank()).status === 401);
// (Switching the account off above signed its devices out, so Anna signs in anew.)
const token = (await call('POST', '/Users/AuthenticateByName', { device: 'phone', body: { Username: 'Anna', Pw: 'anna-pass' } })).json.AccessToken;
for (const [m, p, body] of [['GET', 'links'], ['GET', 'people'], ['POST', 'links', { userId: anna.Id, hours: 24 }], ['DELETE', 'links/' + c1.json.id]]) {
  ok(`${m} ${p}: not for Anna, not for strangers`, (await call(m, '/JoinLinks/v1/' + p, { device: 'phone', token, body })).status === 403 && (await call(m, '/JoinLinks/v1/' + p, { body })).status === 401);
}

// From a page on another address, as the website asks.
const pre = await fetch(base + '/JoinLinks/v1/redeem', { method: 'OPTIONS', headers: { Origin: 'https://app.nightreel.ca', 'Access-Control-Request-Method': 'POST', 'Access-Control-Request-Headers': 'authorization,content-type' } });
ok('a page elsewhere may ask', ['*', 'https://app.nightreel.ca'].includes(pre.headers.get('access-control-allow-origin')) && /authorization|\*/i.test(pre.headers.get('access-control-allow-headers') || ''));
ok('and read a refusal', !!(await call('POST', '/JoinLinks/v1/redeem', { device: 'x', headers: { Origin: 'https://app.nightreel.ca' }, body: { ticket: 'A'.repeat(22), secret: 'x' } })).headers.get('access-control-allow-origin'));
console.log(bad ? bad + ' FAILED' : 'all good');
console.log('TICKETS ' + [ticket, race, t2, t3].join(' '));
process.exit(bad ? 1 : 0);
