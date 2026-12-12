# Student lookup page: student number check, answers, teacher layout, teacher status table

## Why

Students should check that OCR read their answers correctly, from the link they already have. The teacher wants to
choose which assignments the page shows and in what order, and wants one table of who submitted what. Student identity
must not go online.

## Decisions (teacher)

- Student page: no student number or name shown anywhere. Every visit asks for the student number; the page opens only
  when it matches. No lockout; a wrong number waits 2 seconds before answering (my call, teacher accepted).
- Student page layout: assignments go down the page (one row each) with the submission status beside them. Each
  submitted assignment with chosen questions has a "내가 쓴 답 보기" toggle that shows question → answer.
- The teacher hides assignments and changes their order in the app (step 9).
- Teacher status table (students across, assignments down) lives in the app only.

## Approach

One sensible way, building on the existing pieces: private Google sheet as the copy for the page, the pasted Apps Script
as the reader, the app as the source of truth.

Rejected: answers only during a check period (teacher chose always-on with a student number check); a student-number
hash in the sheet (a 4–5 digit space is guessable, so that is the student number in disguise); remembering the check on
the device (teacher chose asking every time).

## Design

### Link check without the student number online

- The sheet's `codeHash` becomes `SHA-256(code + "\n" + normalized student number)`, hex. The code is the existing
  128-bit random lookup code, so the hash reveals nothing about the student number without the code.
- Normalized student number: trim, remove spaces and hyphens, drop leading zeros (`"0101"`, `"101"`, `"01-01"` match).
  App and script use the same rule.
- `doGet(k)` only shows a student number form; no sheet read. The form calls `google.script.run.view(k, number)`;
  `view` returns the page body or a failure after `Utilities.sleep(2000)`. The number never goes in a URL.
- Links issued before this change used `SHA-256(code)` and stop opening. The app records a link scheme per code
  (`lookup_codes.link_version`, 2 for the new hash); older codes show as "다시 발급 필요" and count as not active.

### Answers

- Pushed with [이 과제의 제출 현황 전송]. Only for assignments with chosen questions, only for a final submission
  (`ResultExport.Final`), labels in the assignment's question order, answers from `SubmissionInfo.FinalAnswers()`
  (teacher edits win). No full text.
- Stored as a JSON array `[{q, a}]` in a new 8th `answers` column of the `status` sheet. Each answer is cut at 2,000
  characters and the cell at 40,000.

### Layout

- App table `lookup_layout (school_year, semester, assignment_id, position, visible)`. Assignments without a row are
  visible and sort after the ordered ones by assigned date, then name.
- Step 9 section "학생 페이지에 보일 과제": every assignment of the term with a [보이기] checkbox and ↑/↓ buttons, plus
  [학생 페이지에 반영] which sends `setLayout {term, items: [{assignmentId, position, visible}]}`.
- The script keeps a `layout` sheet (term, assignmentId, position, visible), replaces the term's rows on each
  `setLayout`, and `lookup_` filters hidden assignments and sorts by position, then assigned date, then name.

### Teacher status table

- Step 9 last section "제출 현황표": class picker (the step's existing class), a grid with one row per assignment of the
  term (layout order, hidden ones included and marked) and one column per student (`번호 이름`). Cells: 제출 ○,
  확인 중 …, 미제출 ✕, blank when the student is not a target. Read from the local DB only.

### Protocol

- `LOGIC_VERSION` 3; the app asks for a code update when it sees an older version. `setLayout` is a new action;
  `pushStatus` rows gain `answers`.

### Docs

- Guide step 9 and "학생 조회 처음 설정": student number check, answers, layout, status table, reissue after update.
- Privacy policy: answers to the chosen questions now go to the sheet; the student number is used only inside a hash
  together with the random code; the student page shows status and answers after the student number check.

## Non-goals

- No lockout, no device memory, no identity on the page, no answers for assignments without chosen questions.
- No teacher web page; no export of the status table.

## Testing

- Node: number check (match, normalized forms, wrong number), layout ordering and hiding, answers rendering and escaping,
  schema upgrade of an existing 7-column status sheet.
- xUnit: link hash, link version, push payload with answers, layout persistence and payload, status table cells.
- Live: clasp deployment, issue, push with answers, `view` with right and wrong numbers.
