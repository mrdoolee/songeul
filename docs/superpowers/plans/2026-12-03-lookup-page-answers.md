# Lookup page answers Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Student number check, answers on the student page, teacher-set assignment order/visibility, and an in-app status table.

**Spec:** `docs/superpowers/specs/2026-12-03-lookup-page-answers-design.md`

## Global Constraints

- Hash: `SHA-256(code + "\n" + norm(number))` lowercase hex; `norm` = trim, drop spaces and `-`, strip leading `0`s (empty stays empty).
- `LOGIC_VERSION` = `GasScript.Version` = 3.
- Wrong number: `Utilities.sleep(2000)`.
- Answers: chosen questions only, final submissions only, 2,000 chars per answer, 40,000 per cell.

## Review Focus

- An existing status sheet with 7 columns gets the `answers` header without losing rows (Node test, Task 1).
- `"0101"` vs `"101"` vs `" 01-01 "` all open the same link (Node + xUnit, Tasks 1–2).
- Answer text with `<script>` is escaped on the page (Node, Task 1).
- Links issued before the change show "다시 발급 필요" and are not printed on QR cards (xUnit, Task 2).
- An assignment deleted locally but still in the layout does not break `setLayout` (xUnit, Task 3).

### Task 1: Script (gas/Logic.js, gas/Main.js, gas/test)
- `normNumber_`, `linkHash_(code, number)`; `lookup_(codeHash, store)` unchanged signature; `view(k, number)` public in Main.js.
- `handlePost_`: `setLayout`, `pushStatus` rows accept `answers` (array of `{q, a}` strings, cut to limits).
- Store: `layout` sheet, `answers` column, `layoutFor(term)`.
- `renderPage_` → `renderForm_(k)` (form page) and `renderResult_(result)` (rows + details/summary for answers).
- Tests first, then code. Commit.

### Task 2: App link hash and version (Infrastructure)
- `LookupRepository.LinkHash(string code, string studentNumber)`, `NormalizeNumber(string)`; migration adds `lookup_codes.link_version INTEGER NOT NULL DEFAULT 1`; `SaveCode` writes 2; `LookupCode.LinkVersion`; `ActiveFor` requires 2; state text "다시 발급 필요".
- `IssueAsync` sends `LinkHash(code, student.StudentNumber)`.
- Commit.

### Task 3: Answers and layout (Infrastructure + App)
- `StatusRow` gains `IReadOnlyList<(string Q, string A)> Answers`; `PushStatusAsync` sends them; payload hash includes them.
- `LookupLayoutRepository` (new file `Storage/LookupLayoutRepository.cs`): `Load(Term) -> IReadOnlyList<LayoutItem>`, `Save(Term, IReadOnlyList<LayoutItem>)`; `LayoutItem(Guid AssignmentId, int Position, bool Visible)`; migration creates `lookup_layout`.
- `StudentLookupService.PushLayoutAsync(url, token, term, items)`.
- VM: `LayoutRows` (assignment name, date, visible), `MoveUp/MoveDown/PushLayout` commands; XAML section.
- Commit.

### Task 4: Status table (App)
- VM `StatusTable` (`DataView`) rebuilt on term/class/assignment change; XAML DataGrid with generated columns, header from `DataColumn.Caption`.
- Commit.

### Task 5: Docs, live test, package
- Guide, privacy policy, LiveGasTests updated; clasp deploy; full tests; Codex review; merge; package.
