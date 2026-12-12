# Student lookup setup by pasting code (no Node, no clasp)

## Why

Step 9 (학생 조회) needs an Apps Script web app in the teacher's own Google account. Today a teacher must install
Node.js and clasp, run `clasp login`, run `학생조회-배포.cmd`, open the editor, run `setup()` and copy a token out of
the log. The author could not follow it; teachers who receive Setup.exe will stop at step one.

Goal: a teacher with only a browser and a Google account finishes setup in about five minutes from inside the app.

## Approaches (teacher picked 1)

1. **Paste code (picked).** The app copies a single-file script with the teacher token already filled in. The teacher
   opens a new Apps Script project, pastes, deploys as a web app and pastes the URL back. No terminal, no `setup()`, no
   token copy. The script ships inside the app, so app updates carry script updates.
2. Template copy link. Needs a shared project in someone's Drive kept alive, and still needs `setup()` and a token copy.
3. App deploys through the Apps Script API with an in-app Google sign-in. Needs a registered, verified Google Cloud
   OAuth client and the teacher must still enable the Apps Script API. Too heavy.

## Design

- **One script file.** `gas/Logic.js` + `gas/Main.js` stay the sources (Node tests keep using `Logic.js`). The app
  embeds both and builds `Logic.js + Main.js` with the token placeholder in `Main.js` replaced.
- **Token.** The app makes the teacher token (random, 32 bytes, URL-safe) the first time the teacher presses
  [코드 복사] and keeps it in the encrypted secret store. Later copies reuse it, so a re-paste keeps working with the
  stored URL and existing student links.
- **No `setup()`.** The private spreadsheet is created on the first authorized teacher request (inside the script lock).
  Student lookups before that return "invalid link". `setup()`, `rotateToken()` and the owner check go away, so the
  script no longer asks for the email scope; only `spreadsheets` remains.
- **Version check.** `LOGIC_VERSION` becomes 2. When ping returns an older version the app says the script is old and
  how to update it: copy code, paste, [배포] → [배포 관리] → edit → new version. The URL stays the same.
- **Step 9 ① screen.** Numbered steps with [코드 복사], [Apps Script 열기] (opens `https://script.new`), deploy
  instructions including the "unverified app" warning path, a URL box and [연결 확인]. The token box is removed.
- **Error text.** `unauthorized` now means the pasted code is not this PC's code: tell the teacher to copy and paste
  again. `not-configured` cannot happen any more.
- **Package.** Remove `gas\`, `deploy-gas.ps1` and `학생조회-배포.cmd` from the install folder. Keep a developer
  deploy script in the repo that pushes the same bundle with clasp (used for testing).
- **Docs.** Rewrite the guide's "학생 조회 처음 설정" for the paste flow, including the school Workspace caveat
  (admins may block "anyone" access; use a personal Gmail account then). Correct the privacy policy lines that describe
  `setup()` and the execution log.

## Also in this change

- Buttons: corner radius 10 makes short buttons look like long pills. Use a small radius (rounded rectangle).
- App icon from `Songeul_icon.png` (already generated into `Assets/app.ico` and `app.png`).

## Non-goals

- No in-app Google sign-in, no Apps Script API use from the app.
- No migration tool for old clasp deployments (step 9 is not in use yet).

## Testing

- Node tests for `Logic.js`; a Node test that loads the built bundle in a sandbox with fake Apps Script services and
  runs ping/setCode/pushStatus/lookup (proves the pasted file parses and works).
- xUnit for the bundle builder and the view model.
- Real test with clasp: push the bundle to a test project in the teacher's account, deploy, approve once in Chrome,
  then exercise it over HTTP. Then rebuild Setup.exe.
