/**
 * 학생 제출 현황 조회 — 순수 로직(시트·Apps Script 서비스 없이 시험할 수 있게 분리).
 * 함수 이름 끝의 _는 Apps Script에서 비공개(google.script.run으로 부를 수 없음)라는 뜻이다.
 * 저장소(store)는 Main.js가 시트로 구현한다.
 *   students: { term, publicId, codeHash, updatedAt }
 *   status:   { term, publicId, assignmentId, assignmentName, assignedOn, status, updatedAt, answers }
 *   layout:   { term, assignmentId, position, visible }
 * 시트에는 무작위 학생 ID·과제 ID·표시명·제출 상태·갱신 시각·학생이 쓴 답(정한 문항)·링크 해시만 둔다(이름·학번 없음).
 * 링크 해시는 SHA-256(조회코드 + "\n" + 학번)이라, 링크와 학번을 함께 알아야 열린다.
 */

var LOGIC_VERSION = 3;

/** 학생의 답 한 칸과 한 과제의 답 전체(시트 한 칸) 길이 상한. */
var ANSWER_MAX = 2000;
var ANSWERS_CELL_MAX = 40000;

function isHex64_(s) { return typeof s === 'string' && /^[0-9a-f]{64}$/.test(s); }
function isId_(s) { return typeof s === 'string' && /^[A-Za-z0-9_-]{6,64}$/.test(s); }
function isTerm_(s) { return typeof s === 'string' && /^\d{4}-[12]$/.test(s); }

/** 학번 표기를 맞춘다: 공백·하이픈을 빼고 앞의 0을 지우되 마지막 한 자는 남긴다(앱의 LookupRepository.NormalizeNumber와 같다). */
function normNumber_(s) {
  return String(s == null ? '' : s).replace(/[\s-]/g, '').replace(/^0+(?=.)/, '');
}

/** 링크 해시의 원문: 조회코드와 맞춘 학번. */
function linkText_(code, number) {
  return String(code) + '\n' + normNumber_(number);
}

/** 길이가 같은 두 문자열을 시간 차 없이 비교한다. */
function safeEqual_(a, b) {
  if (typeof a !== 'string' || typeof b !== 'string' || a.length !== b.length) return false;
  var diff = 0;
  for (var i = 0; i < a.length; i++) diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return diff === 0;
}

/** 앱이 보낸 답 목록을 검사하고 길이를 자른다. 형식이 틀리면 null. */
function cleanAnswers_(answers) {
  if (answers == null) return [];
  if (!Array.isArray(answers)) return null;
  var out = [];
  var total = 0;
  for (var i = 0; i < answers.length; i++) {
    var x = answers[i];
    if (!x || typeof x.q !== 'string' || typeof x.a !== 'string') return null;
    var item = { q: x.q.slice(0, 200), a: x.a.slice(0, ANSWER_MAX) };
    // 시트에는 JSON으로 저장하므로 이스케이프한 길이로 센다(시트 한 칸은 5만 자까지).
    total += JSON.stringify(item).length + 1;
    if (total + 2 > ANSWERS_CELL_MAX) break;
    out.push(item);
  }
  return out;
}

/**
 * 교사 앱 요청을 처리한다. teacherToken은 앱이 코드에 채워 넣은 교사 토큰(없으면 null).
 * 반환: { ok: true, ... } 또는 { ok: false, error }.
 */
function handlePost_(body, teacherToken, store, nowIso) {
  if (!teacherToken) return { ok: false, error: 'not-configured' };
  if (!body || typeof body.token !== 'string' || !safeEqual_(body.token, teacherToken)) return { ok: false, error: 'unauthorized' };
  switch (body.action) {
    case 'ping':
      // 연결 확인 때 비공개 시트를 미리 만들어 둔다.
      if (store.ensure) store.ensure();
      return { ok: true, version: LOGIC_VERSION };
    case 'setCode':
      if (!isTerm_(body.term) || !isId_(body.publicId) || !isHex64_(body.codeHash)) return { ok: false, error: 'bad-request' };
      store.upsertStudent({ term: body.term, publicId: body.publicId, codeHash: body.codeHash, updatedAt: nowIso });
      return { ok: true };
    case 'revoke':
      if (!isTerm_(body.term) || !isId_(body.publicId)) return { ok: false, error: 'bad-request' };
      store.upsertStudent({ term: body.term, publicId: body.publicId, codeHash: '', updatedAt: nowIso });
      return { ok: true };
    case 'pushStatus': {
      var a = body.assignment || {};
      if (!isTerm_(body.term) || !isId_(a.id) || typeof a.name !== 'string' || !Array.isArray(body.rows)) return { ok: false, error: 'bad-request' };
      var rows = [];
      for (var i = 0; i < body.rows.length; i++) {
        var r = body.rows[i];
        var answers = cleanAnswers_(r && r.answers);
        if (!r || !isId_(r.publicId) || typeof r.status !== 'string' || answers === null) return { ok: false, error: 'bad-request' };
        rows.push({
          term: body.term, publicId: r.publicId, assignmentId: a.id, assignmentName: String(a.name).slice(0, 100),
          assignedOn: String(a.assignedOn || ''), status: String(r.status).slice(0, 30), updatedAt: String(r.updatedAt || nowIso),
          answers: answers
        });
      }
      // 이 과제의 현황만 바꾼다. 조회코드(students)는 건드리지 않는다.
      store.replaceStatus(body.term, a.id, rows);
      return { ok: true, count: rows.length };
    }
    case 'removeAssignment':
      if (!isTerm_(body.term) || !isId_(body.assignmentId)) return { ok: false, error: 'bad-request' };
      store.replaceStatus(body.term, body.assignmentId, []);
      return { ok: true };
    case 'setLayout': {
      // 학생 페이지에 보일 과제와 순서(교사가 앱에서 정함). 그 학기의 설정을 통째로 바꾼다.
      if (!isTerm_(body.term) || !Array.isArray(body.items)) return { ok: false, error: 'bad-request' };
      var items = [];
      for (var j = 0; j < body.items.length; j++) {
        var it = body.items[j];
        if (!it || !isId_(it.assignmentId) || typeof it.position !== 'number' || it.position < 0 || it.position % 1 !== 0 || typeof it.visible !== 'boolean')
          return { ok: false, error: 'bad-request' };
        items.push({ term: body.term, assignmentId: it.assignmentId, position: it.position, visible: it.visible });
      }
      store.replaceLayout(body.term, items);
      return { ok: true, count: items.length };
    }
    default:
      return { ok: false, error: 'unknown-action' };
  }
}

/**
 * 학생 조회: 링크 해시로 학생을 찾아 그 학기의 과제(교사가 정한 순서, 숨긴 과제 제외)·제출 상태·갱신 시각·답을 돌려준다.
 * 찾지 못하면 null(학번이 틀렸거나 무효·폐기·갱신된 코드).
 */
function lookup_(codeHash, store) {
  if (!isHex64_(codeHash)) return null;
  var student = store.findStudentByHash(codeHash);
  if (!student || !student.codeHash) return null;
  var layout = store.layoutFor ? store.layoutFor(student.term) : {};
  // 교사가 한 번이라도 반영했으면('*' 표시) 반영한 목록에 없는 과제(지운 과제 등)는 보이지 않는다.
  var defined = !!layout['*'];
  var rows = store.statusFor(student.term, student.publicId).filter(function (r) {
    var l = layout[r.assignmentId];
    return l ? l.visible : !defined;
  });
  rows.sort(function (x, y) {
    var lx = layout[x.assignmentId], ly = layout[y.assignmentId];
    if (lx && ly && lx.position !== ly.position) return lx.position - ly.position;
    if (lx && !ly) return -1;
    if (!lx && ly) return 1;
    return String(x.assignedOn).localeCompare(String(y.assignedOn)) || String(x.assignmentName).localeCompare(String(y.assignmentName));
  });
  return {
    term: student.term,
    items: rows.map(function (r) { return { name: r.assignmentName, status: r.status, updatedAt: r.updatedAt, answers: r.answers || [] }; })
  };
}

function escapeHtml_(s) {
  return String(s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; });
}

/** 교사 앱과 같은 색: 남색·파란 강조·흰 카드. */
var PAGE_STYLE =
  'body{margin:0;background:#f2f5f8;color:#181c1e;font-family:"Malgun Gothic","Apple SD Gothic Neo","Noto Sans KR",sans-serif;font-size:15px}' +
  'header{background:#12304f;color:#fff;padding:18px 20px}header h1{margin:0;font-size:18px}header p{margin:4px 0 0;font-size:12.5px;color:rgba(255,255,255,.7)}' +
  'main{max-width:640px;margin:0 auto;padding:16px}.card{background:#fff;border:1px solid #e2e8f0;border-radius:8px;padding:6px 16px;box-shadow:0 4px 12px rgba(18,48,79,.05)}' +
  'form{display:flex;gap:8px;align-items:center;padding:14px 0}label{font-weight:600}input{flex:1;min-width:0;font-size:16px;padding:9px 10px;border:1.5px solid #e2e8f0;border-radius:6px}' +
  'button{font-size:15px;font-weight:600;padding:9px 16px;border:0;border-radius:6px;background:#3b7dd8;color:#fff}button:disabled{background:#cbd5e1}' +
  'table{width:100%;border-collapse:collapse}th{font-size:12.5px;color:#74777e;text-align:left;font-weight:600;padding:10px 0 6px;border-bottom:1px solid #e2e8f0}' +
  'td{padding:12px 0;border-bottom:1px solid #e2e8f0;vertical-align:top}tr:last-child td{border-bottom:0}.name{font-weight:600}.st{text-align:right;white-space:nowrap}' +
  '.chip{padding:2px 10px;border-radius:6px;font-size:12.5px;font-weight:700;border:1px solid}.ok{background:rgba(16,185,129,.1);color:#047857;border-color:rgba(16,185,129,.35)}' +
  '.no{background:rgba(239,68,68,.08);color:#c53030;border-color:rgba(239,68,68,.3)}.wait{background:rgba(59,125,216,.1);color:#2f68b3;border-color:rgba(59,125,216,.3)}' +
  '.time{display:block;font-size:12px;color:#74777e;margin-top:4px}details{margin-top:8px;font-weight:400}summary{cursor:pointer;color:#2f68b3;font-size:13.5px}' +
  'dl{margin:8px 0 0;padding:10px 12px;background:#f8fafc;border-radius:6px}dt{font-size:12.5px;color:#74777e;margin-top:8px}dt:first-child{margin-top:0}' +
  'dd{margin:2px 0 0;white-space:pre-wrap;word-break:break-word}.hint{font-size:12.5px;color:#74777e;margin:8px 0 0}.empty{padding:16px 0;color:#74777e}.msg{padding:0 0 12px;color:#c53030}';

/** 학번 입력 화면. 학번은 주소에 넣지 않고 google.script.run으로 보낸다. 매번 묻는다(기기에 기억하지 않음). */
function renderForm_(code) {
  var safeCode = JSON.stringify(String(code)).replace(/</g, '\\u003c');
  return '<!doctype html><html lang="ko"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">' +
    '<title>과제 제출 현황</title><style>' + PAGE_STYLE + '</style></head><body>' +
    '<header><h1>과제 제출 현황</h1><p id="term">학번을 넣으면 내 과제의 제출 여부와 내가 쓴 답을 볼 수 있습니다.</p></header>' +
    '<main><div class="card" id="box"><form id="f"><label for="n">학번</label>' +
    '<input id="n" inputmode="numeric" autocomplete="off" maxlength="20" required><button id="b" type="submit">확인</button></form>' +
    '<p class="msg" id="m" hidden></p></div></main>' +
    '<script>(function(){var code=' + safeCode + ';var f=document.getElementById("f"),n=document.getElementById("n"),b=document.getElementById("b"),m=document.getElementById("m");' +
    'f.addEventListener("submit",function(e){e.preventDefault();b.disabled=true;m.hidden=true;' +
    'google.script.run.withSuccessHandler(function(r){b.disabled=false;if(!r){m.textContent="학번이 맞지 않거나 더 이상 쓸 수 없는 링크입니다. 다시 확인하거나 선생님께 새 링크를 받으세요.";m.hidden=false;return;}' +
    'document.getElementById("term").textContent=r.term;document.getElementById("box").innerHTML=r.html;})' +
    '.withFailureHandler(function(){b.disabled=false;m.textContent="잠시 뒤 다시 시도하세요.";m.hidden=false;}).view(code,n.value);});})();</script>' +
    '</body></html>';
}

/** 학번이 맞았을 때 보여 줄 내용: 학기와 카드 안 HTML. 과제는 세로로, 제출 여부는 옆 칸, 답은 펼쳐 본다. */
function renderResult_(result) {
  if (!result) return null;
  var parts = result.term.split('-');
  var term = parts[0] + '학년도 ' + parts[1] + '학기';
  if (result.items.length === 0) return { term: term, html: '<p class="empty">아직 등록된 과제가 없습니다.</p>' };
  var html = '<table><thead><tr><th>과제</th><th class="st">제출 여부</th></tr></thead><tbody>';
  for (var i = 0; i < result.items.length; i++) {
    var it = result.items[i];
    var cls = it.status === '제출' ? 'ok' : it.status === '미제출' ? 'no' : 'wait';
    html += '<tr><td class="name">' + escapeHtml_(it.name);
    if (it.answers && it.answers.length > 0) {
      html += '<details><summary>내가 쓴 답 보기 (OCR 결과)</summary><dl>';
      for (var j = 0; j < it.answers.length; j++)
        html += '<dt>' + escapeHtml_(it.answers[j].q) + '</dt><dd>' + escapeHtml_(it.answers[j].a) + '</dd>';
      html += '</dl><p class="hint">잘못 읽은 곳이 있으면 선생님께 알려 주세요.</p></details>';
    }
    html += '</td><td class="st"><span class="chip ' + cls + '">' + escapeHtml_(it.status) + '</span>' +
      '<span class="time">' + escapeHtml_(String(it.updatedAt).replace('T', ' ').slice(0, 16)) + '</span></td></tr>';
  }
  return { term: term, html: html + '</tbody></table>' };
}

if (typeof module !== 'undefined') module.exports = {
  handlePost: handlePost_, lookup: lookup_, renderForm: renderForm_, renderResult: renderResult_, normNumber: normNumber_,
  linkText: linkText_, safeEqual_: safeEqual_
};
