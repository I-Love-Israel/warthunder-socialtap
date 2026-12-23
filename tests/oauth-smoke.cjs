// Runs the built Windows app against a local token server; never uses real credentials.
const {spawn} = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const http = require('node:http');
const crypto = require('node:crypto');
const assert = require('node:assert/strict');
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));

async function run(tokenStatus) {
  const data = fs.mkdtempSync(path.join(os.tmpdir(), 'wtst-oauth-'));
  let auth, exchanges = 0;
  const server = http.createServer(async (req, res) => {
    let body = '';
    for await (const chunk of req) body += chunk;
    try {
      assert.equal(req.url, '/api/oauth/token');
      const form = new URLSearchParams(body);
      assert.equal(form.get('grant_type'), 'authorization_code');
      assert.equal(form.get('redirect_uri'), 'http://127.0.0.1:8765/callback');
      assert.equal(crypto.createHash('sha256').update(form.get('code_verifier')).digest('base64url'), auth.searchParams.get('code_challenge'));
      exchanges++;
      res.writeHead(tokenStatus, {'Content-Type': 'application/json'});
      res.end(JSON.stringify(tokenStatus === 200 ? {access_token:'test-access', refresh_token:'test-refresh'} : {error:'invalid_grant'}));
    } catch (error) { res.writeHead(500); res.end('{}'); console.error(error); }
  });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const app = spawn(path.resolve(__dirname, '../dist/WarThunderSocialTap.exe'), ['--connect'], {
    windowsHide:true,
    env:{...process.env, WTST_DATA_DIR:data, WTST_NO_BROWSER:'1', WTST_SOCIALTAP_URL:`http://127.0.0.1:${server.address().port}`}
  });
  try {
    for (let i = 0; i < 100; i++) {
      const log = fs.existsSync(path.join(data, 'app.log')) ? fs.readFileSync(path.join(data, 'app.log'), 'utf8') : '';
      const match = log.match(/Authorize URL: (.+)/);
      if (match) { auth = new URL(match[1].trim()); break; }
      await delay(100);
    }
    assert.ok(auth, 'App must start authorization');
    assert.equal(auth.searchParams.get('state').length, 43);
    assert.equal(auth.searchParams.get('scope'), 'integration.status');
    const callback = 'http://127.0.0.1:8765/callback';
    assert.match(await (await fetch(callback + '?error=access_denied&state=stale')).text(), /out of date/);
    assert.match(await (await fetch(callback + '-wrong?code=bad&state=' + auth.searchParams.get('state'))).text(), /Nothing to see/);
    assert.equal(exchanges, 0);
    const page = await (await fetch(callback + '?code=test-code&state=' + auth.searchParams.get('state'))).text();
    assert.equal(exchanges, 1);
    assert.equal(page.includes('Connected!'), tokenStatus === 200);
    assert.equal(fs.existsSync(path.join(data, 'tokens.dat')), tokenStatus === 200);
    if (tokenStatus !== 200) assert.match(page, /refused the login code/);
    console.log(`PASS: HTTP ${tokenStatus}, state, PKCE, stale callback, exact path, truthful result, token persistence`);
  } finally {
    app.kill();
    await new Promise(resolve => app.once('exit', resolve));
    await new Promise(resolve => server.close(resolve));
    fs.rmSync(data, {recursive:true, force:true});
  }
}
(async () => { await run(200); await run(400); })().catch(error => {console.error(error); process.exitCode=1;});
