# 개인정보 제거 + 답안 OCR + 중단 복구 Implementation Plan (3)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** 제출 건의 쪽마다 개인정보 영역을 지운 제거본을 만들어 교사가 확인·보류·승인하고, 교사가 고른 외부 엔진(Gemini API, Claude 헤드리스, Codex 헤드리스)·모델·강도로 페이지 전체를 문항별로 전사한다. 전송 시도와 결과를 SQLite에 남겨 한도·장애·앱 종료 뒤 완료 쪽을 건너뛰고 이어간다.

**Architecture:** Core에 OCR 계약(`OcrPageResult`), 실행 설정(`OcrRunSettings`), 쪽 상태 기계(`OcrPageState`, `OcrRunPlanner`), 실패 분류(`OcrFailure`)를 둔다. Infrastructure에 제거본 생성(`Redactor`, `RedactedPdfWriter`), 엔진 3종(`GeminiEngine`, `ClaudeCliEngine`, `CodexCliEngine` — 공통 `IOcrEngine`), 프로세스 실행기(`IProcessRunner`), 실행 저장소(`OcrRepository`, schema v8–v9), 실행기(`OcrRunner`), 데이터 사용 확인(`DataUseGate`)과 API 키 보호 저장(`SecretStore`, DPAPI)을 둔다. App에 `답안 OCR` 탭을 둔다.

**Spec:** PRD 워크플로우 4·5, 외부 OCR 데이터 설정, 완료 기준; 워크플로우 개정안 "외부 답안 OCR와 중단 복구"; 헤드리스 시험 노트.

## Global Constraints

- 외부로 보내는 것은 제거본 PNG 한 장과 문항 목록·지시문뿐이다. 파일 이름은 무작위 임시 코드(`{code}.png`)이고 메타데이터 없이 다시 인코딩한다. 원본 경로·학생 이름·학번·명렬표는 요청에 넣지 않는다. 임시 코드와 쪽의 대응은 SQLite에만 둔다.
- CLI 엔진은 매 호출 새 빈 임시 폴더를 작업 폴더로 쓰고 제거본만 복사한다. 호출 뒤 폴더를 지운다.
  - Claude: `claude -p --input-format stream-json --output-format stream-json --verbose --restricted --tools "" --strict-mcp-config --no-session-persistence --model M [--effort E] --json-schema S` (stdin 한 줄에 이미지 base64). `--bare` 금지.
  - Codex: `codex exec -i {code}.png --sandbox read-only --skip-git-repo-check --ephemeral --ignore-user-config --ignore-rules --disable shell_tool --disable apps --disable plugins --disable browser_use --disable computer_use --disable in_app_browser --disable image_generation --disable hooks --disable multi_agent -c web_search="disabled" --output-schema schema.json -o last.json --json [-m M] [-c model_reasoning_effort="E"] -C {tmp} "<지시>"`, stdin은 빈 입력.
  - Gemini: `POST https://generativelanguage.googleapis.com/v1beta/models/{M}:generateContent`, 헤더 `x-goog-api-key`, `responseMimeType=application/json` + `responseJsonSchema`, 강도는 `thinkingConfig`(2.5 계열 `thinkingBudget`, 그 외 `thinkingLevel`).
- 공통 출력 스키마: `{ "full_text": string, "items": [{ "label": string, "text": string, "illegible": boolean }] }` (additionalProperties false). 읽기 순서. 판독 불가는 `illegible=true`이고 text에 `[판독 불가]`.
- 쪽 상태: `Pending → Sending → Done | Failed | Unknown | Waiting`. `Sending`은 호출 직전에 저장한다. 성공 결과와 `Done`은 한 트랜잭션. 응답 없이 끝난 호출(타임아웃·연결 끊김·CLI 비정상 종료·앱 종료로 남은 `Sending`)은 `Unknown`. 일반 재개·엔진 변경에서 `Unknown`은 자동 재전송하지 않는다. 교사가 고른 쪽만 `Pending`으로 되돌려 재시도한다.
- 확실한 일시적 속도 제한: 쪽당 최대 2회 재시도. 응답의 재시도 시각을 우선하고 기본 10초. 60초를 넘거나 2회를 넘으면 실행을 일시정지(`Paused`, 이유 저장). 사용량·결제 한도, 인증 오류도 일시정지. 재시도 횟수와 다음 시도 시각은 쪽 행에 저장한다.
- 실행 설정(엔진·모델·강도)은 실행에 고정한다. 재개와 박스 재인식은 실행의 설정을 쓴다. 새 실행의 기본값은 이전 과제에서 가져오지 않는다(엔진별 모델 기본값만).
- 외부 전송 조건: 엔진마다 계정 지문(Claude `auth status`의 orgId·email 해시, Codex auth.json account_id 해시, Gemini API 키 해시)을 구하고, 앱 실행 중 (엔진, 지문) 쌍에 대해 교사가 "모델 학습·제품 개선 미사용 설정 확인"을 체크해야 시작·재개한다. 지문이 바뀌면 다시 묻는다. 확인 화면에는 공식 설정 링크와 로컬 세션 기록 설명을 구분해 보인다.
- 제거본: Privacy 영역(그 쪽 번호)과 교사가 추가한 영역을 흰색으로 채운다. EXIF 방향을 반영해 디코드(식별 칸 자르기와 같은 좌표계). 보류한 쪽은 전송하지 않는다. 승인하지 않은 쪽은 실행에 넣지 않는다.
- 실제 학생 자료(`sample_data/`)는 쓰지 않는다. 엔진 테스트는 가짜 프로세스 실행기·가짜 HTTP 처리기로 한다. 실제 CLI 연결 확인은 합성 이미지로 수동 1회(노트 기록).

## Tasks

### Task 1: Core 계약과 상태 기계
- `Core/Ocr/OcrContracts.cs`: `EngineKind { Gemini, Claude, Codex }`, `OcrRunSettings(EngineKind, string Model, string? Effort)`, `OcrItem(string Label, string Text, bool Illegible)`, `OcrPageResult(string FullText, IReadOnlyList<OcrItem> Items)`, `OcrUsage(string? ActualModel, long? InputTokens, long? OutputTokens)`, `OcrFailureKind { RateLimited, QuotaExceeded, Auth, NoResponse, BadOutput, Other }`, `OcrFailure(kind, message, TimeSpan? RetryAfter)`, `OcrOutcome` (Success | Failure).
- `Core/Ocr/OcrPageState.cs`: `OcrPageState { Pending, Sending, Waiting, Done, Failed, Unknown }`, `OcrRunStatus { Running, Paused, Completed }`, `RetryPolicy.Decide(failure, attempts)` → `Retry(delay) | Pause(reason) | FailPage(reason) | MarkUnknown`.
- `Core/Ocr/EngineCatalog.cs`: 엔진별 모델 목록·기본 모델·지원 강도·기본 강도.
- `Core/Ocr/OcrSchema.cs`: 공통 JSON 스키마 문자열, 지시문 생성(문항 이름 목록 포함), 결과 파싱(`TryParse(json)` 실패 시 BadOutput).
- Tests: retry 2회 후 pause, 60초 초과 pause, quota/auth pause, NoResponse → Unknown, BadOutput → Failed; 파싱 성공·누락 필드·추가 필드; 카탈로그 강도.

### Task 2: 과제 문항 설정
- `AssignmentSettings.Questions` (`IReadOnlyList<QuestionSpec(string Label, string? Rule)>`, JSON에 없으면 빈 목록). 과제 화면에 문항 목록 편집(추가·삭제·이름·판독 규칙). 설정 복사 시 함께 복사.
- Tests: 이전 JSON 읽기 호환, 저장·불러오기, VM 추가·삭제.

### Task 3: 제거본 생성
- `Infrastructure/Ocr/Redactor.cs`: `RedactedImage Redact(string imagePath, IEnumerable<NormalizedRect> rects, string outPath)` — EXIF 반영 디코드, 흰색 채움, 메타데이터 없는 PNG 저장. `byte[] CropPng(string pngPath, NormalizedRect)` (박스 재인식용).
- `Infrastructure/Ocr/RedactedPdfWriter.cs`: 제거본 PNG들을 JPEG로 다시 인코딩해 최소 PDF(쪽마다 이미지 하나) 저장.
- Tests: 영역 픽셀이 흰색, 영역 밖 유지, EXIF 회전 이미지 좌표, PNG에 tEXt/eXIf 없음, PDF 쪽 수·`%PDF` 헤더·Windows PDF 렌더러로 열림.

### Task 4: OCR 저장소 (schema v8)
- 테이블 `redactions(page_id PK, assignment_id, extra_rects_json, held, approved, code, redacted_path, updated_at)`, `ocr_runs(id, assignment_id, engine, model, effort, status, pause_reason, created_at, updated_at)`, `ocr_run_pages(run_id, page_id, state, attempts, next_attempt_at, error, result_json, actual_model, input_tokens, output_tokens, sent_at, finished_at, PK(run_id,page_id))`.
- `OcrRepository`: 제거본 상태 읽기/저장, `CreateRun(settings, pageIds)`, `Runs(assignmentId)`, `RunPages(runId)`, `MarkSending`, `SaveSuccess`(한 트랜잭션), `MarkFailure`, `MarkWaiting(attempts, nextAt)`, `SetRunStatus`, `RecoverInterrupted()`(앱 시작 시 Sending → Unknown, Running → Paused "앱이 종료되어 멈췄습니다"), `ResetForRetry(runId, pageIds)`, `LatestResults(assignmentId)` (쪽별 가장 최근 Done 결과), `PagesWithoutResult`.
- Tests: 시작 시 복구, 성공 저장 원자성, 재시도 리셋은 고른 쪽만, 최신 결과.

### Task 5: 엔진 3종
- `IProcessRunner` (`Task<ProcessResult> RunAsync(file, args, stdin, workDir, timeout, ct)`; 타임아웃은 프로세스 트리 종료 후 `TimedOut=true`), 실제 구현 `ProcessRunner`.
- `ClaudeCliEngine`, `CodexCliEngine`, `GeminiEngine` — `IOcrEngine.RecognizeAsync(OcrRequest(byte[] png, string code, IReadOnlyList<QuestionSpec>, OcrRunSettings, bool IsCrop), ct)`; `AccountFingerprintAsync()`.
- 오류 분류: Claude `is_error`+`api_error_status` 429 → RateLimited, 402·"usage limit"·"limit reached" → QuotaExceeded, 401/403·"login" → Auth; Codex stderr/JSONL `error` 이벤트에서 같은 규칙; Gemini HTTP 429(`RESOURCE_EXHAUSTED`: 메시지에 quota/billing이면 QuotaExceeded, 아니면 RateLimited, `retryDelay`/`Retry-After` 사용), 401/403 Auth. 프로세스 타임아웃·비정상 종료(출력 없음)·HTTP 연결 끊김 → NoResponse. JSON 파싱 실패 → BadOutput.
- Tests: 인자 목록(격리 플래그 모두 포함, `--bare` 없음), 작업 폴더에 제거본만, stdin 형식, 결과 파싱, 오류 분류 각각, 임시 폴더 삭제.

### Task 6: 실행기와 데이터 사용 확인
- `OcrRunner(OcrRepository, Func<EngineKind, IOcrEngine>, IDelay, IClock)`: `RunAsync(runId, progress, ct)` — Pending/Waiting(시각 지남) 쪽을 순서대로 처리, Sending 저장 → 호출 → 결과 저장/RetryPolicy 적용. 일시정지 결정 시 즉시 멈춤. 취소는 현재 호출이 끝난 뒤가 아니라 즉시 멈추고 그 쪽은 Unknown(이미 보냈음). 모든 쪽이 끝나면 Completed.
- `RecognizeBoxAsync(runId, pageId, rect)` — 실행 설정으로 제거본의 영역만 읽어 결과를 돌려준다(저장은 4단계 검토 화면에서 교사가 적용).
- `DataUseGate`: `(engine, fingerprint)` 확인 집합(메모리), `NeedsConfirmation`, `Confirm`.
- `SecretStore`: Gemini API 키 DPAPI(CurrentUser) 파일 저장.
- Tests: 완료 쪽 건너뜀, 앱 재시작 시나리오(Sending 남김 → Unknown, 재개 시 재전송 안 함), 속도 제한 2회 재시도 후 성공/일시정지, 한도 일시정지 후 재개, 고른 Unknown 쪽 재시도, 다른 엔진 새 실행은 남은 쪽만, 지문 변경 시 확인 다시 필요.

### Task 7: 답안 OCR 화면
- `OcrViewModel`: 과제의 제출 건·쪽 목록(제출 상태=학생 연결 상태, OCR 상태 따로), 제거본 미리보기(생성·추가 영역·보류·승인·모두 승인·PDF 저장), 엔진·모델·강도 선택(카탈로그), 데이터 사용 확인 패널(공식 링크, 체크), 시작·일시정지·재개, 실행 목록과 쪽별 상태·이유, 선택 쪽 재시도(중복 사용량 경고 문구), "남은 쪽으로 새 실행", Gemini API 키 입력.
- View: 왼쪽 쪽 목록, 가운데 제거본 미리보기(영역 추가 드래그 — `RegionEditor` 재사용), 오른쪽 실행 패널.
- Tests: 승인 전 시작 불가, 확인 전 대기 문구, 시작 → 가짜 엔진 결과 저장, 재시작 뒤 화면에 결과 미확인 표시, 렌더 테스트에 탭 추가.

### Task 8: 마일스톤 검증
- 전체 테스트·Release 빌드 경고 0. 합성 이미지로 Claude·Codex 실제 1회 실행(노트). Codex 리뷰 → 수정 → main 병합.
