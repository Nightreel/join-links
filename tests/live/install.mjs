// Installs the plugin from a repository address, as an owner does, on the two servers of `up.sh bare`:
//   node tests/live/install.mjs https://raw.githubusercontent.com/nightreel/join-links/main/manifest.json
const manifest = process.argv[2];
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
let bad = 0;
for (const [port, line] of [[18096, '10'], [18097, '12']]) {
  const base = 'http://127.0.0.1:' + port;
  let token = '';
  const call = async (method, path, body) => {
    const res = await fetch(base + path, { method, headers: { Authorization: 'MediaBrowser Client="Check", Device="owner", DeviceId="id-owner", Version="1.0"' + (token ? `, Token="${token}"` : ''), 'Content-Type': 'application/json' }, body: body && JSON.stringify(body) });
    const text = await res.text();
    try { return { status: res.status, json: JSON.parse(text) }; } catch { return { status: res.status, json: null }; }
  };
  const until = async (what, seconds = 40) => {
    for (let i = 0; i < seconds; i++) {
      const r = await what().catch(() => null);
      if (r) return r;
      await sleep(1000);
    }
    return null;
  };
  await until(async () => (await call('GET', '/Startup/User')).status === 200);
  await call('POST', '/Startup/Configuration', { UICulture: 'en-US', MetadataCountryCode: 'US', PreferredMetadataLanguage: 'en' });
  await call('POST', '/Startup/User', { Name: 'owner', Password: 'owner-pass' });
  await call('POST', '/Startup/Complete');
  token = (await call('POST', '/Users/AuthenticateByName', { Username: 'owner', Pw: 'owner-pass' })).json.AccessToken;
  await call('POST', '/Repositories', [{ Name: 'Join Links', Url: manifest, Enabled: true }]);
  const offered = ((await call('GET', '/Packages')).json || []).find((p) => p.name === 'Join Links');
  const put = await call('POST', '/Packages/Installed/Join%20Links');
  await sleep(4000);
  await call('POST', '/System/Restart');
  await sleep(3000);
  const mine = async () => ((await call('GET', '/Plugins')).json || []).find((p) => p.Name === 'Join Links' && p.Status === 'Active');
  const on = await until(mine);
  const page = on ? (await call('GET', '/web/ConfigurationPage?name=JoinLinks')).status : 0;
  const good = !!on && on.Version.endsWith('.' + line) && page === 200;
  if (!good) bad++;
  console.log((good ? 'ok   ' : 'FAIL ') + base, 'offered', offered ? offered.versions.map((v) => v.version).join(' ') : 'nothing', '| install', put.status, '| runs', on ? on.Version : 'no', '| page', page);
}
process.exit(bad ? 1 : 0);
