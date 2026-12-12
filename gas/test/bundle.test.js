// node --test gas/test — 교사가 붙여 넣는 한 파일(Logic.js + Main.js, 토큰 채움)을 가짜 Apps Script 서비스 위에서 돌려 본다.
const test = require('node:test');
const assert = require('node:assert');
const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const TOKEN = 'tok-abcdefghijklmnopqrstuvwxyz012345';
const PLACEHOLDER = '__SONGEUL_TEACHER_TOKEN__';
const dir = path.join(__dirname, '..');

/** 앱의 GasScript.Build와 같은 방식: Logic.js 뒤에 Main.js, 자리표시를 토큰으로. */
function bundle(token) {
  const main = fs.readFileSync(path.join(dir, 'Main.js'), 'utf8');
  const logic = fs.readFileSync(path.join(dir, 'Logic.js'), 'utf8');
  return logic + '\n' + (token ? main.replace(PLACEHOLDER, token) : main);
}

/** 실제 시트처럼 텍스트 서식이 아닌 칸의 '2026-1' 같은 값을 날짜로 바꾼다. */
function coerce(v) {
  const m = typeof v === 'string' && /^(\d{4})-(\d{1,2})$/.exec(v);
  return m ? new Date(Number(m[1]), Number(m[2]) - 1, 1) : v;
}

function fakeSheet() {
  const rows = [];
  const sheet = {
    name: '',
    rows,
    setName(n) { sheet.name = n; return sheet; },
    appendRow(r) { rows.push(r.map(coerce)); return sheet; },
    getDataRange() { return { getValues: () => rows.map((r) => r.slice()) }; },
    getLastRow() { return rows.length; },
    getMaxRows() { return Math.max(rows.length, 1); },
    insertRowsAfter() {},
    getRange(row, col, n, w) {
      let text = false;
      return {
        setNumberFormat(f) { text = f === '@'; return this; },
        setValues(values) {
          for (let i = 0; i < n; i++) {
            const target = rows[row - 1 + i] || (rows[row - 1 + i] = []);
            for (let j = 0; j < w; j++) target[col - 1 + j] = text ? String(values[i][j]) : coerce(values[i][j]);
          }
          return this;
        },
      };
    },
  };
  return sheet;
}

function services() {
  const slept = [];
  const locks = [];
  const props = {};
  const spreadsheets = {};
  let created = 0;
  const ctx = {
    PropertiesService: { getScriptProperties: () => ({ getProperty: (k) => props[k] ?? null, setProperty: (k, v) => { props[k] = v; } }) },
    SpreadsheetApp: {
      create() {
        created++;
        const id = 'sheet' + created;
        const sheets = [fakeSheet()];
        const ss = {
          getId: () => id,
          getSheets: () => sheets,
          insertSheet(name) { const s = fakeSheet().setName(name); sheets.push(s); return s; },
          getSheetByName: (name) => sheets.find((s) => s.name === name) || null,
          getSpreadsheetTimeZone: () => 'Asia/Seoul',
        };
        spreadsheets[id] = ss;
        return ss;
      },
      openById: (id) => spreadsheets[id],
      flush() {},
    },
    LockService: { getScriptLock: () => ({ waitLock() { locks.push(1); }, releaseLock() {} }) },
    ContentService: { MimeType: { JSON: 'json' }, createTextOutput: (text) => ({ text, setMimeType() { return this; } }) },
    HtmlService: { createHtmlOutput: (html) => ({ html, setTitle() { return this; }, addMetaTag() { return this; } }) },
    Utilities: {
      DigestAlgorithm: { SHA_256: 'sha256' }, Charset: { UTF_8: 'utf8' },
      computeDigest: (alg, text) => Array.from(crypto.createHash('sha256').update(text, 'utf8').digest()).map((b) => (b > 127 ? b - 256 : b)),
      formatDate: (d, tz, pattern) => {
        assert.strictEqual(tz, 'Asia/Seoul');
        assert.strictEqual(pattern, 'yyyy-M');
        return d.getFullYear() + '-' + (d.getMonth() + 1);
      },
      sleep: (ms) => { slept.push(ms); },
      computeHmacSha256Signature: (value, key) => Array.from(crypto.createHmac('sha256', key).update(value, 'utf8').digest()).map((b) => (b > 127 ? b - 256 : b)),
    },
  };
  return { ctx, created: () => created, slept, locks };
}

function load(token) {
  const s = services();
  vm.createContext(s.ctx);
  vm.runInContext(bundle(token), s.ctx);
  const post = (body) => JSON.parse(s.ctx.doPost({ postData: { contents: JSON.stringify(body) } }).text);
  const form = (k) => s.ctx.doGet({ parameter: { k } }).html;
  const view = (k, number) => s.ctx.view(k, number);
  // 학번을 넣고 연 화면(학기 + 카드 내용). 열리지 않으면 예전 문구로 돌려 시험을 읽기 쉽게 한다.
  const get = (k, number = NUMBER) => { const r = view(k, number); return r ? r.term + r.html : '링크가 올바르지 않거나'; };
  const sheet = (name) => s.ctx.SpreadsheetApp.openById('sheet1').getSheetByName(name);
  const students = () => sheet('students').rows;
  return { post, get, form, view, created: s.created, students, sheet, slept: s.slept, locks: s.locks };
}

const NUMBER = '2201';
/** 앱이 보내는 링크 해시: SHA-256(조회코드 + "\n" + 맞춘 학번). */
const hash = (code, number = NUMBER) => crypto.createHash('sha256').update(code + '\n' + String(number).replace(/[\s-]/g, '').replace(/^0+(?=.)/, ''), 'utf8').digest('hex');

test('lookup before any teacher request shows invalid link', () => {
  const g = load(TOKEN);
  assert.match(g.get('x'.repeat(20)), /링크가 올바르지 않거나/);
  assert.strictEqual(g.created(), 0);
});

test('wrong token creates nothing', () => {
  const g = load(TOKEN);
  assert.deepStrictEqual(g.post({ token: 'nope', action: 'ping' }), { ok: false, error: 'unauthorized' });
  assert.strictEqual(g.created(), 0);
});

test('ping creates the private sheet once and reports version 3', () => {
  const g = load(TOKEN);
  assert.deepStrictEqual(g.post({ token: TOKEN, action: 'ping' }), { ok: true, version: 3 });
  g.post({ token: TOKEN, action: 'ping' });
  assert.strictEqual(g.created(), 1);
});

test('issued code shows pushed status', () => {
  const g = load(TOKEN);
  const code = 'codeA-xxxxxxxxxxxxxx';
  assert.strictEqual(g.post({ token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash(code) }).ok, true);
  assert.strictEqual(g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: 'IV-1 원소', assignedOn: '2026-05-01' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출' }] }).ok, true);
  const html = g.get(code);
  assert.match(html, /IV-1 원소/);
  assert.match(html, /제출/);
  assert.match(html, /2026학년도 1학기/);
});

test('reissued code replaces the row instead of adding one', () => {
  const g = load(TOKEN);
  const first = 'codeA-xxxxxxxxxxxxxx';
  const second = 'codeB-yyyyyyyyyyyyyy';
  g.post({ token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash(first) });
  g.post({ token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash(second) });
  g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: 'IV-1 원소', assignedOn: '2026-05-01' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출' }] });
  assert.match(g.get(first), /링크가 올바르지 않거나/);
  assert.match(g.get(second), /IV-1 원소/);
  assert.strictEqual(g.students().length, 2);   // 머리글 + 학생 한 줄
});

test('hello proves the token without sending it', () => {
  const g = load(TOKEN);
  const nonce = 'nonce-abcdefghijklmnop';
  const r = g.post({ action: 'hello', nonce });
  assert.strictEqual(r.ok, true);
  assert.strictEqual(r.version, 3);
  assert.strictEqual(r.proof, crypto.createHmac('sha256', TOKEN).update(nonce, 'utf8').digest('hex'));
  assert.strictEqual(g.post({ action: 'hello', nonce: 'short' }).error, 'bad-request');
  assert.strictEqual(g.created(), 0);
  assert.strictEqual(load(null).post({ action: 'hello', nonce }).error, 'not-configured');
});

test('revoking clears duplicate rows left by the old date bug', () => {
  const g = load(TOKEN);
  const old = 'codeOld-xxxxxxxxxxxxx';
  g.post({ token: TOKEN, action: 'ping' });
  const rows = g.students();
  // 예전 코드는 학기를 날짜로 저장했고 같은 학생 행을 두 번 만들었다.
  rows.push([new Date(2026, 0, 1), 'pidAAAAAA', hash(old), 't1'], [new Date(2026, 0, 1), 'pidAAAAAA', hash(old), 't2']);
  g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: 'IV-1 원소', assignedOn: '2026-05-01' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출' }] });
  assert.match(g.get(old), /IV-1 원소/);
  g.post({ token: TOKEN, action: 'revoke', term: '2026-1', publicId: 'pidAAAAAA' });
  assert.match(g.get(old), /링크가 올바르지 않거나/);
  assert.ok(rows.slice(1).every((r) => r[0] === '2026-1' && r[2] === ''));
});

test('only the latest legacy row per student opens', () => {
  const g = load(TOKEN);
  const first = 'codeFirst-xxxxxxxxxxx';
  const second = 'codeSecond-xxxxxxxxxx';
  g.post({ token: TOKEN, action: 'ping' });
  g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: 'IV-1 원소', assignedOn: '2026-05-01' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출' }, { publicId: 'pidBBBBBB', status: '제출' }] });
  const rows = g.students();
  const jan = () => new Date(2026, 0, 1);
  // 예전 코드: A는 갱신(첫 코드 뒤에 새 코드 행), B는 폐기(코드 뒤에 빈 해시 행).
  rows.push([jan(), 'pidAAAAAA', hash(first), 't1'], [jan(), 'pidBBBBBB', hash(second), 't1'],
    [jan(), 'pidAAAAAA', hash('codeNew-xxxxxxxxxxxxx'), 't2'], [jan(), 'pidBBBBBB', '', 't2']);
  assert.match(g.get(first), /링크가 올바르지 않거나/);
  assert.match(g.get(second), /링크가 올바르지 않거나/);
  assert.match(g.get('codeNew-xxxxxxxxxxxxx'), /IV-1 원소/);
});

test('the link page asks for the number and reads nothing', () => {
  const g = load(TOKEN);
  const code = 'codeA-xxxxxxxxxxxxxx';
  g.post({ token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash(code) });
  g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: 'IV-1 원소', assignedOn: '2026-05-01' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출' }] });
  const html = g.form(code);
  assert.match(html, /학번/);
  assert.doesNotMatch(html, /IV-1 원소/);
  assert.match(html, /\.view\(code,n\.value\)/);
  assert.doesNotMatch(g.form('"><script>x</script>'), /<script>x/);
});

test('the number must match; spaces, hyphens and leading zeros do not matter', () => {
  const g = load(TOKEN);
  const code = 'codeA-xxxxxxxxxxxxxx';
  g.post({ token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash(code, '0101') });
  g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: 'IV-1 원소', assignedOn: '2026-05-01' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출' }] });
  for (const n of ['0101', '101', ' 01-01 ']) assert.match(g.get(code, n), /IV-1 원소/);
  g.post({ token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidZZZZZZ', codeHash: hash('codeZ-xxxxxxxxxxxxxx', '0000') });
  g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: 'IV-1 원소', assignedOn: '2026-05-01' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출' }, { publicId: 'pidZZZZZZ', status: '제출' }] });
  assert.match(g.get('codeZ-xxxxxxxxxxxxxx', '0'), /IV-1 원소/);   // 0000 → 0 (빈 학번이 되지 않음)
  assert.deepStrictEqual(g.slept, []);
  assert.strictEqual(g.view(code, '0102'), null);
  assert.strictEqual(g.view(code, ''), null);
  assert.strictEqual(g.view('codeB-xxxxxxxxxxxxxx', '0101'), null);
  assert.deepStrictEqual(g.slept, [2000, 2000, 2000]);
});

test('answers show under the assignment and are escaped', () => {
  const g = load(TOKEN);
  const code = 'codeA-xxxxxxxxxxxxxx';
  g.post({ token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash(code) });
  const r = g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: 'IV-1 원소', assignedOn: '2026-05-01' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출', answers: [{ q: '결론', a: '물질은 <script>원자</script>로\n이루어져 있다' }, { q: '긴 답', a: 'x'.repeat(5000) }] }] });
  assert.strictEqual(r.ok, true);
  const html = g.get(code);
  assert.match(html, /내가 쓴 답 보기/);
  assert.match(html, /<dt>결론<\/dt>/);
  assert.match(html, /&lt;script&gt;원자/);
  assert.doesNotMatch(html, /<script>원자/);
  assert.ok(!html.includes('x'.repeat(2001)));
  // 이스케이프가 많은 답도 시트 한 칸(5만 자)을 넘지 않는다.
  g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg222222', name: '많은 따옴표', assignedOn: '2026-05-02' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출', answers: Array.from({ length: 60 }, (_, i) => ({ q: 'q' + i, a: '"\\'.repeat(1000) })) }] });
  const cells = g.sheet('status').rows.map((r) => String(r[7] || ''));
  assert.ok(Math.max(...cells.map((c) => c.length)) <= 40000);
  assert.strictEqual(g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: 'x' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출', answers: [{ q: 1 }] }] }).error, 'bad-request');
});

test('assignments go down the page in the teacher order and hidden ones stay out', () => {
  const g = load(TOKEN);
  const code = 'codeA-xxxxxxxxxxxxxx';
  g.post({ token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash(code) });
  const push = (id, name, on) => g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id, name, assignedOn: on },
    rows: [{ publicId: 'pidAAAAAA', status: '제출' }] });
  push('asg111111', '첫째', '2026-03-01');
  push('asg222222', '둘째', '2026-04-01');
  push('asg333333', '셋째', '2026-05-01');
  push('asg444444', '넷째', '2026-06-01');
  const order = () => [...g.get(code).matchAll(/<td class="name">([^<]+)/g)].map((m) => m[1]);
  assert.deepStrictEqual(order(), ['첫째', '둘째', '셋째', '넷째']);
  assert.strictEqual(g.post({ token: TOKEN, action: 'setLayout', term: '2026-1', items: [
    { assignmentId: 'asg333333', position: 0, visible: true },
    { assignmentId: 'asg111111', position: 1, visible: true },
    { assignmentId: 'asg222222', position: 2, visible: false },
  ] }).ok, true);
  // 정한 순서 → 숨김 제외 → 반영한 목록에 없는 과제(넷째: 지운 과제 등)도 숨김
  assert.deepStrictEqual(order(), ['셋째', '첫째']);
  assert.strictEqual(g.post({ token: TOKEN, action: 'setLayout', term: '2026-1', items: [{ assignmentId: 'asg222222', position: 0, visible: true }] }).ok, true);
  assert.deepStrictEqual(order(), ['둘째']);
  assert.strictEqual(g.post({ token: TOKEN, action: 'setLayout', term: '2026-1', items: [] }).ok, true);
  assert.deepStrictEqual(order(), []);
  assert.strictEqual(g.post({ token: TOKEN, action: 'setLayout', term: '2026-1', items: [{ assignmentId: 'asg222222', position: -1, visible: true }] }).error, 'bad-request');
});

test('an old 7-column status sheet gets the answers column without losing rows', () => {
  const g = load(TOKEN);
  const code = 'codeA-xxxxxxxxxxxxxx';
  g.post({ token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash(code) });
  const status = g.sheet('status');
  status.rows.length = 0;
  status.rows.push(['term', 'publicId', 'assignmentId', 'assignmentName', 'assignedOn', 'status', 'updatedAt'],
    ['2026-1', 'pidAAAAAA', 'asgOLD111', '예전 과제', '2026-03-01', '제출', 't']);
  g.post({ token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: '새 과제', assignedOn: '2026-05-01' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출', answers: [{ q: '결론', a: '답' }] }] });
  assert.strictEqual(status.rows[0][7], 'answers');
  assert.match(g.get(code), /예전 과제[\s\S]*새 과제/);
});

test('code copied without the app token answers not-configured', () => {
  const g = load(null);
  assert.deepStrictEqual(g.post({ token: PLACEHOLDER, action: 'ping' }), { ok: false, error: 'not-configured' });
});

test('requests without the right token are refused before taking the write lock', () => {
  const g = load(TOKEN);
  for (const body of [{ action: 'ping' }, { action: 'ping', token: 'x'.repeat(TOKEN.length) }, { action: 'ping', token: [TOKEN] }, { action: 'hello', nonce: 'n'.repeat(20) }])
    g.post(body);
  assert.strictEqual(g.locks.length, 0);
  assert.strictEqual(g.post({ action: 'ping', token: [TOKEN] }).error, 'unauthorized');
  assert.strictEqual(g.post({ action: 'ping', token: TOKEN }).ok, true);
  assert.strictEqual(g.locks.length, 1);
});
