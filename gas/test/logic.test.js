// node --test gas/test — Logic.js를 시트 없이 시험한다.
const test = require('node:test');
const assert = require('node:assert');
const crypto = require('node:crypto');
const { handlePost, lookup, renderResult, normNumber } = require('../Logic.js');

const TOKEN = 'teacher-token-abcdefghijklmnop';
const hash = (code) => crypto.createHash('sha256').update(code, 'utf8').digest('hex');

function memoryStore() {
  const students = [];
  let status = [];
  return {
    students, get status() { return status; },
    upsertStudent(s) {
      const i = students.findIndex((x) => x.term === s.term && x.publicId === s.publicId);
      if (i >= 0) students[i] = s; else students.push(s);
    },
    findStudentByHash(h) { return students.find((s) => s.codeHash === h) || null; },
    replaceStatus(term, id, rows) { status = status.filter((r) => !(r.term === term && r.assignmentId === id)).concat(rows); },
    statusFor(term, pid) { return status.filter((r) => r.term === term && r.publicId === pid); },
  };
}

const post = (store, body) => handlePost(body, TOKEN, store, '2026-11-25T09:00:00Z');

test('requires teacher token', () => {
  const s = memoryStore();
  assert.deepStrictEqual(post(s, { token: 'wrong', action: 'ping' }), { ok: false, error: 'unauthorized' });
  assert.strictEqual(handlePost({ token: TOKEN, action: 'ping' }, null, s, '').error, 'not-configured');
  assert.strictEqual(post(s, { token: TOKEN, action: 'ping' }).ok, true);
});

test('student sees only own term statuses', () => {
  const s = memoryStore();
  post(s, { token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash('codeA-xxxxxxxxxxxx') });
  post(s, { token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidBBBBBB', codeHash: hash('codeB-xxxxxxxxxxxx') });
  post(s, { token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: 'IV-1 원소', assignedOn: '2026-05-01' },
    rows: [{ publicId: 'pidAAAAAA', status: '제출' }, { publicId: 'pidBBBBBB', status: '미제출' }] });
  const a = lookup(hash('codeA-xxxxxxxxxxxx'), s);
  assert.deepStrictEqual(a.items.map((i) => [i.name, i.status]), [['IV-1 원소', '제출']]);
  assert.strictEqual(lookup(hash('nope'), s), null);
});

test('regenerated or revoked code stops old link and status push does not revive it', () => {
  const s = memoryStore();
  post(s, { token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash('old-code-xxxxxxxxx') });
  post(s, { token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash('new-code-xxxxxxxxx') });
  assert.strictEqual(lookup(hash('old-code-xxxxxxxxx'), s), null);
  assert.notStrictEqual(lookup(hash('new-code-xxxxxxxxx'), s), null);
  post(s, { token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'asg111111', name: 'x' }, rows: [{ publicId: 'pidAAAAAA', status: '제출' }] });
  assert.strictEqual(lookup(hash('old-code-xxxxxxxxx'), s), null);
  post(s, { token: TOKEN, action: 'revoke', term: '2026-1', publicId: 'pidAAAAAA' });
  assert.strictEqual(lookup(hash('new-code-xxxxxxxxx'), s), null);
});

test('push replaces only that assignment', () => {
  const s = memoryStore();
  post(s, { token: TOKEN, action: 'setCode', term: '2026-1', publicId: 'pidAAAAAA', codeHash: hash('code-a-xxxxxxxxxxx') });
  const push = (id, st) => post(s, { token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id, name: id, assignedOn: id }, rows: [{ publicId: 'pidAAAAAA', status: st }] });
  push('asg111111', '미제출');
  push('asg222222', '제출');
  push('asg111111', '제출');
  assert.deepStrictEqual(lookup(hash('code-a-xxxxxxxxxxx'), s).items.map((i) => i.status), ['제출', '제출']);
});

test('rejects malformed requests', () => {
  const s = memoryStore();
  assert.strictEqual(post(s, { token: TOKEN, action: 'setCode', term: '2026', publicId: 'pidAAAAAA', codeHash: 'x' }).error, 'bad-request');
  assert.strictEqual(post(s, { token: TOKEN, action: 'pushStatus', term: '2026-1', assignment: { id: 'a' }, rows: [] }).error, 'bad-request');
  assert.strictEqual(post(s, { token: TOKEN, action: 'drop' }).error, 'unknown-action');
});

test('result escapes html and shows the term', () => {
  assert.strictEqual(renderResult(null), null);
  const r = renderResult({ term: '2026-1', items: [{ name: '<b>x</b>', status: '제출', updatedAt: '2026-11-25T09:00:00Z', answers: [] }] });
  assert.match(r.html, /&lt;b&gt;x&lt;\/b&gt;/);
  assert.strictEqual(r.term, '2026학년도 1학기');
  assert.doesNotMatch(r.html, /내가 쓴 답 보기/);
});

test('student numbers are normalized the same way as the app', () => {
  assert.strictEqual(normNumber(' 01-01 '), '101');
  assert.strictEqual(normNumber('0000'), '0');
  assert.strictEqual(normNumber(null), '');
});
