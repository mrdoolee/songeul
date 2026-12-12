# 외부 OCR 구독 경로 헤드리스 시험 (2026-11-24)

개인정보가 없는 합성 답안지(1240×1754 PNG, 인쇄 문항 + 필기체 비슷한 글꼴 답 3개, 개인정보 칸은 빈 상자)로 교사 PC에 로그인된 공식 CLI를 시험했다. 실제 학생 자료는 쓰지 않았다.

## Claude Code 2.1.331 (Claude 구독 로그인)

```
claude -p --input-format stream-json --output-format stream-json --verbose \
  --restricted --tools "" --strict-mcp-config --no-session-persistence \
  --model <모델> [--effort <low|medium|high|xhigh|max>] --json-schema '<스키마>' < input.jsonl
```

- 입력: stream-json 한 줄 `{"type":"user","message":{"role":"user","content":[{"type":"image","source":{"type":"base64","media_type":"image/png","data":"…"}},{"type":"text","text":"…"}]}}`. 이미지를 파일 도구 없이 직접 넘긴다.
- `--tools ""`(도구 없음) + `--restricted`(명령 실행 도구·WebFetch 제거, 사용자·프로젝트 설정 무시) + `--strict-mcp-config`(MCP 없음) + `--no-session-persistence`. 작업 폴더는 빈 임시 폴더.
- `--bare`는 쓰면 안 된다: OAuth(구독)를 읽지 않고 API 키만 쓴다.
- `--input-format stream-json`은 `--output-format stream-json`(+`--verbose`)이 필요하다. 마지막 줄 `type":"result"`의 `structured_output`에 스키마 결과, `is_error`, `api_error_status`, `usage`, `modelUsage`(실제 모델 이름)가 있다.
- 결과: haiku, 8초, 문항 3개 정확 전사, 비용 표시 $0.0019.

## Codex CLI 0.172.0 (ChatGPT 구독 로그인)

```
codex exec -i page.png --sandbox read-only --skip-git-repo-check --ephemeral --ignore-rules \
  --output-schema schema.json -o last.json --json [-m <모델>] -c model_reasoning_effort='"low"' "<지시>" < NUL
```

- stdin을 닫지 않으면 "Reading additional input from stdin..."에서 멈춘다. 반드시 빈 입력을 준다.
- `--output-schema`는 `additionalProperties:false`가 필요하다. 결과는 `-o` 파일, 이벤트는 `--json` JSONL(`turn.completed`의 `usage`).
- 시험에서는 명령 실행 이벤트가 없었다. 실제 엔진 구현에서는 `--ignore-user-config`(인증은 유지)로 사용자 MCP·설정을 끄고, 빈 작업 폴더에 제거본만 두고 실행한다. 셸 도구 비활성화 옵션은 3단계 구현 때 확인한다.
- 결과: 기본 모델, low, 14초, 문항 3개 정확 전사, 입력 25,869 토큰.

## 3단계 설계에 반영할 점

- 두 경로 모두 이미지 1장 + JSON 스키마로 페이지 전체 문항별 전사를 받을 수 있다.
- 엔진 호출은 빈 임시 폴더에서 개인정보 제거본만 넘겨 실행한다. 원본·명렬표가 있는 폴더를 작업 폴더로 쓰지 않는다.
- 한도·인증 오류는 Claude `api_error_status`/`is_error`, Codex 종료 코드·stderr로 구분해야 한다(3단계에서 실제 오류 문자열 수집).
- 모델 학습 미사용 확인은 CLI가 계정 설정을 읽어 주지 않으므로 엔진을 처음 쓸 때 교사 확인을 받는다(PRD).

## 3단계 엔진 구현 뒤 실제 확인 (2026-11-25)

합성 학습지(이름 칸을 지운 제거본)로 앱 엔진 클래스 그대로 실행(`OCRM_LIVE=1 dotnet test --filter LiveEngineTests`).

- Claude Code 2.1.331 · haiku: 3.1초, `modelUsage` 실제 모델 `claude-haiku-5-5`, 입력 6,857 토큰. 문항 2개 정확, 지운 이름은 결과에 없음.
- Codex 0.172.0 · `gpt-6.2-sol`(로컬 models_cache 첫 모델) · low: 7.2초, 입력 15,925 토큰. `--ignore-user-config`, `--disable shell_tool/apps/plugins/browser_use/computer_use/in_app_browser/image_generation/hooks/multi_agent`, `-c web_search="disabled"`로도 정상. 도구 사용 이벤트 없음.
