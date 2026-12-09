#!/usr/bin/env node
// F-65: records the reviewer demo video (docs/demo/demo.mp4) from a running full-mode stack. Usage: README.md here.
//
// Every scene drives the real app or runs the real command it shows: nothing is mocked. The browser runs headful on
// a virtual X display (Xvfb) and ffmpeg grabs the screen; captions are burnt into a band under the browser window.
// DEV=1 runs headless with short pauses and writes a screenshot per scene to out/shots instead (for script changes).
'use strict';

const { chromium } = require('playwright');
const { execFileSync, execSync, spawn } = require('node:child_process');
const fs = require('node:fs');
const http = require('node:http');
const path = require('node:path');

const DEV = process.env.DEV === '1';
const ROOT = path.resolve(__dirname, '../..');
const OUT = path.join(__dirname, 'out');
const APP = process.env.APP_URL ?? 'http://localhost:8080'; // the gateway: the single entry point in full mode
const API = process.env.API_URL ?? 'http://localhost:5080'; // booking-api directly (Swagger UI, health)
const DECK_PORT = 4173;
const W = 1920;
const H = 1080;
const BAND = 120; // caption band under the browser window
const SCALE = 1.25; // browser zoom, so the UI reads well in a 1080p video
// Every command the video runs is a fixed script; the values it needs (URLs, ids, dates, tokens) reach it as
// environment variables, never by building the command line from them.
const vars = {
  APP,
  API,
  DEMO_ENV_FILE: process.env.DEMO_ENV_FILE ?? 'tools/demo/demo.env', // compose settings of the recorded stack
};

fs.mkdirSync(path.join(OUT, 'shots'), { recursive: true });

// ---------------------------------------------------------------------------------------------- helpers

// `dc` is docker compose for the recorded stack; scripts use it as they would the real command.
const PRELUDE = 'dc() { docker compose --env-file "$DEMO_ENV_FILE" --env-file deploy/full.env "$@"; }\n';
const sh = (script) => {
  try {
    return execFileSync('bash', ['-c', PRELUDE + script], {
      cwd: ROOT, encoding: 'utf8', env: { ...process.env, ...vars }, stdio: ['ignore', 'pipe', 'pipe'],
    });
  } catch (error) {
    return `${error.stdout ?? ''}${error.stderr ?? ''}`;
  }
};
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, DEV ? Math.min(ms, 300) : ms));

/** Dates relative to the hotel's today (Asia/Jerusalem), as YYYY-MM-DD. */
function hotelDate(days) {
  const today = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Jerusalem' }).format(new Date());
  const date = new Date(`${today}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}
/** The next date with this month and day at least `minDays` ahead (so July is summer season, B-06). */
function nextDate(month, day, minDays = 30) {
  const today = new Date(`${hotelDate(0)}T00:00:00Z`);
  for (let year = today.getUTCFullYear(); ; year++) {
    const date = new Date(Date.UTC(year, month - 1, day));
    if ((date - today) / 86_400_000 >= minDays) return date.toISOString().slice(0, 10);
  }
}
const plusDays = (iso, days) => {
  const date = new Date(`${iso}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
};

async function api(method, url, { token, body, headers = {} } = {}) {
  const response = await fetch(url.startsWith('http') ? url : `${APP}${url}`, {
    method,
    headers: {
      ...(body ? { 'Content-Type': 'application/json' } : {}),
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
      ...headers,
    },
    body: body ? JSON.stringify(body) : undefined,
  });
  const text = await response.text();
  let json;
  try {
    json = JSON.parse(text);
  } catch {
    json = undefined;
  }
  return { status: response.status, json, text, headers: response.headers };
}
// Sign-in is limited to 5 a minute per address (ADR 0016), so the demo signs in through the API once per user, before
// the recording starts, and waits out a 429 if a previous run used the budget.
async function token(username) {
  for (;;) {
    const { json, status, headers } = await api('POST', '/api/auth/token', { body: { username, password: `${username}-demo` } });
    if (status === 200) return json.accessToken;
    if (status !== 429) throw new Error(`sign-in ${username}: ${status}`);
    const wait = (Number(headers.get('retry-after') ?? '60') + 1) * 1000;
    console.log(`sign-in limit reached, waiting ${wait / 1000} s`);
    await new Promise((resolve) => setTimeout(resolve, wait));
  }
}

// ------------------------------------------------------------------------------- deck server (cards, terminal)

const vendor = {
  '/vendor/marked.umd.js': 'node_modules/marked/lib/marked.umd.js',
  '/vendor/mermaid.min.js': 'node_modules/mermaid/dist/mermaid.min.js',
  '/vendor/github-markdown-light.css': 'node_modules/github-markdown-css/github-markdown-light.css',
};
const deck = http.createServer((req, res) => {
  const file = req.url === '/' ? 'deck/index.html' : vendor[req.url];
  if (!file) {
    res.writeHead(404).end();
    return;
  }
  const type = file.endsWith('.html') ? 'text/html' : file.endsWith('.css') ? 'text/css' : 'text/javascript';
  res.writeHead(200, { 'Content-Type': `${type}; charset=utf-8` }).end(fs.readFileSync(path.join(__dirname, file)));
});

// ----------------------------------------------------------------------------------- recording and captions

let t0 = 0;
const captions = [];
let recorder;
let xvfb;
let scene = 0;

function startDisplay() {
  if (DEV) return;
  xvfb = spawn('Xvfb', [':99', '-screen', '0', `${W}x${H}x24`, '-nolisten', 'tcp'], { stdio: 'ignore' });
  process.env.DISPLAY = ':99';
  execSync('sleep 1');
}
function startRecording() {
  t0 = Date.now();
  if (DEV) return;
  recorder = spawn(
    'ffmpeg',
    ['-y', '-loglevel', 'error', '-f', 'x11grab', '-framerate', '25', '-video_size', `${W}x${H}`, '-i', ':99',
      '-c:v', 'libx264', '-preset', 'veryfast', '-crf', '16', '-pix_fmt', 'yuv420p', path.join(OUT, 'raw.mp4')],
    { stdio: ['pipe', 'inherit', 'inherit'] },
  );
}
async function stopRecording() {
  captions.push({ at: Date.now() - t0, text: '' });
  if (!recorder) return;
  recorder.stdin.write('q');
  await new Promise((resolve) => recorder.on('exit', resolve));
}

/** Shows a caption in the band under the browser until the next one. */
function say(text) {
  captions.push({ at: Date.now() - t0, text });
  console.log(`${((Date.now() - t0) / 1000).toFixed(1).padStart(6)}s  ${text}`);
}
async function shot(page) {
  if (DEV) await page.screenshot({ path: path.join(OUT, 'shots', `${String(++scene).padStart(2, '0')}.png`) });
}

function srtTime(ms) {
  const pad = (n, w = 2) => String(Math.floor(n)).padStart(w, '0');
  return `${pad(ms / 3_600_000)}:${pad((ms / 60_000) % 60)}:${pad((ms / 1000) % 60)},${pad(ms % 1000, 3)}`;
}
function writeCaptions() {
  const cues = [];
  for (let i = 0; i < captions.length - 1; i++) {
    if (captions[i].text) cues.push({ from: captions[i].at, to: captions[i + 1].at, text: captions[i].text });
  }
  fs.writeFileSync(
    path.join(OUT, 'captions.srt'),
    cues.map((c, i) => `${i + 1}\n${srtTime(c.from)} --> ${srtTime(c.to)}\n${c.text}\n`).join('\n'),
  );
  // ASS for burning in: centred in the band under the browser window.
  const assTime = (ms) => {
    const cs = Math.floor(ms / 10);
    return `${Math.floor(cs / 360000)}:${String(Math.floor(cs / 6000) % 60).padStart(2, '0')}:${String(Math.floor(cs / 100) % 60).padStart(2, '0')}.${String(cs % 100).padStart(2, '0')}`;
  };
  const ass = [
    '[Script Info]', 'ScriptType: v4.00+', `PlayResX: ${W}`, `PlayResY: ${H}`, 'WrapStyle: 0', '',
    '[V4+ Styles]',
    'Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding',
    `Style: Band,Inter,34,&H00FFFFFF,&H00FFFFFF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,0,0,2,60,60,${Math.round(BAND / 2 - 24)},1`,
    '', '[Events]', 'Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text',
    // Braces start ASS override blocks, so they are escaped (libass prints \{ and \} as braces).
    ...cues.map((c) => `Dialogue: 0,${assTime(c.from)},${assTime(c.to)},Band,,0,0,0,,${c.text.replace(/[{}]/g, (b) => `\\${b}`)}`),
  ];
  fs.writeFileSync(path.join(OUT, 'captions.ass'), ass.join('\n'));
}
function encode() {
  if (DEV) return;
  // Burn the captions in, then a web-friendly H.264 file (fast start) that GitHub and browsers play inline.
  execFileSync('ffmpeg', [
    '-y', '-loglevel', 'error', '-i', 'raw.mp4',
    '-vf', `drawbox=x=0:y=${H - BAND}:w=${W}:h=${BAND}:color=0x0b1f3a:t=fill,ass=captions.ass`,
    '-c:v', 'libx264', '-preset', 'slow', '-crf', '24', '-tune', 'stillimage',
    '-pix_fmt', 'yuv420p', '-movflags', '+faststart', 'demo.mp4',
  ], { cwd: OUT, stdio: 'inherit' });
}

// ----------------------------------------------------------------------------------------------- scenes

/** Puts a deck view (card, terminal or document) on screen in the deck tab. */
async function deckView(deckPage, fn, arg) {
  await deckPage.bringToFront();
  await deckPage.evaluate(([f, a]) => window[f](a), [fn, arg]);
}
async function card(deckPage, arg, ms = 3500) {
  await deckView(deckPage, 'card', arg);
  await shot(deckPage);
  await sleep(ms);
}
/** Runs each command for real, then types it and prints its output in the terminal view. */
async function terminal(deckPage, title, steps, ms = 4000) {
  const shown = steps.map((s) => ({ note: s.note, cmd: s.show ?? s.cmd, out: s.out ?? (s.run ? sh(s.run) : '') }));
  for (const s of shown) if (s.out.split('\n').length > 18) s.out = `${s.out.split('\n').slice(0, 18).join('\n')}\n...`;
  await deckView(deckPage, 'term', { title, steps: shown });
  await shot(deckPage);
  await sleep(ms);
}
async function doc(deckPage, crumb, markdown, ms = 6000, highlight = []) {
  await deckView(deckPage, 'doc', { crumb, markdown, highlight, scrollMs: Math.max(0, ms - 3500) });
  await shot(deckPage);
  await sleep(ms);
}
/** A section of a Markdown file in the repository: from the heading that matches `from` to the next one at its level. */
function section(file, from, maxLines = 60) {
  const lines = fs.readFileSync(path.join(ROOT, file), 'utf8').split('\n');
  const start = lines.findIndex((l) => l.startsWith('#') && l.includes(from));
  const level = lines[start].match(/^#+/)[0].length;
  let end = lines.findIndex((l, i) => i > start && /^#+ /.test(l) && l.match(/^#+/)[0].length <= level);
  if (end < 0) end = lines.length;
  return lines.slice(start, Math.min(end, start + maxLines)).join('\n');
}

/** Moves the mouse to an element first, so viewers can follow the pointer, then clicks it. */
async function click(page, locator, pause = 500) {
  await locator.scrollIntoViewIfNeeded();
  const box = await locator.boundingBox();
  if (box) await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2, { steps: 12 });
  await sleep(pause);
  await locator.click();
}
async function type(locator, text) {
  await locator.click();
  await locator.fill('');
  await locator.pressSequentially(text, { delay: DEV ? 0 : 45 });
}
async function setDate(locator, iso) {
  await locator.click();
  await locator.fill(iso);
  await sleep(400);
}
async function signIn(page, username) {
  await type(page.getByLabel('User name'), username);
  await type(page.getByLabel('Password'), `${username}-demo`);
  for (;;) {
    const responded = page.waitForResponse((r) => r.url().endsWith('/api/auth/token') && r.request().method() === 'POST');
    await click(page, page.getByRole('button', { name: 'Sign in' }));
    const response = await responded;
    if (response.status() !== 429) return;
    await new Promise((resolve) => setTimeout(resolve, (Number(response.headers()['retry-after'] ?? '60') + 1) * 1000));
  }
}
async function scrollTo(page, locator) {
  await locator.evaluate((el) => el.scrollIntoView({ behavior: 'smooth', block: 'center' }));
  await sleep(900);
}
async function top(page) {
  await page.evaluate(() => window.scrollTo({ top: 0, behavior: 'smooth' }));
  await sleep(600);
}

// -------------------------------------------------------------------------------------------------- main

(async () => {
  await new Promise((resolve) => deck.listen(DECK_PORT, '127.0.0.1', resolve));
  startDisplay();

  const browser = await chromium.launch({
    headless: DEV,
    ignoreDefaultArgs: ['--enable-automation'],
    args: [
      '--window-position=0,0',
      `--window-size=${W / SCALE},${(H - BAND) / SCALE}`, // in device-independent pixels
      `--force-device-scale-factor=${SCALE}`,
      '--disable-infobars',
      '--no-first-run',
      '--hide-crash-restore-bubble',
      '--disable-features=Translate,DownloadBubble,DownloadBubbleV2',
    ],
  });
  const context = await browser.newContext(
    DEV ? { viewport: { width: 1536, height: 700 }, acceptDownloads: true } : { viewport: null, acceptDownloads: true },
  );
  const deckPage = await context.newPage();
  await deckPage.goto(`http://127.0.0.1:${DECK_PORT}/`);
  const app = await context.newPage();
  await app.goto(`${APP}/search`);

  // Data for the story: a March stay at the standard $100 (A-02) and a July stay in the summer season (B-06).
  const march = nextDate(3, 10);
  const july = nextDate(7, 14);
  const guest1 = '0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3';
  Object.assign(vars, {
    MARCH: march, MARCH1: plusDays(march, 1), MARCH2: plusDays(march, 2), MARCH3: plusDays(march, 3),
    JULY: july, JULY2: plusDays(july, 2), GUEST1_ID: guest1,
  });

  const tokens = {};
  for (const user of ['staff', 'staff2', 'guest2', 'admin']) tokens[user] = await token(user);
  // guest1's token comes from the sign-in in the browser.
  app.on('response', (response) => {
    if (response.url().endsWith('/api/bookings') && response.request().method() === 'POST' && response.status() === 201) {
      tokens.bookingCorrelation = response.headers()['x-correlation-id'];
    }
    if (response.url().endsWith('/api/auth/token') && response.status() === 200) {
      response.json().then((body) => { tokens.ui = body.accessToken; }).catch(() => {});
    }
  });

  await seed(tokens);

  await deckView(deckPage, 'card', { title: '' });
  startRecording();

  // ------------------------------------------------------------------------------------------ 0. title
  say('Priority Hospitality assessment: a walkthrough of every mandatory requirement and all 25 bonuses');
  await card(deckPage, {
    kicker: 'Priority Hospitality · Team Leader assessment',
    title: 'Hotel Booking Platform',
    sub: '.NET 10 / EF Core booking microservice, React 19 frontend and four more services behind a YARP gateway, planned and delivered with the AWS AI-DLC process by agent teams.',
    bullets: [
      '1. Run it: one command, full mode',
      '2. Architecture',
      '3. Guest journey: search, book, change, cancel (R-01..R-26)',
      '4. Guest extras: preferences, loyalty, GDPR, Hebrew, offline',
      '5. Staff and admin: roles, analytics, multi-property',
      '6. API and platform: errors, events, cache, limits, logs, traces',
      '7. Quality and delivery: tests, load test, CI/CD',
    ],
  }, 7000);

  // ------------------------------------------------------------------------------------------ 1. run it
  say('1 · Run it: Docker Compose starts every service with one command (B-01); this is full mode, with all bonuses on');
  await terminal(deckPage, 'grand-hotel · full mode', [
    { note: 'One command (Docker only): docker compose --env-file deploy/full.env up -d --build --wait' },
    {
      cmd: 'docker compose ps --format "table {{.Service}}\\t{{.Status}}"',
      run: 'dc ps --format "table {{.Service}}\\t{{.Status}}"',
    },
  ], 6500);
  say('Health checks (B-04): liveness, and readiness that checks the database (Degraded when Redis or RabbitMQ is down)');
  await terminal(deckPage, 'health checks', [
    { cmd: `curl -s ${API}/health/ready | jq -c '{status, entries: (.entries | map_values(.status))}'`,
      run: `curl -s "$API/health/ready" | jq -c '{status, entries: ((.entries // .checks // {}) | map_values(.status? // .))}' 2>/dev/null || curl -s "$API/health/ready"` },
    { cmd: `curl -s -o /dev/null -w "%{http_code}\\n" ${API}/health/live`, run: 'curl -s -o /dev/null -w "%{http_code}\\n" "$API/health/live"' },
  ], 4500);

  // ------------------------------------------------------------------------------------------ 2. architecture
  say('2 · Architecture (R-32, S-07): five services, each with its own database, behind the YARP API gateway (B-02)');
  await doc(deckPage, 'docs/architecture/README.md · C4 level 2, target scope',
    section('docs/architecture/README.md', 'Target scope (all bonuses', 40), 8000);

  // ------------------------------------------------------------------------------------------ 3. guest journey
  await card(deckPage, { kicker: 'Chapter 3', title: 'Guest journey', sub: 'Search, sign in, book, change and cancel: the three required pages (R-20..R-22) on top of the six required endpoints (R-05..R-10).' }, 3000);
  await app.bringToFront();
  await app.goto(`${APP}/search`);
  say('R-20 /search, served through the gateway on port 8080: pick a hotel and the dates');
  await sleep(2500);
  await shot(app);

  say('R-24 form validation: a check-out before the check-in is refused inline, before any request');
  await setDate(app.getByLabel('Check-in'), plusDays(march, 3));
  await setDate(app.getByLabel('Check-out'), march);
  await app.getByLabel('Check-out').press('Tab');
  await sleep(3000);
  await shot(app);

  say('R-25 loading state while the rooms load (network slowed down for the demo), then R-05 availability at $100/night (A-02)');
  const cdp = await context.newCDPSession(app);
  await cdp.send('Network.enable');
  await cdp.send('Network.emulateNetworkConditions', { offline: false, latency: 1500, downloadThroughput: -1, uploadThroughput: -1 });
  await setDate(app.getByLabel('Check-in'), march);
  await setDate(app.getByLabel('Check-out'), plusDays(march, 2));
  await click(app, app.getByRole('button', { name: 'Search availability' }), 300);
  await sleep(700);
  await shot(app);
  await app.getByRole('heading', { name: 'Available rooms' }).waitFor();
  await cdp.send('Network.emulateNetworkConditions', { offline: false, latency: 0, downloadThroughput: -1, uploadThroughput: -1 });
  await sleep(2500);
  await scrollTo(app, app.getByRole('heading', { name: 'Available rooms' }));
  await sleep(1500);
  await shot(app);

  say('B-12 advanced search: filter by room type and by price per night; the filters stay in the URL');
  const filters = app.getByRole('form', { name: 'Filter rooms' });
  await click(app, filters.getByRole('checkbox', { name: 'Deluxe' }));
  await click(app, filters.getByRole('button', { name: 'Apply filters' }));
  await sleep(2500);
  await shot(app);

  say('Booking needs a signed-in guest (R-04, mock JWT with demo users): Book sends the visitor to sign in first');
  await click(app, app.getByRole('button', { name: /^Sign in to book room \d+$/ }).first());
  await app.getByRole('heading', { name: 'Sign in' }).waitFor();
  await sleep(800);
  await signIn(app, 'guest1');
  await app.getByRole('button', { name: /^Book room \d+$/ }).first().waitFor();
  say('Back on the same search, now signed in as guest1: Book creates the booking (R-06, POST /api/bookings)');
  await sleep(1800);
  await click(app, app.getByRole('button', { name: /^Book room \d+$/ }).first());
  await app.getByRole('heading', { name: /^Booking for room/ }).waitFor();
  say('R-21 /booking/:id (R-07): status, room, dates and total; the page listens for live updates (B-13)');
  await sleep(4000);
  await shot(app);
  const marchId = new URL(app.url()).pathname.split('/').at(-1);
  const guest1Token = tokens.ui;
  Object.assign(vars, { MARCH_ID: marchId, GUEST1: guest1Token, GUEST2: tokens.guest2, ADMIN: tokens.admin });

  say('R-08 change the dates (PUT /api/bookings/{id}): one more night, priced again and checked against other bookings');
  const edit = app.getByRole('region', { name: 'Edit dates' });
  await scrollTo(app, edit);
  await setDate(edit.getByLabel('Check-out'), plusDays(march, 3));
  await click(app, edit.getByRole('button', { name: 'Save changes' }));
  await app.getByText('Booking updated.').waitFor();
  await sleep(2500);
  await shot(app);

  say('B-13 real time: the front desk (staff, another session) moves the stay one day later; this page updates by itself');
  await top(app);
  const staffToken = tokens.staff;
  await sleep(1500);
  const roomId = (await api('GET', `/api/bookings/${marchId}`, { token: staffToken })).json.roomId;
  await api('PUT', `/api/bookings/${marchId}`, { token: staffToken, body: { roomId, checkIn: plusDays(march, 1), checkOut: plusDays(march, 4) } });
  await sleep(4500);
  await shot(app);

  say('B-07 notification service and B-23 message queue: every change is an event on RabbitMQ, e-mailed in English and Hebrew');
  const mail = await context.newPage();
  await mail.goto('http://localhost:8025/');
  await sleep(2500);
  await click(mail, mail.locator('.message, a.message, [class*="message"]').first(), 400).catch(() => {});
  await sleep(4000);
  await shot(mail);
  await mail.close();
  await app.bringToFront();

  say('B-06 dynamic pricing (pricing microservice): July is summer season, +25 % per night, so a room is $125');
  await click(app, app.getByRole('link', { name: 'Find a room' }).first());
  await setDate(app.getByLabel('Check-in'), july);
  await setDate(app.getByLabel('Check-out'), plusDays(july, 2));
  await click(app, app.getByRole('button', { name: 'Search availability' }));
  await app.getByRole('heading', { name: 'Available rooms' }).waitFor();
  const julyFilters = app.getByRole('form', { name: 'Filter rooms' });
  if (await julyFilters.getByRole('checkbox', { name: 'Deluxe' }).isChecked()) await julyFilters.getByRole('checkbox', { name: 'Deluxe' }).uncheck();
  await click(app, julyFilters.getByRole('checkbox', { name: 'Suite' }));
  await click(app, julyFilters.getByRole('button', { name: 'Apply filters' }));
  await sleep(1200);
  await scrollTo(app, app.getByRole('heading', { name: 'Available rooms' }));
  await sleep(3000);
  await shot(app);
  await click(app, app.getByRole('button', { name: /^Book room \d+$/ }).first());
  await app.getByRole('heading', { name: /^Booking for room/ }).waitFor();
  await sleep(2500);
  const julyId = new URL(app.url()).pathname.split('/').at(-1);
  const julyRoom = (await api('GET', `/api/bookings/${julyId}`, { token: staffToken })).json.roomId;
  vars.JULY_ROOM = String(julyRoom);

  say('R-22 /guest/:id: the guest dashboard with the booking history in Upcoming, Past and Cancelled tabs (R-10)');
  await click(app, app.getByRole('link', { name: 'My bookings', exact: true }));
  await app.getByRole('heading', { name: 'Hello, guest1' }).waitFor();
  await sleep(3500);
  await shot(app);

  say('R-09 cancel (DELETE /api/bookings/{id}): with a confirmation, then read-only');
  await click(app, app.locator(`a[href="/booking/${marchId}"]`).first());
  await app.getByRole('button', { name: 'Cancel booking' }).waitFor();
  await sleep(1000);
  await click(app, app.getByRole('button', { name: 'Cancel booking' }));
  await sleep(1500);
  await shot(app);
  await click(app, app.getByRole('dialog', { name: 'Cancel this booking?' }).getByRole('button', { name: 'Yes, cancel booking' }));
  await app.getByText('Booking cancelled.').waitFor();
  await sleep(3000);
  await click(app, app.getByRole('link', { name: 'Back to my bookings' }));
  await click(app, app.getByRole('tab', { name: /^Cancelled/ }));
  await sleep(2500);
  await shot(app);

  say('R-23 mobile-first: the same pages at a 390 px phone width');
  const full = await app.evaluate(() => ({ width: window.innerWidth, height: window.innerHeight }));
  await app.setViewportSize({ width: 390, height: full.height });
  await click(app, app.getByRole('tab', { name: /^Upcoming/ }));
  await sleep(3000);
  await shot(app);
  await click(app, app.getByRole('link', { name: /Find a room/ }).first()).catch(async () => {
    await app.goBack();
  });
  await sleep(3000);
  await shot(app);
  if (DEV) await app.setViewportSize({ width: 1536, height: 700 });
  else await app.setViewportSize(full);
  await sleep(800);

  // ------------------------------------------------------------------------------------------ 4. guest extras
  await card(deckPage, { kicker: 'Chapter 4', title: 'Guest extras', sub: 'Preferences (B-08), loyalty points (B-09), GDPR export and erasure (B-17), English and Hebrew (B-11) and offline use as a PWA (B-14).' }, 3000);
  await app.bringToFront();
  await click(app, app.getByRole('link', { name: 'My bookings', exact: true }));
  await app.getByRole('heading', { name: 'Hello, guest1' }).waitFor();

  say('B-08 guest preferences: room type, floor and bed, and dietary restrictions kept only with explicit consent');
  await click(app, app.getByRole('link', { name: 'Stay preferences' }));
  await app.getByRole('button', { name: 'Save preferences' }).waitFor();
  await sleep(1000);
  const option = (text) => app.locator('label').filter({ hasText: text }).first();
  await click(app, option(/^Suite$/));
  await click(app, option(/^High floor$/));
  await click(app, option(/^King bed$/));
  if (!(await app.getByRole('checkbox', { name: 'Vegetarian' }).isChecked())) await click(app, option(/^Vegetarian$/));
  if (!(await app.getByRole('checkbox', { name: /^I agree that the hotel keeps/ }).isChecked())) await click(app, option(/^I agree that the hotel keeps/));
  await shot(app);
  await click(app, app.getByRole('button', { name: 'Save preferences' }));
  await sleep(2500);
  await shot(app);

  say('B-09 loyalty program (loyalty-api): 10 points per $1, pending until check-out; tiers Silver, Gold, Platinum with discounts');
  await click(app, app.getByRole('link', { name: /Back to bookings/ }).first()).catch(() => app.goBack());
  await click(app, app.getByRole('link', { name: 'Loyalty points' }));
  await sleep(4500);
  await shot(app);

  say('B-17 GDPR: a guest downloads everything held about them as JSON, and can erase their personal data');
  await click(app, app.getByRole('link', { name: /Back to bookings/ }).first()).catch(() => app.goBack());
  await app.getByRole('heading', { name: 'Your data' }).waitFor();
  await scrollTo(app, app.getByRole('heading', { name: 'Your data' }));
  const downloading = app.waitForEvent('download');
  await click(app, app.getByRole('button', { name: 'Download my data' }));
  const download = await downloading;
  const exportFile = path.join(OUT, 'guest-export.json');
  vars.EXPORT_FILE = exportFile;
  await download.saveAs(exportFile);
  await sleep(1500);
  await click(app, app.getByRole('button', { name: 'Erase my data' }));
  await sleep(3000);
  await shot(app);
  await click(app, app.getByRole('dialog', { name: 'Erase your personal data?' }).getByRole('button', { name: 'Keep my data' }));
  await sleep(500);
  say('B-17: the export (an excerpt): profile, bookings, preferences and the activity on the account');
  await terminal(deckPage, 'guest-export.json', [
    { cmd: `jq -c '.guest, .preferences, .loyalty, .bookings[], .activity[]' ${path.basename(exportFile)}`,
      run: `jq -c '(.guest | {firstName, lastName, email, phone, erasedAt}), (.preferences | {roomType, floor, bedType, dietaryRestrictions}), .loyalty, (.bookings[] | {roomNumber, checkIn, checkOut, status, totalAmount}), (.activity[] | {action, timestamp, actorRole})' "$EXPORT_FILE" | cut -c1-150` },
  ], 5000);
  await app.bringToFront();
  await top(app);

  say('B-11 English and Hebrew: one button switches the whole app, right to left in Hebrew');
  await click(app, app.getByRole('button', { name: 'עברית' }));
  await sleep(4000);
  await shot(app);
  await click(app, app.getByRole('button', { name: 'English' }));
  await sleep(1000);

  say('B-14 PWA with offline capability: the connection drops, and the bookings the guest opened stay readable');
  await app.evaluate(async () => {
    await navigator.serviceWorker.ready;
  });
  await context.setOffline(true);
  await sleep(4000);
  await shot(app);
  await click(app, app.locator(`a[href="/booking/${julyId}"]`).first()).catch(() => {});
  await sleep(4000);
  await shot(app);
  await context.setOffline(false);
  await sleep(2500);

  say('Signing out ends the in-memory session and removes the bookings saved on this device');
  await click(app, app.getByRole('button', { name: /Sign out/ }).first()).catch(() => {});
  await sleep(2000);

  // ------------------------------------------------------------------------------------------ 5. staff and admin
  await card(deckPage, { kicker: 'Chapter 5', title: 'Staff and admin', sub: 'Role-based access (B-16) for Guest, Staff and Admin, the analytics dashboard (B-15) and a second hotel (B-10).' }, 3000);
  await app.bringToFront();
  await click(app, app.getByRole('link', { name: 'Sign in' }).first());
  await signIn(app, 'staff');
  await sleep(1500);
  say('B-15 analytics dashboard (analytics-api): occupancy, bookings and cancellations, revenue by room type; Staff and Admin only');
  await click(app, app.getByRole('link', { name: 'Analytics' }));
  await sleep(1500);
  await click(app, app.getByRole('button', { name: 'Next 30 days' }));
  await sleep(4000);
  await shot(app);
  await app.mouse.wheel(0, 500);
  await sleep(3000);
  await shot(app);

  say('B-10 multi-property: a second hotel, the Red Sea Resort in Eilat; hotel 1 stays the default for every client');
  await click(app, app.getByRole('link', { name: 'Find a room' }).first());
  await sleep(800);
  const hotel = app.getByLabel('Hotel', { exact: true });
  await click(app, hotel, 300);
  await hotel.selectOption({ label: 'Red Sea Resort, Eilat' }).catch(() => hotel.selectOption({ index: 1 }));
  await sleep(1200);
  await setDate(app.getByLabel('Check-in'), march);
  await setDate(app.getByLabel('Check-out'), plusDays(march, 2));
  await click(app, app.getByRole('button', { name: 'Search availability' }));
  await app.getByRole('heading', { name: 'Available rooms' }).waitFor();
  await scrollTo(app, app.getByRole('heading', { name: 'Available rooms' }));
  await sleep(3500);
  await shot(app);
  await click(app, app.getByRole('button', { name: /Sign out/ }).first()).catch(() => {});

  say('B-16 role-based access: each role and hotel sees only what it may; ownership is checked on every booking');
  const { guest2: guest2Token, staff2: staff2Token, admin: adminToken } = tokens;
  const status = async (t, url) => (await api('GET', url, { token: t })).status;
  await terminal(deckPage, 'role-based access (B-16)', [
    { note: `GET /api/bookings/${julyId.slice(0, 8)}… (guest1's July booking at the Grand Hotel)` },
    { show: 'as guest1 (owner)', out: `HTTP ${await status(guest1Token, `/api/bookings/${julyId}`)}` },
    { show: 'as guest2 (another guest)', out: `HTTP ${await status(guest2Token, `/api/bookings/${julyId}`)}` },
    { show: 'as staff (Grand Hotel)', out: `HTTP ${await status(staffToken, `/api/bookings/${julyId}`)}` },
    { show: 'as staff2 (Red Sea Resort only)', out: `HTTP ${await status(staff2Token, `/api/bookings/${julyId}`)}` },
    { show: 'as admin', out: `HTTP ${await status(adminToken, `/api/bookings/${julyId}`)}` },
    { show: 'no token', out: `HTTP ${(await api('GET', `/api/bookings/${julyId}`)).status}` },
    { note: 'Analytics is for Staff and Admin only' },
    { show: 'GET /api/analytics/occupancy as guest2', out: `HTTP ${await status(guest2Token, `/api/analytics/occupancy?from=${hotelDate(0)}&to=${hotelDate(7)}`)}` },
  ], 6500);

  // ------------------------------------------------------------------------------------------ 6. API and platform
  await card(deckPage, { kicker: 'Chapter 6', title: 'API and platform', sub: 'The contract, errors, audit trail, event store and CQRS, the cache, the rate limit, logs, the message queue and traces.' }, 3000);

  say('R-31 / S-05 API documentation: Swagger UI over the approved OpenAPI contract, which CI checks against the routes');
  const swagger = await context.newPage();
  await swagger.goto(`${API}/swagger`);
  await sleep(5000);
  await shot(swagger);
  await swagger.mouse.wheel(0, 600);
  await sleep(2500);
  await swagger.close();

  say('R-01..R-03: proper status codes and RFC 9457 Problem Details with a stable code for every error');
  await terminal(deckPage, 'REST API (R-01..R-10)', [
    { note: 'Validation: check-out before check-in' },
    { cmd: `curl -s "${APP}/api/rooms/availability?checkin=${plusDays(march, 3)}&checkout=${march}" | jq -c '{status, code, errors}'`,
      run: `curl -s "$APP/api/rooms/availability?checkin=$MARCH3&checkout=$MARCH" | jq -c '{status, code, errors}'` },
    { note: "A-04 double booking: guest2 tries guest1's July room and dates; a PostgreSQL exclusion constraint decides" },
    {
      show: `curl -s -X POST ${APP}/api/bookings -H "Authorization: Bearer $GUEST2" -d '{"roomId":${julyRoom},"checkIn":"${july}","checkOut":"${plusDays(july, 2)}"}' | jq -c '{status, code, title}'`,
      run: `jq -nc --argjson roomId "$JULY_ROOM" '{roomId: $roomId, checkIn: env.JULY, checkOut: env.JULY2}' | curl -s -X POST "$APP/api/bookings" -H "Authorization: Bearer $GUEST2" -H 'Content-Type: application/json' -d @- | jq -c '{status, code, title}'`,
    },
    { note: 'R-10 a guest\'s bookings, newest check-in first' },
    {
      show: `curl -s ${APP}/api/guests/${guest1}/bookings -H "Authorization: Bearer $GUEST1" | jq -c '.items[] | {roomNumber, checkIn, checkOut, status, totalAmount}'`,
      run: `curl -s "$APP/api/guests/$GUEST1_ID/bookings" -H "Authorization: Bearer $GUEST1" | jq -c '(.items // .bookings // .)[] | {roomNumber, checkIn, checkOut, status, totalAmount}'`,
    },
  ], 7000);

  say('R-14 audit log and B-21 event sourcing: every change is an event in an append-only store; the audit log is projected from it');
  const psql = 'dc exec -T db psql -U postgres -d booking -P pager=off -v id="$MARCH_ID" -v guest="$GUEST1_ID"';
  await terminal(deckPage, 'event store, audit log, CQRS (B-21, B-22, R-14)', [
    {
      show: `curl -s "${APP}/api/audit-log?entityId=${marchId.slice(0, 8)}…" -H "Authorization: Bearer $ADMIN" | jq -c '.items[] | {action, entityType, userId, timestamp}'`,
      run: `curl -s "$APP/api/audit-log?entityType=Booking&entityId=$MARCH_ID" -H "Authorization: Bearer $ADMIN" | jq -c '(.items // .entries // .)[] | {action, entityType, userId, timestamp}'`,
    },
    { cmd: `psql -c 'SELECT "StreamVersion", "EventType", "OccurredAt" FROM "BookingEvents" WHERE "StreamId" LIKE ...'`,
      run: `${psql} <<'SQL'\nSELECT "StreamVersion" AS v, "EventType", "OccurredAt" FROM "BookingEvents" WHERE "StreamId" LIKE '%' || :'id' || '%' ORDER BY 1;\nSQL` },
    { note: 'The store refuses UPDATE and DELETE, even for the table owner' },
    { cmd: `psql -c 'DELETE FROM "BookingEvents"'`, run: `${psql} -c 'DELETE FROM "BookingEvents"' 2>&1 | head -2` },
    { note: 'B-22 CQRS: availability and history read from separate read models, updated in the same transaction' },
    { cmd: `psql -c 'SELECT "RoomNumber", "CheckIn", "CheckOut", "Status" FROM read."GuestBookingHistory" WHERE "GuestId" = <guest1>'`,
      run: `${psql} <<'SQL'\nSELECT "RoomNumber", "CheckIn", "CheckOut", "Status" FROM read."GuestBookingHistory" WHERE "GuestId" = :'guest' ORDER BY "CheckIn";\nSQL` },
  ], 9000);

  say('B-03 Redis cache for availability (60 s, refreshed on every booking) and B-05 structured JSON logs with a correlation ID');
  await terminal(deckPage, 'cache and logs (B-03, B-05)', [
    { cmd: `curl -s -o /dev/null "${APP}/api/rooms/availability?checkin=${march}&checkout=${plusDays(march, 2)}" -H "X-Correlation-ID: demo-video-0042"`,
      run: 'curl -s -o /dev/null "$APP/api/rooms/availability?checkin=$MARCH&checkout=$MARCH2" -H "X-Correlation-ID: demo-video-0042"' },
    { cmd: 'redis-cli --scan --pattern "avail:v1:*"', run: "dc exec -T redis redis-cli --user booking --no-auth-warning --scan --pattern 'avail:v1:*' | head -4" },
    { cmd: 'docker compose logs booking-api | grep demo-video-0042 | jq -c \'{"@t", "service.name", "correlation.id", RequestPath, StatusCode, "@tr"}\'',
      run: `sleep 1; dc logs --no-log-prefix booking-api 2>/dev/null | grep demo-video-0042 | tail -2 | jq -c '{"@t", "service.name", "correlation.id", RequestPath, StatusCode, "@tr"}' | cut -c1-200` },
  ], 7000);

  say('B-18 rate limiting: availability search allows 30 requests a minute per client, then 429 with Retry-After');
  await terminal(deckPage, 'rate limiting (B-18)', [
    { note: 'The searches this walkthrough made in the last minute count too' },
    { cmd: `for i in $(seq 1 35); do curl -s -o /dev/null -w "%{http_code}\\n" "${APP}/api/rooms/availability?checkin=${march}&checkout=${plusDays(march, 1)}"; done | sort | uniq -c`,
      run: 'for i in $(seq 1 35); do curl -s -o /dev/null -w "%{http_code}\\n" "$APP/api/rooms/availability?checkin=$MARCH&checkout=$MARCH1"; done | sort | uniq -c' },
    { cmd: `curl -si "${APP}/api/rooms/availability?checkin=${march}&checkout=${plusDays(march, 1)}" | grep -iE "^HTTP|retry-after|\\"code\\""`,
      run: `curl -si "$APP/api/rooms/availability?checkin=$MARCH&checkout=$MARCH1" | tr -d '\\r' | grep -iE '^HTTP|^retry-after' ; curl -s "$APP/api/rooms/availability?checkin=$MARCH&checkout=$MARCH1" | jq -c '{status, code, detail}'` },
  ], 6000);

  say('B-06 the pricing microservice on its own: a per-night quote with the rules that applied');
  await terminal(deckPage, 'pricing-api (B-06)', [
    { cmd: `curl -s "${APP}/api/prices/quote?roomType=Suite&checkin=${july}&checkout=${plusDays(july, 2)}" | jq -c '.nights[]? // .'`,
      run: `curl -s "$APP/api/prices/quote?roomType=Suite&checkin=$JULY&checkout=$JULY2" | jq -c '(.nights // .breakdown)[]? // .' | head -4` },
  ], 4500);

  say('B-23 message queue: RabbitMQ with a transactional outbox; one queue per subscriber, retries and a dead-letter queue');
  const rabbit = await context.newPage();
  await rabbit.goto('http://localhost:15672/#/queues');
  await rabbit.locator('input[name="username"]').fill('admin');
  await rabbit.locator('input[name="password"]').fill('dev-only-rabbitmq-admin');
  await rabbit.locator('input[type="submit"]').click();
  await sleep(1500);
  await rabbit.goto('http://localhost:15672/#/queues');
  await sleep(5500);
  await shot(rabbit);
  await rabbit.close();

  say('B-25 monitoring: OpenTelemetry traces, metrics and logs from every service; one trace follows a booking end to end');
  const viewer = await context.newPage();
  const viewerUp = (await fetch('http://127.0.0.1:18888/').catch(() => ({ ok: false }))).ok;
  if (viewerUp) {
    // The trace of guest1's July booking, found through the correlation ID the API echoed to the browser.
    vars.BOOKING_CORRELATION = tokens.bookingCorrelation ?? '"StatusCode":201';
    const traceId = sh(`dc logs --no-log-prefix booking-api 2>/dev/null | grep '"RequestPath":"/api/bookings"' | grep -F "$BOOKING_CORRELATION" | tail -1 | jq -r '."@tr"'`).trim();
    await viewer.goto('http://127.0.0.1:18888/traces');
    await sleep(3500);
    await shot(viewer);
    await viewer.goto(`http://127.0.0.1:18888/traces/detail/${traceId}`);
    await sleep(4000);
    await shot(viewer);
    for (let i = 0; i < 6; i++) {
      await viewer.mouse.move(700, 450);
      await viewer.mouse.wheel(0, 260);
      await sleep(900);
    }
    await sleep(2500);
    await shot(viewer);
  }
  await viewer.close();

  // ------------------------------------------------------------------------------------------ 7. quality and delivery
  await card(deckPage, { kicker: 'Chapter 7', title: 'Quality and delivery', sub: 'Unit, integration and end-to-end tests (B-19), coverage (S-06), the load test (B-20) and CI/CD with signed releases (B-24).' }, 3000);

  say('B-19 tests: unit, integration (Testcontainers), gateway and Playwright end-to-end suites, mapped to endpoints and journeys');
  await doc(deckPage, 'docs/quality/coverage.md', section('docs/quality/coverage.md', 'Baseline', 42), 6500);

  say('B-20 / S-09 load test (k6): every scenario within budget; 50 concurrent bookings of one room give 1 x 201 and 49 x 409');
  await doc(deckPage, 'docs/quality/performance.md', section('docs/quality/performance.md', 'Results against the budget', 22), 7500, ['contention']);

  say('B-24 CI/CD: GitHub Actions on every pull request (one required check), signed multi-arch releases to GHCR, local Kubernetes');
  await doc(deckPage, 'GitHub Actions · latest runs on main (live from the GitHub API)', ciMarkdown(), 7000);

  say('Planned and run with AI-DLC: features with estimates and actual hours, one issue, branch and PR per feature');
  await doc(deckPage, 'ROADMAP.md', `${section('ROADMAP.md', 'Gates', 10)}\n\n${section('ROADMAP.md', 'M1 Backend core', 14)}`, 7000);

  say('');
  await card(deckPage, {
    kicker: 'Thank you',
    title: 'Every mandatory requirement and all 25 bonuses',
    sub: 'README: requirement-to-feature map, one-command setup, demo users. github.com/anton-asnitsky/priority-hospitality-assessment',
    tags: ['R-01..R-32', 'S-01..S-10', 'B-01..B-25', 'AI-DLC gates G0-G4', '20 ADRs'],
  }, 6000);

  await stopRecording();
  await browser.close();
  deck.close();
  xvfb?.kill();
  writeCaptions();
  encode();
  console.log(DEV ? `shots in ${path.join(OUT, 'shots')}` : `video: ${path.join(OUT, 'demo.mp4')}`);
})().catch(async (error) => {
  console.error(error);
  await stopRecording().catch(() => {});
  xvfb?.kill();
  process.exit(1);
});

/**
 * Demo data for the analytics dashboard (B-15) and the second hotel: front-desk bookings for guest2 over the next
 * 30 days, some cancelled. analytics-api counts bookings made after it started, so they are made live, not seeded in
 * SQL. Skipped when guest2 already has them (a second run against the same stack).
 */
async function seed(tokens) {
  const guest2 = '0193f1c2-9a7b-7c3d-8e5f-6a7b8c9d0e1f';
  const existing = await api('GET', `/api/guests/${guest2}/bookings?pageSize=50`, { token: tokens.admin });
  if ((existing.json?.items?.length ?? existing.json?.totalCount ?? 0) >= 20) return;
  let made = 0;
  for (let i = 0; i < 70; i++) {
    const roomId = 1 + ((i * 7) % 20);
    const checkIn = hotelDate(2 + ((i * 11) % 28));
    const nights = 1 + (i % 4);
    const who = roomId <= 12 ? tokens.staff : tokens.admin;
    const created = await api('POST', '/api/bookings', { token: who, body: { guestId: guest2, roomId, checkIn, checkOut: plusDays(checkIn, nights) } });
    if (created.status === 201) {
      made++;
      if (i % 6 === 0) await api('DELETE', `/api/bookings/${created.json.id}`, { token: who });
    }
    await new Promise((resolve) => setTimeout(resolve, 250)); // stay well under the gateway's 300 requests a minute
  }
  console.log(`seeded ${made} bookings for the analytics dashboard`);
}

/** The latest workflow runs on main and the jobs of the last CI run, from the GitHub API (needs gh signed in). */
function ciMarkdown() {
  const repo = 'anton-asnitsky/priority-hospitality-assessment';
  vars.REPO = repo;
  const runs = JSON.parse(sh(`gh api "repos/$REPO/actions/runs?branch=main&per_page=30" --jq '[.workflow_runs[] | select(.name == "CI" or .name == "Release" or .name == "k8s" or .name == "Load test") | {name, title: .display_title, conclusion, created_at, id}]'`) || '[]');
  const ci = runs.find((r) => r.name === 'CI');
  vars.RUN_ID = String(ci?.id ?? '');
  const jobs = ci ? JSON.parse(sh(`gh api "repos/$REPO/actions/runs/$RUN_ID/jobs?per_page=50" --jq '[.jobs[] | {name, conclusion, started_at, completed_at}]'`) || '[]') : [];
  const mins = (a, b) => `${Math.max(0, Math.round((new Date(b) - new Date(a)) / 1000 / 60))} min`;
  const icon = (c) => (c === 'success' ? '✅' : c === 'skipped' ? '⏭️' : c ? '❌' : '⏳');
  return [
    '### Latest runs on `main`',
    '| Workflow | Commit | Result | When (UTC) |', '|---|---|---|---|',
    ...runs.slice(0, 4).map((r) => `| ${r.name} | ${r.title.slice(0, 70)} | ${icon(r.conclusion)} ${r.conclusion ?? 'running'} | ${r.created_at.slice(0, 16).replace('T', ' ')} |`),
    '',
    ci ? `### Jobs of the last CI run (\`ci-gate\` is the only required check)` : '',
    '| Job | Result | Duration |', '|---|---|---|',
    ...jobs.map((j) => `| ${j.name} | ${icon(j.conclusion)} ${j.conclusion ?? ''} | ${j.completed_at ? mins(j.started_at, j.completed_at) : ''} |`),
  ].join('\n');
}
