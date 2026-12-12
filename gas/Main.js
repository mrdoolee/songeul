/**
 * 시트·속성 어댑터와 웹 앱 진입점. 교사 소유 비공개 스프레드시트 하나를 만들어 쓴다.
 * 교사는 손글 앱의 [코드 복사]로 이 파일(Logic.js와 합친 것)을 받아 새 Apps Script 프로젝트에 붙여 넣고
 * 웹 앱으로 배포한다. 교사 토큰은 앱이 만들어 아래 자리에 채워 넣는다. 시트는 첫 교사 요청 때 만든다.
 */

var TEACHER_TOKEN = '__SONGEUL_TEACHER_TOKEN__';
var PROP_SHEET = 'SHEET_ID';

/** 시트마다 첫 줄(머리글). status의 answers와 layout 시트는 나중에 더했다(예전 시트에는 없을 수 있다). */
var HEADERS = {
  students: ['term', 'publicId', 'codeHash', 'updatedAt'],
  status: ['term', 'publicId', 'assignmentId', 'assignmentName', 'assignedOn', 'status', 'updatedAt', 'answers'],
  layout: ['term', 'assignmentId', 'position', 'visible']
};

/** 앱이 채워 넣은 교사 토큰. 자리표시가 그대로면(앱을 거치지 않은 코드) null. */
function teacherToken_() {
  return /^[A-Za-z0-9_-]{32,64}$/.test(TEACHER_TOKEN) ? TEACHER_TOKEN : null;
}

/** 이름의 시트. 스프레드시트가 아직 없으면 create일 때만 만들고, 아니면 null. */
function sheet_(name, create) {
  var props = PropertiesService.getScriptProperties();
  var id = props.getProperty(PROP_SHEET);
  if (!id) {
    if (!create) return null;
    var ss = SpreadsheetApp.create('손글 제출 현황 (비공개)');
    ss.getSheets()[0].setName('students').appendRow(HEADERS.students);
    ss.insertSheet('status').appendRow(HEADERS.status);
    props.setProperty(PROP_SHEET, ss.getId());
    id = ss.getId();
  }
  var book = SpreadsheetApp.openById(id);
  var sh = book.getSheetByName(name);
  if (!sh && create) {
    sh = book.insertSheet(name);
    sh.appendRow(HEADERS[name]);
  }
  return sh;
}

/** 시트 한 줄을 너비 width에 맞춘다(예전 시트의 짧은 줄은 빈 칸으로 채운다). */
function pad_(row, width) {
  var out = row.slice(0, width);
  while (out.length < width) out.push('');
  return out;
}

/** 표 전체를 텍스트 서식으로 한 번에 쓴다. 남는 옛 행은 빈 칸으로 채운다(중간에 실패해도 표가 비거나 섞이지 않게). */
function writeAll_(sh, rows, oldCount, width) {
  var total = Math.max(rows.length, oldCount);
  var blank = pad_([], width);
  while (rows.length < total) rows.push(blank.slice());
  if (sh.getMaxRows() < total) sh.insertRowsAfter(sh.getMaxRows(), total - sh.getMaxRows());
  sh.getRange(1, 1, total, width).setNumberFormat('@').setValues(rows);
}

var sheetTimeZone = null;

/** 스프레드시트의 시간대(예전에 날짜로 바뀐 학기를 시트가 저장한 날짜 그대로 읽으려고). 한 번 실행에 한 번만 연다. */
function sheetTimeZone_() {
  if (sheetTimeZone === null) {
    var id = PropertiesService.getScriptProperties().getProperty(PROP_SHEET);
    sheetTimeZone = id ? SpreadsheetApp.openById(id).getSpreadsheetTimeZone() : 'Asia/Seoul';
  }
  return sheetTimeZone;
}

/** 시트가 없을 때(아직 교사 요청 전) 읽기는 빈 값으로 본다. */
function values_(name) {
  var sh = sheet_(name, false);
  return sh ? sh.getDataRange().getValues() : [[]];
}

function sheetStore_() {
  return {
    ensure: function () { sheet_('students', true); },
    upsertStudent: function (s) {
      var sh = sheet_('students', true);
      var values = sh.getDataRange().getValues();
      var rows = [];
      // 예전 코드가 학기를 날짜로 바꿔 같은 학생 행을 여러 개 만들었을 수 있어, 맞는 행을 모두 바꾼다
      // (하나만 바꾸면 폐기한 예전 코드가 남은 행으로 다시 열린다).
      for (var i = 1; i < values.length; i++)
        if (text_(values[i][0]) === s.term && text_(values[i][1]) === s.publicId) rows.push(i + 1);
      if (rows.length === 0) rows.push(values.length + 1);
      var last = rows[rows.length - 1];
      if (sh.getMaxRows() < last) sh.insertRowsAfter(sh.getMaxRows(), last - sh.getMaxRows());
      // 텍스트 서식으로 쓴다(그냥 쓰면 시트가 '2026-1' 같은 학기를 날짜로 바꾼다).
      var line = [s.term, s.publicId, s.codeHash, s.updatedAt].map(literal_);
      for (var j = 0; j < rows.length; j++) sh.getRange(rows[j], 1, 1, 4).setNumberFormat('@').setValues([line]);
    },
    findStudentByHash: function (hash) {
      var values = values_('students');
      // 학생(학기·무작위 ID)마다 마지막 행만 현재 코드다. 예전 코드는 갱신·폐기 때 행을 덧붙였으므로
      // 앞쪽 행의 해시(폐기·갱신 전 코드)로는 열리지 않게 한다.
      var latest = {};
      for (var i = 1; i < values.length; i++) latest[text_(values[i][0]) + '|' + text_(values[i][1])] = i;
      for (var key in latest) {
        var row = values[latest[key]];
        if (text_(row[2]) === hash) return { term: text_(row[0]), publicId: text_(row[1]), codeHash: text_(row[2]) };
      }
      return null;
    },
    replaceStatus: function (term, assignmentId, rows) {
      var sh = sheet_('status', true);
      var values = sh.getDataRange().getValues();
      var width = HEADERS.status.length;
      var keep = [HEADERS.status.slice()];
      for (var i = 1; i < values.length; i++)
        if (values[i][0] !== '' && !(values[i][0] === term && values[i][2] === assignmentId)) keep.push(pad_(values[i].map(literal_), width));
      for (var j = 0; j < rows.length; j++) {
        var r = rows[j];
        var answers = r.answers && r.answers.length > 0 ? JSON.stringify(r.answers) : '';
        keep.push([r.term, r.publicId, r.assignmentId, r.assignmentName, r.assignedOn, r.status, r.updatedAt].map(literal_).concat([answers]));
      }
      writeAll_(sh, keep, values.length, width);
    },
    statusFor: function (term, publicId) {
      var values = values_('status');
      var out = [];
      for (var i = 1; i < values.length; i++)
        if (values[i][0] === term && values[i][1] === publicId)
          out.push({ assignmentId: values[i][2], assignmentName: values[i][3], assignedOn: values[i][4], status: values[i][5], updatedAt: values[i][6],
            answers: parseAnswers_(values[i][7]) });
      return out;
    },
    replaceLayout: function (term, items) {
      var sh = sheet_('layout', true);
      var values = sh.getDataRange().getValues();
      var keep = [HEADERS.layout.slice()];
      for (var i = 1; i < values.length; i++)
        if (values[i][0] !== '' && values[i][0] !== term) keep.push(pad_(values[i].map(String), 4));
      // '*' 줄은 이 학기 설정을 반영했다는 표시: 이 뒤로는 목록에 없는 과제를 숨긴다.
      keep.push([term, '*', '-1', 'false']);
      for (var j = 0; j < items.length; j++)
        keep.push([items[j].term, items[j].assignmentId, String(items[j].position), items[j].visible ? 'true' : 'false']);
      writeAll_(sh, keep, values.length, 4);
    },
    layoutFor: function (term) {
      var values = values_('layout');
      var out = {};
      for (var i = 1; i < values.length; i++)
        if (values[i][0] === term) out[values[i][1]] = { position: Number(values[i][2]), visible: String(values[i][3]) === 'true' };
      return out;
    }
  };
}

/** status 시트의 답 칸(JSON). 비었거나 읽지 못하면 빈 목록. */
function parseAnswers_(v) {
  if (!v) return [];
  try {
    var list = JSON.parse(String(v));
    return Array.isArray(list) ? list : [];
  } catch (err) {
    return [];
  }
}

/** 시트 칸 값을 글로. 예전에 날짜로 바뀌어 저장된 학기('2026-1' → 2026년 1월)는 학기 글로 되돌린다. */
function text_(v) {
  if (Object.prototype.toString.call(v) === '[object Date]') return Utilities.formatDate(v, sheetTimeZone_(), 'yyyy-M');
  return String(v);
}

/** 시트가 수식으로 해석하지 않도록 =, +, -, @로 시작하는 글은 작은따옴표를 붙인다. */
function literal_(v) {
  var s = String(v);
  return /^[=+\-@]/.test(s) ? "'" + s : s;
}

function hashCode_(code) {
  var bytes = Utilities.computeDigest(Utilities.DigestAlgorithm.SHA_256, code, Utilities.Charset.UTF_8);
  return bytes.map(function (b) { return ((b + 256) % 256).toString(16); }).map(function (h) { return h.length === 1 ? '0' + h : h; }).join('');
}

function doGet(e) {
  // 'c'는 Apps Script가 예약한 매개변수라 'k'를 쓴다. 이 화면은 학번만 묻고 시트를 읽지 않는다.
  var code = e && e.parameter && e.parameter.k ? String(e.parameter.k) : '';
  return HtmlService.createHtmlOutput(renderForm_(/^[A-Za-z0-9_-]{16,64}$/.test(code) ? code : ''))
    .setTitle('과제 제출 현황')
    .addMetaTag('viewport', 'width=device-width, initial-scale=1');
}

/**
 * 학번 확인 뒤 학생 화면(google.script.run으로 부른다). 링크와 학번이 함께 맞아야 열린다.
 * 틀리면 2초 기다렸다가 null(학번을 마구 넣어 보는 시도를 늦춘다). 링크가 무효인지 학번이 틀렸는지는 알리지 않는다.
 */
function view(code, number) {
  code = String(code || '');
  var result = /^[A-Za-z0-9_-]{16,64}$/.test(code) && normNumber_(number) ? lookup_(hashCode_(linkText_(code, number)), sheetStore_()) : null;
  if (!result) {
    Utilities.sleep(2000);
    return null;
  }
  return renderResult_(result);
}

/**
 * 앱이 새 웹 앱 주소에 토큰을 보내기 전에, 이 코드가 같은 교사 토큰을 가졌는지 확인한다.
 * 토큰 없이 받은 임의 값(nonce)에 토큰으로 만든 HMAC-SHA256을 돌려준다(토큰 자체는 오가지 않는다).
 */
function hello_(body) {
  var token = teacherToken_();
  if (!token) return { ok: false, error: 'not-configured' };
  var nonce = String(body.nonce || '');
  if (!/^[A-Za-z0-9_-]{16,64}$/.test(nonce)) return { ok: false, error: 'bad-request' };
  var bytes = Utilities.computeHmacSha256Signature(nonce, token);
  var proof = bytes.map(function (b) { return ((b + 256) % 256).toString(16); }).map(function (h) { return h.length === 1 ? '0' + h : h; }).join('');
  return { ok: true, version: LOGIC_VERSION, proof: proof };
}

function doPost(e) {
  var body = null;
  try { body = JSON.parse(e.postData.contents); } catch (err) { body = null; }
  // 연결 확인(hello)과 토큰이 틀린 요청은 잠그지 않고 바로 답한다. 익명 요청이 교사 전송의 잠금을 붙잡지 못하게 한다.
  if (body && body.action === 'hello') return json_(hello_(body));
  var token = teacherToken_();
  if (!token) return json_({ ok: false, error: 'not-configured' });
  if (!body || typeof body.token !== 'string' || !safeEqual_(body.token, token)) return json_({ ok: false, error: 'unauthorized' });
  var lock = LockService.getScriptLock();
  lock.waitLock(20000);
  try {
    var result = handlePost_(body, token, sheetStore_(), new Date().toISOString());
    SpreadsheetApp.flush();
    return json_(result);
  } finally {
    lock.releaseLock();
  }
}

function json_(result) {
  return ContentService.createTextOutput(JSON.stringify(result)).setMimeType(ContentService.MimeType.JSON);
}
