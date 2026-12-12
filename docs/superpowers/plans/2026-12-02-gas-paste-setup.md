# Student lookup paste setup Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A teacher sets up step 9 (학생 조회) by copying a script from the app, pasting it into a new Apps Script project, deploying it and pasting the URL back. No Node, clasp, `setup()` or token copy.

**Architecture:** `gas/Logic.js` and `gas/Main.js` stay the sources. The Infrastructure project embeds both and builds one paste-ready file with the teacher token filled in. The script creates its private sheet on the first authorized request. The step 9 view model gains [코드 복사] and [Apps Script 열기] and loses the token box.

**Tech Stack:** .NET 10 WPF (CommunityToolkit.Mvvm), xUnit, Google Apps Script V8, Node `node:test`, clasp 3.4.1 for the real test.

**Spec:** `docs/superpowers/specs/2026-12-02-gas-paste-setup-design.md`

## Global Constraints

- Placeholder string in `Main.js`: `__SONGEUL_TEACHER_TOKEN__`.
- `LOGIC_VERSION` = 2; C# `GasScript.Version` = 2 and must equal it (test).
- Teacher token: 32 random bytes, base64url without padding (43 chars).
- Editor link: `https://script.new`.
- Script scopes: only `spreadsheets` (no `Session` use).
- Secret keys stay `gas-webapp-url` and `gas-teacher-token`.
- UI copy in Korean, matching the existing tone (합니다체).

## Review Focus

- Teacher pastes the code, then presses [코드 복사] again later: the same token must come back (test in Task 3).
- Teacher pastes the URL with spaces or a trailing slash: still accepted as today (existing `IsWebAppUrl` tests).
- Web app deployed with access "only me": the response is a Google login page; the error must say to set access to 모든 사용자 (test in Task 3 through `GasClient` message mapping already present; check the text).
- Old script (version 1) still deployed: connection succeeds but the app says to update the code (test in Task 3).
- A student opens a link before any teacher request created the sheet: lookup page says the link is invalid instead of crashing (Node bundle test in Task 1).

---

### Task 1: Apps Script without setup()

**Files:**
- Modify: `gas/Main.js`, `gas/Logic.js` (`LOGIC_VERSION = 2`), `gas/appsscript.json` (drop `oauthScopes` and the email scope)
- Test: `gas/test/bundle.test.js`

**Interfaces:**
- Produces: `Main.js` line `var TEACHER_TOKEN = '__SONGEUL_TEACHER_TOKEN__';`; `doPost` uses it; `sheet_(name, create)` creates the spreadsheet (students/status headers as today) when `create` is true and no `SHEET_ID` property exists, otherwise returns null when missing.

- [ ] **Step 1: Write `bundle.test.js`**: read Logic.js + Main.js, replace placeholder with `'tok-abcdefghijklmnopqrstu'`, run in `vm` with fakes for `PropertiesService`, `SpreadsheetApp` (in-memory sheets with `getDataRange().getValues()`, `appendRow`, `getRange().setValues/setNumberFormat`, `insertRowsAfter`, `getMaxRows`), `LockService`, `ContentService`, `HtmlService`, `Utilities.computeDigest`. Assertions: `doGet({parameter:{k:'x'.repeat(20)}})` before any post renders the invalid-link text; `doPost` ping with wrong token → `unauthorized` and no spreadsheet created; ping with right token → `{ok:true, version:2}` and a spreadsheet exists; setCode + pushStatus then `doGet` with the code shows the assignment name; a bundle whose placeholder was not replaced answers `not-configured`.
- [ ] **Step 2: Run `node --test gas/test`**: bundle test fails.
- [ ] **Step 3: Change `Main.js`**: remove `setup`, `rotateToken`, `requireOwner_`, `PROP_TOKEN`; token = constant unless it still equals the placeholder (then null so `handlePost_` answers `not-configured`).
- [ ] **Step 4: Run `node --test gas/test`**: all pass.
- [ ] **Step 5: Commit** `feat(gas): paste-ready script without setup()`.

### Task 2: Script bundle in the app

**Files:**
- Create: `src/Songeul.Infrastructure/Lookup/GasScript.cs`
- Modify: `src/Songeul.Infrastructure/Songeul.Infrastructure.csproj` (`EmbeddedResource` for `..\..\gas\Logic.js` and `..\..\gas\Main.js` with `LogicalName` `Songeul.Gas.Logic.js` / `Songeul.Gas.Main.js`)
- Test: `tests/Songeul.Infrastructure.Tests/Lookup/GasScriptTests.cs`

**Interfaces:**
- Produces: `public static class GasScript { public const int Version = 2; public static string Build(string token); public static string NewToken(); public const string EditorUrl = "https://script.new"; }`. `Build` throws `ArgumentException` for a token not matching `^[A-Za-z0-9_-]{32,64}$`.

- [ ] **Step 1: Tests**: `Build` output contains `function doPost`, `function handlePost_`, the token once, no placeholder; `Version` equals the number in `var LOGIC_VERSION = N;` of the embedded Logic.js; `NewToken()` is 43 chars base64url and two calls differ; `Build("bad token")` throws.
- [ ] **Step 2: Run** `dotnet test tests/Songeul.Infrastructure.Tests --filter GasScript`: fails to compile.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** same filter: passes.
- [ ] **Step 5: Commit** `feat(lookup): build paste-ready Apps Script in the app`.

### Task 3: Step 9 connection screen

**Files:**
- Modify: `src/Songeul.App/ViewModels/StudentLookupViewModel.cs`, `src/Songeul.App/Views/StudentLookupView.xaml`, `src/Songeul.Infrastructure/Lookup/StudentLookup.cs` (error text for `unauthorized`/`not-configured`)
- Test: `tests/Songeul.App.Tests/StudentLookupTests.cs`

**Interfaces:**
- Consumes: `GasScript.Build`, `GasScript.NewToken`, `GasScript.Version`, `GasScript.EditorUrl`.
- Produces: commands `CopyCodeCommand`, `OpenEditorCommand`; `TokenInput` removed; `SaveSettingsCommand` uses the stored token.

- [ ] **Step 1: Tests**: `Copy_code_makes_token_once` (first copy stores a token and copies `GasScript.Build(token)`, second copy reuses it); `Open_editor_opens_script_new`; `Save_without_copied_code_asks_to_copy_first` (no token → message mentions 코드 복사, no request sent); `Old_script_version_asks_to_update` (FakeGas returns version 1 → ConnectionText mentions 새 버전); existing `Wrong_token_is_reported` now expects text about pasting the code again.
- [ ] **Step 2: Run** `dotnet test tests/Songeul.App.Tests --filter StudentLookup`: fails.
- [ ] **Step 3: Implement** view model; ping result version read from `Body["version"]`. XAML ① section: numbered instructions (copy, open, paste+save, deploy as web app with 액세스 모든 사용자, unverified-app path [고급] → […(으)로 이동] → [허용], copy 웹 앱 URL), URL box, [연결 확인]; a hint about school Workspace accounts.
- [ ] **Step 4: Run** the filter: passes.
- [ ] **Step 5: Commit** `feat(lookup): set up student lookup by pasting code`.

### Task 4: Rounded-rectangle buttons

**Files:** Modify `src/Songeul.App/Themes/Theme.xaml` (button template `CornerRadius` 10 → 6).

- [ ] **Step 1:** Change, build, run the app and screenshot step 1 to check the look.
- [ ] **Step 2: Commit** `style: rounded-rectangle buttons`.

### Task 5: Package, scripts, docs

**Files:**
- Modify: `scripts/package.ps1` (drop gas folder, deploy-gas.ps1, 학생조회-배포.cmd), `scripts/deploy-gas.ps1` (developer test deploy: takes `-Token`, writes the bundle `Code.js` + manifest into a temp dir with `.clasp.json`, pushes and deploys), `README.md`, `docs/guide/사용 안내.md` (학생 조회 처음 설정, 9단계 text), `docs/privacy-policy.md` (setup lines), `AGENTS.md` unchanged.
- Add: app icon files already generated.

- [ ] **Step 1:** Edit and commit `docs: paste setup for student lookup`.

### Task 6: Real test and package

- [ ] **Step 1:** `scripts/deploy-gas.ps1 -Token <test token>` into a test project; approve the web app once in Chrome; run ping, setCode, pushStatus over HTTP and open the lookup link.
- [ ] **Step 2:** Full `dotnet test`, `node --test gas/test`, `scripts/package.ps1`.
- [ ] **Step 3:** Codex review of the branch, fix, merge to main.
