# 좌우 검토 · 일괄 정정 · 재스캔 · 파일 보관 Implementation Plan (4)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** 원본과 OCR 결과를 좌우로 보며 답안을 고치고 박스 재인식을 적용한다. 학생 연결 정정을 과제별 목록에 모아 한 번에 적용한다. 재스캔본(누락 쪽 추가·교체본)을 처리하고 이력을 남긴다. 제출 건의 작업 사본을 처리전·처리됨·분류안됨에 맞게 옮기고, 이동 중 종료 뒤 복구한다.

**Spec:** PRD 워크플로우 3(보관)·6, 과제별 파일 정리, 완료 기준; 워크플로우 개정안 "페이지 처리와 제출본 관리" 2–5.

## Rulings

- 자동 연결(Auto)은 읽은 칸이 모두 한 학생과 정확히 맞은 경우뿐이므로 보관·현황에서 연결된 것으로 본다. 교사가 바꾸면 그 결정을 따른다.
- 처리됨 파일 이름: 한 쪽이면 `{학번}_{이름}_{과제명}.{확장자}`, 두 쪽이면 `..._p1`, `..._p2`. 이름이 겹치면 `(2)`, `(3)`. 쪽 이미지 사본을 그대로 옮긴다(묶음 PDF에서 나온 쪽은 이미 그 학생 쪽만 담은 PNG).
- 교사 수정은 문항별(`label`)과 전문(full text) 수정으로 저장한다. OCR을 다시 하면 수정은 그대로 두고 "OCR이 바뀜" 표시를 한다.

## Tasks

### Task 1: 현재 제출본 판정 (Core)
- `Core/Submissions/CurrentSubmission.cs`: `SubmissionFacts(Guid FirstPageId, int Sequence, Guid? StudentId, LinkStatus? Status, bool AllPagesOcrDone, bool HasOcrProblem, bool ManualCurrent)`.
- `Resolve(facts)` → 학생별 현재 제출본, 대기 중인 교체본, 제출 건별 보관 위치(`Pending | Done | Unsorted`)와 이유.
  - 연결 학생 하나에 제출 건 여럿: 교사가 지정한 건이 현재. 지정이 없으면 가장 나중에 가져온 건이 연결 확정 + 모든 쪽 OCR 완료일 때 현재(교체), 아니면 이전 건 유지(교체본 대기 → 처리전).
  - 보관 위치: 학생 미정(NeedsReview·Unresolved·연결 없음)·OCR 실패/결과 미확인 → 분류안됨(이유); 연결됨 + 모든 쪽 OCR 완료 → 처리됨; 그 밖(OCR 전·진행 중) → 처리전.
- Tests: 단일 건, 교체본 OCR 대기 중 기존 유지, 교체 완료 후 전환, 교사 지정 우선, 분류안됨 이유.

### Task 2: 일괄 정정 (Core)
- `Core/Submissions/CorrectionBatch.cs`: 항목 `(FirstPageId, Guid? CurrentStudent, Guid? NewStudent, bool Unresolved)`.
- `Add(firstPage, newStudent)`: 대상 학생에게 다른 제출 건이 있으면 그 건도 "새 학생 지정 필요"로 목록에 넣는다(연쇄).
- `Validate()` → 문제 목록: 정하지 않은 항목, 한 학생에게 둘 이상(교사가 현재 제출본을 지정하지 않음).
- `Plan()` → 적용할 연결 목록(Confirmed/Unresolved)과 현재 제출본 지정.
- Tests: A→B, B→C, C→D, D→A 순환 정정, 끝까지 미정은 분류안됨, 중복 시 현재 지정 요구.

### Task 3: 저장 (schema v9)
- `answer_edits(page_id, label, text, updated_at, PK(page_id,label))` — label `''`은 전문.
- `current_designations(assignment_id, student_id, first_page_id)`.
- `scan_pages.attached_to TEXT NULL` — 누락 쪽을 기존 제출 건(첫 쪽 id)에 붙임. `PageGrouper`가 반영.
- `file_moves(id, page_id, from_path, to_path, state, error, created_at)`.
- `LinkRepository.ApplyBatch(assignmentId, links, designations)` 한 트랜잭션.
- `ReviewRepository`: 수정 읽기·쓰기, 지정 읽기·쓰기.

### Task 4: 파일 보관과 복구 (Infrastructure)
- `FileArchiver.Plan(assignment, paths, groups, facts, roster)` → 이동 목록(쪽, 출발, 목적). 목적 폴더는 보관 위치, 이름은 규칙대로(처리전·분류안됨은 원래 사본 이름 유지).
- `Execute(moves)`: 이동 전 `file_moves`에 Planned 기록 → 이동 → `scan_pages.working_path` 갱신 + Done(한 트랜잭션). 덮어쓰지 않는다.
- `Recover()`(앱 시작): Planned 행 — 목적 파일만 있으면 DB만 마무리, 출발 파일이 있으면 다시 이동, 둘 다 없으면 오류 기록.
- 제거본·OCR 결과는 쪽 id로 묶여 있어 이동과 무관하다.
- Tests: 세 폴더 이동, 이름 충돌 접미사, 이동 중 종료(Planned만 남김) 뒤 복구, 원본 파일은 그대로.

### Task 5: 좌우 검토 화면
- `ReviewViewModel`: 제출 건 목록(학생·현재/이전/교체 대기 표시, 보관 위치), 선택 제출 건의 쪽 목록; 왼쪽 원본(EXIF 반영, 확대 슬라이더), 오른쪽 전문·문항별 값(수정 가능, 수정 표시), 저장. 박스 재인식: 왼쪽에서 영역을 끌어 그 쪽 결과를 만든 실행 설정으로 읽고, 결과를 문항에 적용하거나 버린다. 이전 제출본 열기(같은 학생의 이전 건).
- 파일 정리 버튼(보관 계획 미리보기 → 실행), 폴더 열기.
- Tests: 수정 저장·재로드, 박스 재인식 결과 적용, 보관 실행 뒤 경로 갱신.

### Task 6: 정정 모드와 누락 쪽 붙이기
- 학생 연결 화면에 "정정 목록" 패널: 확정된 건도 학생을 바꿔 목록에 넣고, 연쇄로 들어온 건을 함께 보며 한 번에 적용. 분류안됨 처리.
- 스캔 화면에 "이 쪽을 제출 건 N에 붙이기"(2쪽 과제의 누락 쪽).
- Tests: 순환 정정 UI 흐름, 붙인 쪽이 그 제출 건에 묶임.

### Task 7: 마일스톤 검증 → Codex 리뷰 → main 병합.
