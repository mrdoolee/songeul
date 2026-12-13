# 손글 사용법 영상 매뉴얼 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 1단계부터 8단계까지 단계마다 짧은 사용법 영상을 만들고, 9단계(학생 조회)는 영상 없이 안내 멘트만 붙인 매뉴얼 묶음을 만든다.

**Architecture:** 가상 자료로 손글을 따로 떼어 낸 데이터 폴더(`SONGEUL_DATA_DIR`)에서 실행한다. PowerShell 스크립트가 Windows UI Automation으로 앱을 조작하고, ffmpeg가 손글 창만 녹화한다. 조작할 때마다 시각·자막·클릭 좌표를 로그로 남기고, 후처리 단계에서 그 로그로 자막과 클릭 표시를 입힌다. 단계가 끝날 때마다 데이터 폴더 스냅숏을 떠서 한 단계만 다시 찍을 수 있게 한다.

**Tech Stack:** PowerShell 5.1, .NET `System.Windows.Automation`(UIAutomationClient), user32 `SetCursorPos`/`mouse_event`, ffmpeg(gdigrab, subtitles, overlay), xUnit(가상 자료 생성기), 기존 `SyntheticText`·`RedactedPdfWriter`.

**Spec:** 이 대화의 사용자 요청과 `docs/guide/사용 안내.md`(영상 대본의 기준). 별도 spec 파일은 없다.

## Global Constraints

- 영상에는 가상 자료만 나온다. `sample_data/`의 실제 학생 스캔은 쓰지도 열지도 않는다.
- 가상 학생은 `LiveEndToEndTests`의 4명(2101 김가상, 2102 이가상, 2103 박가상, 2104 최가상)과 그 3쪽 학습지를 그대로 쓴다.
- 영상에는 1~8단계만 들어간다. 설치는 영상 없이 목차 페이지에서 사용 안내의 ‘설치’ 절로 연결한다. 9단계 학생 조회와 ‘학생 조회 처음 설정’은 녹화하지 않는다.
- 9단계 안내 멘트(이 문구 그대로): "9단계 학생 조회는 학생이 QR 카드의 링크를 열고 학번을 넣어 자기 과제의 제출 여부와 답을 보는 기능입니다. 필요하시면 사용 안내의 ‘학생 조회 처음 설정’을 따라 연결해서 사용하세요."
- 외부 OCR 엔진 준비(계정 로그인)는 녹화하지 않는다. 6단계 영상은 이미 로그인된 엔진으로 찍고, 준비 방법은 텍스트 카드로 대신한다.
- 화면 용어와 버튼 이름은 `docs/guide/사용 안내.md`와 앱에 표시된 글자를 그대로 쓴다.
- 녹화 대상 창: 제목 `손글`, 크기 1440×900 고정(`MainWindow.xaml` 기본값), 100% 배율 기준.
- 결과물은 `artifacts/manual/`에 둔다(`artifacts/`는 git에서 제외됨). 커밋하는 것은 `tools/manual-video/`의 스크립트와 대본뿐이다.
- 녹화 전에 사용자가 정할 것: ① 패키지 버전 번호(0.1.0 유지 또는 올리기), ② 설명 방식(자막만 또는 자막+TTS). 정해지기 전까지는 자막만 넣는 것을 기본으로 둔다.

## Review Focus

1. 6단계 [계정 확인] 결과(`OcrViewModel.AccountText`)에 교사 계정 이메일이 그대로 나올 수 있다. 그 영역을 가리지 않으면 영상으로 개인정보가 나간다. Task 5에서 가림 처리와 프레임 검사로 막는다.
2. 녹화 중에 알림 토스트, 다른 창, 작업 표시줄 미리보기가 손글 창을 덮으면 영상에 섞인다. Task 2의 녹화 시작 전 점검에서 손글 창을 맨 앞으로 올리고, 포커스를 잃으면 실패로 처리한다.
3. DPI 배율이 100%가 아니면 UIA 좌표와 gdigrab 좌표가 어긋나 클릭 표시가 엉뚱한 곳에 찍힌다. Task 2에서 배율이 100%가 아니면 녹화를 거부한다.
4. 앞 단계 스냅숏 없이 단계 하나만 다시 찍으면 앱 상태가 맞지 않는다(예: 과제가 없는 상태로 3단계를 찍는 경우). Task 3에서 시작 스냅숏이 없으면 그 단계를 거부한다.
5. 교사 본인의 실제 데이터(`%LOCALAPPDATA%\Songeul`)를 데모가 건드리면 안 된다. Task 2에서 `SONGEUL_DATA_DIR`이 비어 있으면 앱을 띄우지 않는다.

---

## 파일 구조

| 파일 | 책임 |
| --- | --- |
| `tests/Songeul.App.Tests/ManualDemoData.cs` | 가상 명단 XLSX, 3쪽 학습지 묶음 PDF, 늦게 낸 1쪽 JPG를 만든다(`SONGEUL_DEMO_OUT`이 있을 때만). |
| `tools/manual-video/Demo.psm1` | 앱 실행·종료, 창 찾기, UIA로 요소 찾기, 부드러운 마우스 이동·클릭·입력, 녹화 시작·끝, 이벤트 로그. |
| `tools/manual-video/clips/01-roster.ps1` … `08-accumulate.ps1` | 영상 하나에 스크립트 하나. 대본 순서대로 `Demo.psm1` 함수를 부른다. |
| `tools/manual-video/Render.ps1` | 이벤트 로그를 SRT와 클릭 표시로 바꿔 ffmpeg로 최종 mp4를 만들고, 전체 영상을 이어 붙인다. |
| `tools/manual-video/cards/` | 텍스트 카드 원본(외부 OCR 엔진 준비, 9단계 안내). |
| `tools/manual-video/README.md` | 다시 찍는 방법, 스냅숏 위치, 필요한 도구. |
| `artifacts/manual/` | 결과물: `NN-이름.mp4`, `손글-사용법-전체.mp4`, `index.html`. |

## 영상 목록과 대본 범위

각 영상은 1~3분이다. 자막은 `사용 안내.md`의 해당 단계 문장을 짧게 줄여 쓴다.

| 번호 | 파일 | 보여 줄 것 | 시작 스냅숏 |
| --- | --- | --- | --- |
| 01 | `01-학기-명단.mp4` | 새 학기 추가, [샘플 XLSX 저장], [명단 XLSX 가져오기] → 미리보기 → [명단 반영], [수정] 한 번 | `s0-empty` |
| 02 | `02-과제-만들기.mp4` | [새 과제], 이름 "식물 관찰 학습지"·배정일·학생당 3쪽·2학년 1반, [과제 저장] | `s1-roster` |
| 03 | `03-스캔-가져오기.mp4` | 묶음 PDF 끌어다 놓기 → 박가상 2쪽 누락으로 묶음 밀림 → 최가상 1쪽에서 [여기서 새 제출 건] → 늦게 낸 JPG 가져오기 → 제출 건 3·자리 2 → [누락 쪽으로 붙이기] | `s2-assignment` |
| 04 | `04-영역-문항.mp4` | 식별 칸 3개·개인정보 영역 2개 그리기(Ctrl+휠 확대, 오른쪽 단추로 옮기기, [맞춤]), [‹][›] 확인, 제거 모습 보기, 문항 3개(잎 모양·관찰 날씨·느낀 점) 추가·[확인], 누적 관찰 체크, 저장 | `s3-scans` |
| 05 | `05-학생-연결.mp4` | [식별 칸 읽기] → 자동 연결 → 남은 건은 학번 입력 후 Enter | `s4-regions` |
| 06 | `06-답안-OCR.mp4` | [제거본 만들기] → 쪽마다 승인 → 엔진 선택 → [계정 확인] → 미사용 설정 체크 → 실행, 실시간 진행 | `s5-linked` |
| 07 | `07-검토-정리.mp4` | 원본·결과 나란히, 답 하나 고치기, [박스 지정(다시 읽기)] 한 번, 전문 크게 보기, `처리됨` 폴더 정리 결과 | `s6-ocr` |
| 08 | `08-누적-출력.mp4` | 학생별 누적 답, [원본], XLSX·HWPX(한 문서/학생별) 저장 | `s7-reviewed` |
| 카드 | `카드-엔진-준비.png` | `사용 안내.md` ‘외부 OCR 엔진 준비’ 표 | — |
| 카드 | `카드-9단계.png` | Global Constraints의 9단계 안내 멘트 | — |

전체 영상 순서: 01 → 02 → 03 → 04 → 05 → 카드-엔진-준비(5초) → 06 → 07 → 08 → 카드-9단계(6초).

---

### Task 1: 가상 자료 생성기

**Files:**
- Create: `tests/Songeul.App.Tests/ManualDemoData.cs`
- Modify: `tests/Songeul.App.Tests/LiveEndToEndTests.cs`(학생 배열·`Sheet`·칸 좌표를 `internal static`으로 열어 함께 쓴다)

**Interfaces:**
- Consumes: `SyntheticText.Page(path, fields, font)`, `RedactedPdfWriter.Write(pngs, path)`, `LiveEndToEndTests.Students`, `LiveEndToEndTests.Sheet(Student)`
- Produces: `SONGEUL_DEMO_OUT` 폴더 안의 `명단.xlsx`(학년·반·번호·이름 열, 4행), `식물관찰-묶음.pdf`(11쪽: 박가상 2쪽 빠짐), `박가상-2쪽.jpg`

- [ ] **Step 1: 생성기 테스트 작성** — `Writes_demo_roster_bundle_and_late_page()`: `SONGEUL_DEMO_OUT`이 없으면 바로 return한다. 있으면 세 파일이 생기는지, PDF 쪽 수가 11인지, XLSX 데이터 행이 4개인지 확인한다.
- [ ] **Step 2: 실행해 실패 확인** — `$env:SONGEUL_DEMO_OUT="$env:TEMP\songeul-demo"; dotnet test tests/Songeul.App.Tests --filter ManualDemoData` → FAIL
- [ ] **Step 3: 구현** — 학습지 글씨는 손글씨처럼 보이게 `"Nanum Pen Script"`가 설치돼 있으면 그 글꼴로, 없으면 `"Malgun Gothic"`으로 쓴다. 명단 XLSX는 앱의 [샘플 XLSX 저장]과 같은 열 순서로 만든다(기존 샘플 writer 재사용).
- [ ] **Step 4: 다시 실행해 통과 확인** — 같은 명령 → PASS. `SONGEUL_DEMO_OUT` 없이 전체 테스트 → 기존 결과와 같음.
- [ ] **Step 5: 첫 쪽 PNG 한 장을 Read로 열어 가상 이름·답이 읽히는지 눈으로 확인**(가상 자료라 열어도 된다).
- [ ] **Step 6: Commit** — `test: synthetic demo data for the manual videos`

### Task 2: 녹화·조작 모듈

**Files:**
- Create: `tools/manual-video/Demo.psm1`, `tools/manual-video/README.md`

**Interfaces:**
- Produces:
  - `Start-DemoApp -DataDir <string> -ExePath <string>` → 창 핸들. `DataDir`가 비면 throw.
  - `Stop-DemoApp`
  - `Find-UiElement -Name <string> [-ControlType <string>] [-TimeoutSec 10]` → `AutomationElement`. 없으면 throw(이름을 메시지에 넣음).
  - `Move-MouseSmooth -X <int> -Y <int> [-DurationMs 600]` — ease-in-out으로 30단계 이동
  - `Invoke-DemoClick -Element <AutomationElement> | -X -Y [-Right] [-Caption <string>]` — 이동 → 0.3초 멈춤 → 클릭, 로그 기록
  - `Invoke-DemoDrag -FromX -FromY -ToX -ToY [-Right] [-Caption]`
  - `Send-DemoText -Text <string> [-Caption]` — 글자당 60ms
  - `Add-Caption -Text <string> [-HoldMs 2500]` — 조작 없이 자막만
  - `Start-ClipRecording -Name <string>` / `Stop-ClipRecording` → `artifacts/manual/raw/<Name>.mp4`와 `<Name>.events.jsonl`
  - `Save-DemoSnapshot -Name <string>` / `Restore-DemoSnapshot -Name <string>` — 앱을 끈 상태에서 데이터 폴더를 `artifacts/manual/snapshots/<Name>`로 복사·복원
- 이벤트 로그 한 줄: `{"t":<녹화 시작 후 초>,"kind":"click|drag|type|caption","x":..,"y":..,"text":".."}`(좌표는 창 기준)

- [ ] **Step 0: 실제 자료 백업** — 녹화 작업 전에 한 번, 교사의 `%LOCALAPPDATA%\Songeul`과 `문서\Songeul`을 `artifacts/manual/backup-<날짜>`로 복사하고 파일 수가 같은지 확인한다. 데모는 이 폴더들을 쓰지 않지만 만일을 위한 것이다.
- [ ] **Step 1: 준비 점검 함수 `Test-DemoReady` 작성** — ffmpeg 존재, 화면 배율 100%, 손글 창 1440×900, `SONGEUL_DATA_DIR`이 `%LOCALAPPDATA%\Songeul`이 아님, 평소 쓰는 손글이 실행 중이 아님(앱은 `Local\OcrMasterpiece.v2` 잠금으로 한 번에 하나만 뜬다). 하나라도 어긋나면 이유를 담아 throw.
- [ ] **Step 2: ffmpeg 설치** — `winget install --id Gyan.FFmpeg -e` 후 새 셸에서 `ffmpeg -version`이 나오는지 확인.
- [ ] **Step 3: 녹화 함수 구현** — `ffmpeg -f gdigrab -framerate 30 -draw_mouse 1 -i title=손글 -c:v libx264 -pix_fmt yuv420p`. 끝낼 때는 표준 입력으로 `q`를 보내 파일이 깨지지 않게 한다.
- [ ] **Step 4: 조작 함수 구현** — 매 조작 전에 손글 창을 맨 앞으로 올리고, 포커스가 다른 창이면 throw.
- [ ] **Step 5: 확인** — 빈 데이터 폴더로 앱을 띄워 `1 학기 · 명단` 메뉴를 클릭하는 10초짜리 시험 녹화. `ffprobe`로 길이 9~12초·1440×900 확인, 중간 프레임 한 장을 뽑아 Read로 열고 메뉴가 눌린 모습인지 본다.
- [ ] **Step 6: Commit** — `chore(manual): recording and UI driving module`

### Task 3: 단계 영상 스크립트 01~05

**Files:**
- Create: `tools/manual-video/clips/01-roster.ps1` … `05-linking.ps1`

**Interfaces:**
- Consumes: Task 1 자료, Task 2 함수 전부
- Produces: 스크립트마다 `Restore-DemoSnapshot <시작 스냅숏>` → 녹화 → 대본 → `Save-DemoSnapshot <다음 스냅숏>`(표의 이름 그대로). 시작 스냅숏이 없으면 "앞 단계(NN)를 먼저 찍으세요"로 throw.

- [ ] **Step 1: 시작 스냅숏 `s0-empty`** — 빈 데이터 폴더로 앱을 한 번 띄웠다 끈 상태(DB만 만들어진 상태)를 `s0-empty`로 저장한다.
- [ ] **Step 2: 01~03** — 대본은 위 표 그대로. 파일 대화 상자 대신 파일 탐색기에서 끌어다 놓는 방식으로 찍는다(안내서에 나오는 방법이고 경로가 덜 노출됨).
- [ ] **Step 3: 04** — 캔버스 위 영역은 UIA 요소가 없으므로 스캔 이미지 요소의 화면 사각형과 `LiveEndToEndTests`의 정규화 좌표(`ClassBox` 등)로 픽셀 좌표를 계산해 끈다.
- [ ] **Step 4: 05** — 자동 연결 뒤 남은 건이 있으면 학번 입력·Enter. 없으면 자막으로 "남은 건은 학번을 입력해 찾습니다"만 보여 준다.
- [ ] **Step 5: 확인** — 각 스크립트를 실행해 raw mp4와 이벤트 로그가 생기는지, 다음 스냅숏이 저장되는지 확인한다. 실패하면 그 단계 스크립트만 다시 실행해 재현되는지도 확인한다.
- [ ] **Step 6: Commit** — `chore(manual): clip scripts for steps 1-5`

### Task 4: 단계 영상 스크립트 06~08

**Files:**
- Create: `tools/manual-video/clips/06-ocr.ps1`, `07-review.ps1`, `08-accumulate.ps1`

**Interfaces:**
- Consumes: Task 3의 `s5-linked` 스냅숏
- Produces: `s6-ocr`, `s7-reviewed` 스냅숏과 raw 영상 3개

- [ ] **Step 1: 06** — 엔진은 실행하는 PC에 로그인된 것 하나를 매개변수 `-Engine claude|codex|gemini`로 받는다. 엔진 사용량이 든다(4명 × 3쪽 = 12쪽). OCR이 도는 동안은 녹화를 멈추지 않고, 후처리에서 대기 구간을 4배속으로 줄인다(Task 5).
- [ ] **Step 2: 07·08** — 출력 파일은 `artifacts/manual/out/`에 저장하고, 저장 대화 상자의 경로 칸이 보이는 시간을 1초 이내로 둔다.
- [ ] **Step 3: 확인** — Task 3 Step 5와 같은 방법.
- [ ] **Step 4: Commit** — `chore(manual): clip scripts for steps 6-8`

### Task 5: 후처리와 안전 검사

**Files:**
- Create: `tools/manual-video/Render.ps1`, `tools/manual-video/cards/engine.md`, `tools/manual-video/cards/step9.md`

**Interfaces:**
- Consumes: `artifacts/manual/raw/*.mp4`와 `*.events.jsonl`
- Produces: `Render-Clip -Name <string> [-Speedup <구간 목록>] [-Mask <창 기준 사각형 목록>]`, `Render-All`

- [ ] **Step 1: 자막** — caption 이벤트를 SRT로 바꾸고(다음 caption 직전이나 `HoldMs`까지 표시) `subtitles` 필터로 하단에 입힌다. 글꼴은 맑은 고딕 28px, 반투명 검은 띠.
- [ ] **Step 2: 클릭 표시** — click·drag 이벤트 좌표에 0.5초짜리 파란 원(`#2563EB`, mitgeul 강조색)을 `overlay`로 띄운다.
- [ ] **Step 3: 가림** — 06에서 [계정 확인] 결과 글자 사각형을 UIA로 구해 이벤트 로그에 `"kind":"mask"`로 남기고, 그 구간을 `boxblur`로 가린다.
- [ ] **Step 4: 카드** — `cards/*.md`의 문구로 1440×900 PNG를 만들어 5~6초 영상으로 바꾼다. `step9.md`에는 Global Constraints의 9단계 멘트만 정확히 넣는다.
- [ ] **Step 5: 안전 검사** — 완성본마다 2초 간격으로 프레임을 뽑아 Read로 열고 확인한다. 실제 학생 이름, 교사 이메일, `C:\Users\` 경로, 알림 토스트, 다른 창이 보이면 그 영상을 다시 찍는다.
- [ ] **Step 6: 전체 영상** — 목록 순서대로 `concat`해 `손글-사용법-전체.mp4`를 만든다.
- [ ] **Step 7: Commit** — `chore(manual): render captions, click marks, masks and cards`

### Task 6: 매뉴얼 목차 페이지

**Files:**
- Create: `artifacts/manual/index.html`(git 제외, 결과물)
- Create: `tools/manual-video/index.template.html`

- [ ] **Step 1: 목차** — 맨 위에 설치 안내 한 줄(“`Songeul-<버전>-Setup.exe`를 두 번 눌러 설치합니다”)과 사용 안내 ‘설치’ 절 링크를 두고, 영상 01~08을 차례로 넣는다. 영상마다 제목, 길이, 한 줄 설명, 안내서 해당 절 링크를 단다. 맨 아래에 "9단계 학생 조회" 절을 두고, 영상 없이 9단계 멘트와 ‘학생 조회 처음 설정’ 안내로 가는 링크만 넣는다.
- [ ] **Step 2: 확인** — 브라우저로 열어 영상 8개가 모두 재생되는지, 9단계 절에 영상이 없는지 확인한다.
- [ ] **Step 3: 검증 위임** — herdr 옆 창의 Codex에 완성본 프레임 검사(Task 5 Step 5 기준)와 대본·안내서 용어 대조를 맡긴다.
- [ ] **Step 4: Commit** — `docs(manual): index template for the video manual`

## 녹화 전에 정할 것

1. **패키지 버전:** 0.1.0으로 찍을지, 버전을 올리고 다시 패키징한 뒤 찍을지. 앱 왼쪽 아래에 `AppDocs.VersionText`로 버전이 보인다.
2. **설명 방식:** 자막만 넣을지, Windows 한국어 TTS 내레이션도 넣을지. 넣는다면 Task 5에 SRT로 TTS wav를 만들어 섞는 단계를 하나 추가한다.
3. **배포 위치:** 완성본을 PC 폴더에만 둘지, 목차 페이지를 공유 링크로 만들지.
