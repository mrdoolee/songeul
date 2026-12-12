# 과제 설정 + 스캔 가져오기 Implementation Plan (2a)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 과제를 만들고(대상 학급·배정일·쪽수·식별 칸·개인정보 영역·고정 학년, 기존 과제 설정 복사) 그 과제에 JPG 파일·폴더와 묶음 PDF를 가져와 처리전 폴더에 작업 사본을 만들고, 학생당 1쪽 또는 고정 2쪽으로 제출 건을 묶는다.

**Architecture:** 도메인 규칙(대상 학생 결정, 페이지 묶기, 영역 좌표)은 Core, 파일 복사·PDF 렌더링·SQLite는 Infrastructure, 화면은 App. 원본은 건드리지 않고 과제 폴더 `처리전`에 앱 사본만 만든다. 2b(식별 칸 인식·학생 연결)와 3(OCR)이 이 계획의 `ScanPage`, `Submission`, `Region`을 이어 쓴다.

**Tech Stack:** .NET 10, WPF, `Windows.Data.Pdf`(Infrastructure TFM `net10.0-windows10.0.19041.0`), Microsoft.Data.Sqlite, xUnit.

**Spec:** `docs/PRD.md` 워크플로우 2·3, `docs/superpowers/specs/2026-11-23-ocr-masterpiece-v2-workflow-design.md` "학기별 명렬표"·"페이지 처리와 제출본 관리" 1–2.

## Global Constraints

- 원본 JPG·PDF의 위치·이름·내용은 바꾸지 않는다. 작업 사본만 만든다.
- 과제 폴더: `{작업 루트}\{학년도}-{학기}\{과제명}\처리전|처리됨|분류안됨`. 작업 루트 기본값 `%USERPROFILE%\Documents\OcrMasterpiece`. 과제명에 파일 이름에 못 쓰는 글자(`\/:*?"<>|`)는 `_`로 바꾼다.
- 사본 이름: `{가져온 순번 4자리}_{원본 파일 이름(확장자 제외)}[_p{PDF 쪽 3자리}].{jpg|png}`. 같은 이름이 있으면 덮어쓰지 않고 `(2)`, `(3)`을 붙인다.
- PDF는 원래 쪽 순서대로 200 DPI PNG로 렌더링한다.
- 학생당 쪽수는 1 또는 2. 2쪽이면 가져온 순서대로 1–2, 3–4… 로 묶고, 마지막에 1쪽만 남으면 경고를 단다. 혼합 장수 자동 묶기는 하지 않는다.
- 과제 대상 학생: 배정일 기준으로 선택 학급의 명단 중 `enrolled_on ≤ 배정일`(또는 null)이고 `withdrawn_on`이 null이거나 `> 배정일`인 학생. 과제 생성 때 저장하고, 명단이 나중에 바뀌어도 자동으로 바꾸지 않는다. 교사가 대상 학생을 추가·제외할 수 있다.
- 영역 좌표는 쪽 이미지 크기에 대한 비율(0–1). 식별 칸 종류: 학번, 학년, 반, 번호, 이름. 개인정보 영역은 별도 종류. 영역마다 쪽 번호(0 또는 1).
- 고정 학년: 학습지에 학년이 인쇄돼 있으면 과제에 숫자로 둔다.
- 실제 학생 자료(`sample_data/`)는 테스트·리뷰에 쓰지 않는다. 테스트 이미지·PDF는 코드로 만든다.
- UI 문구는 한국어.

## Review Focus

1. 같은 파일을 두 번 가져오기 — 두 번째 가져오기는 이미 가져온 원본 경로를 알려 주고 건너뛴다(교사가 원하면 강제로 다시 가져올 수 있다). → Task 4 `Reimporting_same_source_is_skipped`.
2. 원본 파일 이름에 한글·공백·대괄호·괄호(예: `2716_가상_[7-1-1](1).jpg`) — 사본 이름이 유효하고 원본 이름이 그대로 기록된다. → Task 4 `Odd_file_names_are_copied`.
3. 처리전 폴더에 같은 이름이 이미 있음 — 덮어쓰지 않는다. → Task 4 `Existing_copy_is_not_overwritten`.
4. 2쪽 과제에 홀수 쪽 — 마지막 제출 건에 경고. 중간 경계를 교사가 한 칸 밀면 뒤쪽이 다시 묶인다. → Task 3 `Odd_page_count_flags_last`, `Starting_new_submission_regroups_rest`.
5. 손상된 PDF·JPG가 아닌 파일 — 그 파일만 실패로 보고하고 나머지는 가져온다. → Task 4 `Broken_file_is_reported_and_others_imported`.

---

## File Structure

```
src/OcrMasterpiece.Core/
  Assignments/Assignment.cs            과제·영역·식별 칸 종류
  Assignments/AssignmentTargets.cs     배정일 기준 대상 학생 결정
  Assignments/AssignmentFolders.cs     과제 폴더 경로·안전한 이름
  Scans/ScanPage.cs, Submission.cs     가져온 쪽·제출 건
  Scans/PageGrouper.cs                 1쪽/2쪽 묶기·경계 조정
src/OcrMasterpiece.Infrastructure/     (TFM net10.0-windows10.0.19041.0)
  Scans/ScanImporter.cs                원본 → 처리전 사본, PDF 렌더링
  Scans/PdfPageRenderer.cs             Windows.Data.Pdf
  Storage/AssignmentRepository.cs      과제·영역·대상·쪽·제출 건 저장
  Storage/Database.cs                  마이그레이션 v3 추가
src/OcrMasterpiece.App/
  ViewModels/AssignmentsViewModel.cs   과제 목록·설정·복사
  ViewModels/ScanImportViewModel.cs    가져오기·제출 건 목록
  Views/AssignmentsView.xaml, RegionEditor.xaml(.cs), ScanImportView.xaml
tests/... 각 계층 테스트, 테스트용 이미지·PDF 생성 헬퍼 TestFiles.cs
```

---

### Task 1: 과제 도메인과 대상 학생

**Files:** Create `Core/Assignments/Assignment.cs`, `AssignmentTargets.cs`, `AssignmentFolders.cs`; Test `Core.Tests/Assignments/AssignmentTests.cs`

**Interfaces:**
- Produces:
  - `public enum RegionKind { StudentNumber, Grade, ClassNo, Number, Name, Privacy }`
  - `public sealed record NormalizedRect(double X, double Y, double Width, double Height)` — 생성 시 0≤X,Y, X+W≤1, Y+H≤1, W,H>0 아니면 `ArgumentOutOfRangeException`.
  - `public sealed record Region(RegionKind Kind, int PageIndex, NormalizedRect Rect)` — PageIndex 0 또는 1.
  - `public sealed record AssignmentSettings(int PagesPerSubmission, int? FixedGrade, IReadOnlyList<Region> Regions)` — PagesPerSubmission 1|2, Region.PageIndex < PagesPerSubmission.
  - `public sealed record Assignment(Guid Id, Term Term, string Name, DateOnly AssignedOn, IReadOnlyList<string> ClassLabels, AssignmentSettings Settings)`
  - `public static IReadOnlyList<RosterEntry> AssignmentTargets.Select(IReadOnlyList<RosterEntry> roster, IReadOnlyCollection<string> classLabels, DateOnly assignedOn)`
  - `public static string AssignmentFolders.SafeName(string name)`; `public static AssignmentPaths AssignmentFolders.For(string root, Assignment a)`; `public sealed record AssignmentPaths(string Root, string Pending, string Done, string Unsorted)` — 폴더 이름 `처리전`, `처리됨`, `분류안됨`.
- [ ] Tests: `Targets_by_class_and_dates` (전입일 이후 배정은 포함, 배정일 이전 전출 제외, 배정일 당일 전출은 제외하지 않음 — `withdrawn_on > assignedOn`만 포함하므로 당일 전출은 제외됨을 명시 테스트), `Targets_ignore_other_classes`, `Rect_out_of_range_throws`, `Region_page_must_fit_pages_per_submission`, `Safe_name_replaces_invalid_chars` (`"과제:1/2"` → `"과제_1_2"`), `Paths_follow_layout` (`root\2026-1\과제\처리전`).
- [ ] RED → 구현 → GREEN → Commit `feat(core): assignment domain and targets`.

### Task 2: 과제 저장소

**Files:** Modify `Storage/Database.cs` (마이그레이션 v3), Create `Storage/AssignmentRepository.cs`; Test `Infrastructure.Tests/Storage/AssignmentRepositoryTests.cs`

**Interfaces:**
- Produces `public sealed class AssignmentRepository(Database db)`:
  - `void Create(Assignment a, IReadOnlyList<Guid> targetStudentIds)`; `void Update(Assignment a)` (이름·배정일·학급·설정; 대상은 그대로); `IReadOnlyList<Assignment> List(Term term)`; `Assignment? Get(Guid id)`
  - `IReadOnlyList<Guid> Targets(Guid assignmentId)`; `void SetTargets(Guid assignmentId, IReadOnlyList<Guid> studentIds)`
  - 테이블: `assignments(id, school_year, semester, name, assigned_on, settings_json, created_at)`, `assignment_classes(assignment_id, class_label)`, `assignment_targets(assignment_id, student_id)`. 설정은 `System.Text.Json`으로 직렬화.
- [ ] Tests: `Create_and_get_round_trip` (영역·고정 학년·쪽수 포함), `List_is_term_scoped`, `Targets_round_trip_and_replace`, `Update_keeps_targets`.
- [ ] RED → 구현 → GREEN → Commit `feat(infra): assignment storage`.

### Task 3: 페이지 묶기

**Files:** Create `Core/Scans/ScanPage.cs`, `Submission.cs`, `PageGrouper.cs`; Test `Core.Tests/Scans/PageGrouperTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record ScanPage(Guid Id, Guid AssignmentId, int Sequence, string SourcePath, int? SourcePageIndex, string WorkingPath, bool StartsSubmission)` — `StartsSubmission`: 교사가 이 쪽에서 새 제출 건을 시작하도록 지정.
  - `public sealed record SubmissionGroup(IReadOnlyList<ScanPage> Pages, string? Warning)`
  - `public static IReadOnlyList<SubmissionGroup> PageGrouper.Group(IReadOnlyList<ScanPage> pages, int pagesPerSubmission)` — Sequence 순. 2쪽: 앞에서부터 2장씩, 단 `StartsSubmission`인 쪽은 앞 묶음을 닫고 새 묶음을 시작한다. 2쪽 과제에서 1장짜리 묶음은 `"쪽이 하나뿐입니다. 빠진 쪽이 있는지 확인하세요."` 경고.
- [ ] Tests: `One_page_mode_one_per_page`, `Two_page_mode_pairs_in_order`, `Odd_page_count_flags_last`, `Starting_new_submission_regroups_rest` (5쪽 중 3번째에 StartsSubmission → [1,2],[3,4],[5경고]; 2번째에 지정 → [1경고],[2,3],[4,5]), `Pages_sorted_by_sequence`.
- [ ] RED → 구현 → GREEN → Commit `feat(core): page grouping`.

### Task 4: 스캔 가져오기

**Files:** Modify `Infrastructure.csproj` (TFM `net10.0-windows10.0.19041.0`; Infrastructure.Tests·App·App.Tests도 같은 TFM 이상), Create `Scans/PdfPageRenderer.cs`, `Scans/ScanImporter.cs`, Modify `AssignmentRepository` (쪽 저장); Test `Infrastructure.Tests/Scans/ScanImporterTests.cs`, `TestFiles.cs` (작은 JPG·2쪽 PDF 생성)

**Interfaces:**
- Produces:
  - `public static IReadOnlyList<string> PdfPageRenderer.RenderToPng(string pdfPath, string outputPathPattern, int dpi = 200)` — 패턴 `{0}`에 0부터 쪽 번호. 반환은 만든 파일 경로.
  - `public sealed record ImportResult(IReadOnlyList<ScanPage> Imported, IReadOnlyList<(string Path, string Reason)> Failed, IReadOnlyList<string> AlreadyImported)`
  - `public sealed class ScanImporter(AssignmentRepository repo)`: `ImportResult Import(Assignment a, AssignmentPaths paths, IReadOnlyList<string> sources, bool force = false)` — sources는 파일 또는 폴더(폴더면 `*.jpg;*.jpeg;*.pdf`를 이름순). 순번은 과제의 기존 최대 순번 다음부터.
  - `AssignmentRepository`: `void AddPages(IReadOnlyList<ScanPage> pages)`, `IReadOnlyList<ScanPage> Pages(Guid assignmentId)`, `void SetStartsSubmission(Guid pageId, bool value)`. 테이블 `scan_pages(id, assignment_id, sequence, source_path, source_page_index, working_path, starts_submission, imported_at)`.
- [ ] Tests: `Jpg_is_copied_to_pending_with_sequence_name` (원본 바이트 동일, 원본 그대로 남음), `Pdf_pages_rendered_in_order` (2쪽 PDF → `_p001`, `_p002` PNG, SourcePageIndex 0,1), `Folder_import_sorted_by_name`, `Reimporting_same_source_is_skipped`, `Force_reimport_imports_again`, `Odd_file_names_are_copied` (`2716_가상_[7-1-1](1).jpg`), `Existing_copy_is_not_overwritten`, `Broken_file_is_reported_and_others_imported` (가짜 `.pdf` 텍스트 파일 + 정상 JPG), `Sequence_continues_after_previous_import`.
- [ ] RED → 구현 → GREEN → Commit `feat(infra): scan import with pdf rendering`.

### Task 5: 과제 화면

**Files:** Create `ViewModels/AssignmentsViewModel.cs`, `Views/AssignmentsView.xaml(.cs)`, `Views/RegionEditor.xaml(.cs)`; Modify `MainWindow.xaml` (탭 `과제`), `App.xaml.cs`; Test `App.Tests/AssignmentsViewModelTests.cs`

**Interfaces:**
- Consumes: `RosterViewModel.SelectedTerm`(학기 공유: `MainViewModel`이 두 화면에 같은 학기를 넘긴다), `AssignmentRepository`, `RosterRepository`, `AssignmentTargets`.
- Produces: `AssignmentsViewModel(AssignmentRepository, RosterRepository, IFileDialogService, string workRoot)`:
  - `Term? Term` (설정 시 목록 갱신), `ObservableCollection<Assignment> Assignments`, `Assignment? Selected`
  - 편집 상태: `string Name`, `DateTime AssignedOn`, `ObservableCollection<ClassChoice> Classes` (`string Label`, `bool Selected`; 현재 학기 명단의 학급), `int PagesPerSubmission`, `int? FixedGrade`, `ObservableCollection<RegionItem> Regions` (`RegionKind Kind`, `int PageIndex`, `NormalizedRect Rect`), `string? ReferenceImagePath`(영역 편집 기준 이미지)
  - `NewCommand`, `SaveCommand`(새 과제면 대상 학생 계산·저장 후 폴더 생성), `CopyFromCommand(Assignment source)`(설정·학급만 복사, 이름은 `"{원래 이름} 복사"`), `PickReferenceImageCommand`
  - `ObservableCollection<TargetChoice> Targets` (`RosterEntry Entry`, `bool Included`), `SaveTargetsCommand`
  - 검증 문구 `string? Problem`: 이름 빈 값, 학급 0개, 같은 학기 같은 이름 과제.
- RegionEditor: 기준 이미지 위에서 드래그로 사각형을 만들고, 선택한 종류(콤보)로 `RegionItem` 추가. 픽셀 → 비율 변환은 `RegionEditor.ToNormalized(Rect pixel, Size image)` 정적 함수로 두고 테스트한다.
- [ ] Tests: `Save_new_assignment_stores_targets_and_creates_folders`, `Duplicate_name_in_term_is_problem`, `Copy_from_copies_settings_not_targets`, `Excluding_target_is_saved`, `To_normalized_clamps_to_image`.
- [ ] RED → 구현 → GREEN, 오프스크린 렌더 테스트에 과제 탭 추가 → Commit `feat(app): assignment screen with region editor`.

### Task 6: 스캔 가져오기 화면

**Files:** Create `ViewModels/ScanImportViewModel.cs`, `Views/ScanImportView.xaml(.cs)`; Modify `IFileDialogService` (`PickOpenPaths(filter)` 다중 선택, `PickFolder()`), `MainWindow.xaml` (탭 `스캔 가져오기`); Test `App.Tests/ScanImportViewModelTests.cs`

**Interfaces:**
- Produces `ScanImportViewModel(AssignmentRepository, ScanImporter, IFileDialogService, string workRoot)`:
  - `Assignment? Assignment`, `ImportFilesCommand`, `ImportFolderCommand`, `ForceReimport` bool
  - `ObservableCollection<SubmissionView> Submissions` (`int Index`, `IReadOnlyList<ScanPage> Pages`, `string? Warning`), `string? ImportReport` (가져온 수·건너뛴 원본·실패 사유)
  - `ToggleStartsSubmissionCommand(ScanPage page)` → 저장 후 다시 묶기
  - `OpenPendingFolderCommand` (탐색기로 처리전 열기)
- [ ] Tests: `Import_files_groups_by_pages_per_submission`, `Toggle_start_regroups`, `Report_lists_failures_and_skips`.
- [ ] RED → 구현 → GREEN, 렌더 테스트에 탭 추가 → Commit `feat(app): scan import screen`.

### Task 7: 마일스톤 검증

- [ ] `dotnet test` 전체 PASS, `dotnet build -c Release` 경고 0.
- [ ] Codex(herdr `w1:p6`)에 브랜치 리뷰와 독립 검증 요청: 합성 JPG·PDF(한글·괄호 파일명, 홀수 쪽, 손상 파일)로 가져오기·묶기 결과 확인. `sample_data/` 금지.
- [ ] Critical/Important 수정(각 RED→GREEN) 후 main 병합.
