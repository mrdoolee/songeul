# 식별 칸 인식 + 학생 연결 Implementation Plan (2b)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 제출 건 첫 쪽에서 과제에 지정한 식별 칸(학번·학년·반·번호·이름)을 PC 안에서 읽어 과제 대상 학생과 대조하고, 교사가 자동 연결·후보·충돌·중복을 확인해 학생 연결을 확정하는 화면을 만든다. 자동 연결과 교사 확정의 차이로 수동 확인 건수·오연결 건수를 집계한다.

**Architecture:** Infrastructure에 이미지 자르기·정리(Windows.Graphics.Imaging), ONNX Runtime 인식기(PP-OCRv5 한국어, 저장소에 포함한 모델), 칸 값 해석, 연결 저장소를 둔다. Core의 `StudentMatcher`가 대조한다. App에 `학생 연결` 탭을 둔다. 외부 전송은 없다.

**Tech Stack:** .NET 10, Microsoft.ML.OnnxRuntime(CPU), Windows.Graphics.Imaging, SQLite, WPF.

**Spec:** `docs/PRD.md` 워크플로우 3, 완료 기준(퍼지 매칭 비교), 워크플로우 개정안 "페이지 처리와 제출본 관리" 1.

## Global Constraints

- 식별 칸 이미지와 인식 결과는 PC 밖으로 보내지 않는다. 모델 파일은 저장소에 포함해 빌드 출력으로 복사한다(`Models/korean_PP-OCRv5_mobile_rec`, Apache 2.0 고지 포함).
- 인식 입력: 높이 48px, RGB, `(v/255−0.5)/0.5`. CTC: 0 = blank, 1..N = dict 줄, N+1 = 공백.
- 칸 이미지 정리: 비율 영역을 자르고(테두리 여유 없이 교사 영역 그대로) 회색조 → 어두운 픽셀 비율이 60% 넘는 행·열(표 선)을 흰색으로 → 잉크 경계로 다듬기 → 위아래 4px 여백 → 높이 48로 비율 유지 축소/확대(최대 너비 1600).
- 칸 값 해석: 학번 = 인식 문자열의 숫자 중 가장 긴 연속 숫자열(4–5자리만 채택), 학년·반·번호 = 숫자 1–2자리(“2학년 ( 2 )반”처럼 인쇄 글자가 섞이면 `반`/`번`/`학년` 앞 숫자 우선), 이름 = `이름`·`성명`·`:` 같은 인쇄 글자를 뺀 한글 2–5자. 해석 실패는 null.
- 고정 학년이 있으면 인식값 대신 고정값을 쓴다.
- 자동 연결은 `StudentMatcher`의 AutoLinked만. 그 밖은 확인 필요. 같은 학생에게 둘 이상 연결되면 모두 확인 필요(중복).
- 교사가 확정한 연결은 다시 인식해도 덮어쓰지 않는다.
- 실제 학생 자료(`sample_data/`)는 테스트·리뷰에 쓰지 않는다. 테스트 이미지는 WPF로 합성한다.

## Review Focus

1. 칸 안에 인쇄된 “학번”, “이름” 글자와 표 테두리 — 해석에서 빠져야 한다. → Task 3 `Printed_labels_are_removed`, Task 2 `Table_lines_are_removed`.
2. 빈 칸(학생이 안 씀) — 인식 결과 빈 문자열, 해석 null, 오류 없이 확인 필요. → Task 4 `Blank_fields_need_review`.
3. 다시 인식 실행 — 확정 연결 유지, 자동 연결만 갱신. → Task 5 `Rerun_keeps_confirmed_links`.
4. 페이지 경계를 바꿔 첫 쪽이 달라진 제출 건 — 이전 연결이 다른 건에 붙지 않는다. → Task 5 `Links_follow_first_page`.
5. 모델 파일 누락·손상 — 인식 화면이 오류 문구를 보이고 앱은 계속 동작. → Task 6 `Missing_model_shows_problem`.

---

### Task 1: 인식기 (ONNX)

**Files:** Modify `Infrastructure.csproj` (`Microsoft.ML.OnnxRuntime`, 모델 폴더 `CopyToOutputDirectory`); Create `Infrastructure/Recognition/GrayImage.cs`, `TextLineRecognizer.cs`; Test `Infrastructure.Tests/Recognition/TextLineRecognizerTests.cs` (Infrastructure.Tests에 `<UseWPF>true</UseWPF>`, 합성 줄 이미지 헬퍼 `SyntheticText.cs`)

**Interfaces:**
- `public sealed class GrayImage(int Width, int Height, byte[] Pixels)` — 0 검정 … 255 흰색, 행 우선.
- `public sealed record RecognizedText(string Text, double Confidence)`
- `public sealed class TextLineRecognizer : IDisposable` — `static string DefaultModelDirectory` (실행 폴더 `Models/korean_PP-OCRv5_mobile_rec`), `TextLineRecognizer(string modelDirectory)` (rec.onnx·dict.txt 없으면 `FileNotFoundException`), `RecognizedText Recognize(GrayImage line)` (입력 높이가 48이 아니면 비율 유지 리사이즈), 스레드 안전(lock).
- [ ] Tests: `Reads_printed_digits` (“2201” → “2201”), `Reads_printed_name` (“가상학생”), `Blank_line_is_empty`, `Missing_model_throws`.
- [ ] RED → 구현 → GREEN → Commit `feat(infra): onnx text line recognizer`.

### Task 2: 칸 이미지 자르기·정리

**Files:** Create `Infrastructure/Recognition/FieldImageCropper.cs`; Test `.../FieldImageCropperTests.cs`

**Interfaces:**
- `public static GrayImage FieldImageCropper.Crop(string imagePath, NormalizedRect rect)` — Windows.Graphics.Imaging으로 디코드·자르기, 회색조.
- `public static GrayImage FieldImageCropper.Clean(GrayImage field)` — 표 선 제거·잉크 다듬기·여백. 잉크가 없으면 1×48 흰 이미지.
- `public static GrayImage FieldImageCropper.ToLine(GrayImage cleaned)` — 높이 48.
- [ ] Tests: `Crop_takes_normalized_region` (합성 쪽에서 특정 영역 픽셀 확인), `Table_lines_are_removed` (테두리 상자 안 글자 → 정리 후 테두리 없음, 잉크 경계가 글자 크기), `Empty_field_gives_blank_line`.
- [ ] RED → 구현 → GREEN → Commit.

### Task 3: 칸 값 해석

**Files:** Create `Core/Matching/FieldParser.cs`; Test `Core.Tests/Matching/FieldParserTests.cs`

**Interfaces:**
- `public static string? FieldParser.StudentNumber(string text)`, `int? SmallNumber(string text, RegionKind kind)`, `string? Name(string text)`
- [ ] Tests: `Printed_labels_are_removed` (“학번 2201” → “2201”, “이름 도민솔” → “도민솔”, “성명:가상학생” → “가상학생”), `Student_number_needs_4_or_5_digits` (“221” → null, “21001” → “21001”, “2201 2202” → “2201”), `Class_from_printed_template` (“2학년(2 )반”, 반 → 2; “2학년(2)반”, 학년 → 2), `Number_plain` (“7” → 7, “07” → 7), `Name_rejects_non_hangul` (“1234” → null).
- [ ] RED → 구현 → GREEN → Commit.

### Task 4: 식별 칸 읽기 서비스

**Files:** Create `Infrastructure/Recognition/IdFieldReader.cs`; Test `.../IdFieldReaderTests.cs`

**Interfaces:**
- `public sealed record FieldRead(RegionKind Kind, string RawText, double Confidence)`
- `public sealed record SubmissionReading(IdFieldReading Reading, IReadOnlyList<FieldRead> Fields)`
- `public sealed class IdFieldReader(TextLineRecognizer recognizer)`: `SubmissionReading Read(Assignment a, IReadOnlyList<ScanPage> pages)` — Privacy 이외 영역을 해당 쪽(PageIndex)에서 읽는다. FixedGrade 우선.
- [ ] Tests (합성 학습지: 흰 A4 + 학번·이름 칸 글자): `Reads_student_number_and_name`, `Fixed_grade_overrides`, `Blank_fields_need_review` (빈 칸 → 값 null, 예외 없음).
- [ ] RED → 구현 → GREEN → Commit.

### Task 5: 연결 저장과 판정

**Files:** Modify `Storage/Database.cs` (v6: `submission_links`), Create `Storage/LinkRepository.cs`, `Core/Matching/LinkPlanner.cs`; Tests

**Interfaces:**
- `public enum LinkStatus { Auto, NeedsReview, Confirmed, Unresolved }`
- `public sealed record SubmissionLink(Guid AssignmentId, Guid FirstPageId, Guid? StudentId, Guid? AutoStudentId, LinkStatus Status, string ReadingJson, string? Note)`
- `LinkRepository`: `Upsert(SubmissionLink)`, `IReadOnlyList<SubmissionLink> List(Guid assignmentId)`, `Confirm(Guid assignmentId, Guid firstPageId, Guid? studentId)` (null이면 Unresolved), `LinkStats Stats(Guid assignmentId)` → `(int Total, int Auto, int NeedsReview, int Confirmed, int AutoChangedByTeacher)`.
- `public static IReadOnlyList<PlannedLink> LinkPlanner.Plan(IReadOnlyList<(Guid FirstPageId, MatchResult Match)> results, IReadOnlyList<SubmissionLink> existing)` — 확정은 유지, 같은 학생 자동 연결 2건 이상이면 둘 다 NeedsReview(“같은 학생으로 읽힌 제출 건이 더 있습니다”), 확정된 학생과 같은 자동 연결은 NeedsReview.
- [ ] Tests: `Rerun_keeps_confirmed_links`, `Duplicate_auto_links_need_review`, `Auto_conflicting_with_confirmed_needs_review`, `Links_follow_first_page` (목록은 현재 묶음의 첫 쪽만 보여 준다: 첫 쪽이 아니게 된 링크는 무시), `Stats_count_teacher_changes`.
- [ ] RED → 구현 → GREEN → Commit.

### Task 6: 학생 연결 화면

**Files:** Create `ViewModels/LinkingViewModel.cs`, `Views/LinkingView.xaml(.cs)`, Modify `MainViewModel`, `MainWindow.xaml` (탭 `학생 연결`); Test `App.Tests/LinkingViewModelTests.cs`

**Interfaces:**
- `LinkingViewModel(AssignmentRepository, RosterRepository, LinkRepository, Func<IdFieldReader> readerFactory, string workRoot)`:
  - `Assignment? Assignment`; `ObservableCollection<LinkRow> Rows` (`int Index`, `ScanPage FirstPage`, 칸별 `FieldRead` 목록, `MatchOutcome`, `RosterEntry? Linked`, `IReadOnlyList<MatchCandidate> Candidates`, `IReadOnlyList<string> Conflicts`, `LinkStatus Status`, `RosterEntry? Choice`)
  - `RecognizeAllCommand` (비동기, 진행률 `int Progress`, 취소 가능), `ConfirmCommand(LinkRow)`, `MarkUnresolvedCommand(LinkRow)`, `bool ShowOnlyNeedsReview`
  - `string? Problem` (모델 없음 등), `string StatsText` (“자동 n · 확인 필요 n · 확정 n · 교사가 바꾼 자동 연결 n”)
  - 확정 후보 목록 = 과제 대상 학생 전체(후보 먼저).
- View: 왼쪽 목록(상태 색), 오른쪽 선택 행 — 칸별 자른 이미지(로컬)와 인식 문자열, 후보 콤보, 확정·분류안됨 버튼.
- [ ] Tests: `Recognize_all_links_and_counts` (가짜 리더로 자동 1·확인 1), `Confirm_saves_and_updates_stats`, `Missing_model_shows_problem` (readerFactory 예외 → Problem, 크래시 없음), `Show_only_needs_review_filters`.
- [ ] RED → 구현 → GREEN, 렌더 테스트에 탭 추가 → Commit.

### Task 7: 마일스톤 검증

- [ ] 전체 테스트·Release 빌드 경고 0.
- [ ] Codex 리뷰·독립 검증(합성 학습지 이미지: 인쇄체·필기체 비슷한 글꼴, 표 테두리, 빈 칸, 2쪽 과제). `sample_data/` 금지.
- [ ] 실제 표본 평가 안내: 교사가 앱에서 학생 연결을 확정하면 `StatsText`가 수동 확인 건수·오연결(교사가 바꾼 자동 연결) 건수를 보여 준다. 처리 시간은 인식 실행 시간으로 기록한다.
- [ ] 수정 후 main 병합.
