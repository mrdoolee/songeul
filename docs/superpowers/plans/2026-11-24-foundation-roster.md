# 기반 + 명단 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** WPF 앱 골격과 학기별 명단 관리(샘플 XLSX 생성, 두 형식 가져오기, 학번 조합, 학급 분류, 재가져오기 차이, 식별 칸 대조)를 테스트 가능한 형태로 만든다.

**Architecture:** 순수 도메인 로직은 `OcrMasterpiece.Core`(net10.0)에 두고 XLSX·SQLite 입출력은 `OcrMasterpiece.Infrastructure`(net10.0)에 둔다. WPF 앱(`OcrMasterpiece.App`, net10.0-windows)은 ViewModel을 통해 두 라이브러리를 호출한다. 이후 스캔·OCR·출력 계획이 같은 Core 타입(`Student`, `RosterEntry`, `StudentMatcher`)을 이어 쓴다.

**Tech Stack:** .NET 10, WPF, CommunityToolkit.Mvvm, DocumentFormat.OpenXml 3.x, Microsoft.Data.Sqlite, xUnit.

**Spec:** `docs/PRD.md`, `docs/superpowers/specs/2026-11-23-ocr-masterpiece-v2-workflow-design.md`, 상위 계획 `docs/superpowers/plans/2026-11-22-ocr-masterpiece-v2.md` 2단계.

## Global Constraints

- Windows 11 x64, .NET 10 SDK. 앱 TFM `net10.0-windows`, 라이브러리 TFM `net10.0`.
- 학번은 항상 문자열. 4자리·5자리와 선행 0 보존. 숫자 변환 금지.
- 명단 필수: 이름 + (학번 열 또는 학년·반·번호 열). 학급 열은 선택.
- 학급 결정 순서: 학급 열 → 학년·반 열 → 교사 지정 학번 앞자리(가장 긴 일치).
- 학번 조합 기본 규칙: 학년 + 반(자릿수 채움 없음) + 번호(2자리 채움). 예: 2학년 2반 1번 → `2201`, 2학년 10반 1번 → `21001`. 교사가 미리보기에서 반 자릿수(없음/2)와 번호 자릿수(2/3)를 바꿀 수 있다.
- 샘플 XLSX 학번 열은 텍스트 서식, 예시 학번 `0107`, `01008` 포함, 이름은 가상.
- `sample_data/`는 실제 학생 자료: 커밋·외부 전송 금지. 테스트는 합성 자료만 쓴다. 스캔 파일명은 정답이나 힌트로 쓰지 않는다.
- 앱 데이터 위치: `%LOCALAPPDATA%\OcrMasterpiece\app.db`.
- UI 문구는 한국어.

## Review Focus

1. 머리글 앞뒤 공백·줄바꿈("학번 ", "성 명")이나 별칭("성명")이 있는 실제 학교 XLSX — 머리글을 인식해야 한다. → Task 4 테스트 `Reads_header_aliases_and_whitespace`.
2. 빈 행·이름만 지운 행이 중간에 섞인 명단 — 빈 행은 건너뛰고, 일부만 빈 행은 오류로 보고한다. → Task 3 `Skips_blank_rows_and_reports_partial_rows`.
3. 같은 학번이 두 행에 있는 명단 — 자동 병합하지 않고 두 행 모두 오류로 표시한다. → Task 3 `Flags_duplicate_student_numbers`.
4. 학번 열과 학년·반·번호 열이 모두 있는데 서로 안 맞는 행 — 학번 열 값을 쓰되 불일치 경고를 낸다. → Task 3 `Warns_when_student_number_disagrees_with_grade_class_number`.
5. 반·학번 칸이 동시에 읽혔는데 서로 다른 학생을 가리키는 페이지 — 자동 연결하지 않는다. → Task 7 `Field_conflict_blocks_auto_link`.

---

## File Structure

```
OcrMasterpiece.slnx
Directory.Build.props                      공통 설정(nullable, LangVersion, TreatWarningsAsErrors)
src/OcrMasterpiece.Core/
  Roster/StudentNumberRule.cs              학번 조합 규칙
  Roster/RosterRow.cs                      가져오기 원시 행(문자열 셀)
  Roster/RosterValidator.cs                행 검증·학번 조합·중복·불일치
  Roster/ClassAssigner.cs                  학급 결정(학급 열/학년·반/접두사)
  Roster/RosterDiff.cs                     재가져오기 차이 계산
  Domain/Term.cs, Student.cs, RosterEntry.cs, ClassRoom.cs
  Matching/IdFieldReading.cs               학습지에서 읽은 식별 칸 값
  Matching/HangulDistance.cs               자모 단위 편집 거리
  Matching/StudentMatcher.cs               후보·자동 연결·충돌 판정
src/OcrMasterpiece.Infrastructure/
  Xlsx/RosterXlsxReader.cs                 Open XML 읽기(선행 0 판단 포함)
  Xlsx/RosterSampleWriter.cs               샘플 XLSX 생성
  Storage/Database.cs                      SQLite 연결·스키마 마이그레이션
  Storage/RosterRepository.cs              학기·학급·학생·명단 저장
src/OcrMasterpiece.App/                    WPF
  App.xaml(.cs), MainWindow.xaml(.cs)
  ViewModels/RosterViewModel.cs
  Views/RosterView.xaml(.cs)
tests/OcrMasterpiece.Core.Tests/
tests/OcrMasterpiece.Infrastructure.Tests/
tests/OcrMasterpiece.App.Tests/            ViewModel 테스트(net10.0-windows)
```

---

### Task 1: 솔루션 골격

**Files:**
- Create: `OcrMasterpiece.slnx`, `Directory.Build.props`, 위 5개 프로젝트의 `.csproj`, `src/OcrMasterpiece.App/App.xaml`, `MainWindow.xaml`
- Test: `tests/OcrMasterpiece.Core.Tests/SmokeTests.cs`

**Interfaces:**
- Produces: 빌드 가능한 솔루션, `dotnet test` 실행 경로.

- [ ] **Step 1:** `dotnet new` 템플릿으로 `classlib`×2, `wpf`×1, `xunit`×3 생성, `dotnet new sln --format slnx`, 참조 연결(App→Core,Infrastructure; Infrastructure→Core; 각 Tests→대상). `Directory.Build.props`: `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`. App.Tests TFM은 `net10.0-windows`, `<UseWPF>true</UseWPF>`.
- [ ] **Step 2:** 패키지 추가: Infrastructure ← `DocumentFormat.OpenXml`, `Microsoft.Data.Sqlite`; App ← `CommunityToolkit.Mvvm`.
- [ ] **Step 3:** 스모크 테스트 `Core_assembly_loads`(`typeof(StudentNumberRule)` 대신 임시 `Assert.True(true)`).
- [ ] **Step 4:** Run `dotnet build -c Debug` → 경고·오류 0. Run `dotnet test` → PASS.
- [ ] **Step 5:** Commit `chore: scaffold .NET 10 solution`.

### Task 2: 학번 조합 규칙

**Files:**
- Create: `src/OcrMasterpiece.Core/Roster/StudentNumberRule.cs`
- Test: `tests/OcrMasterpiece.Core.Tests/Roster/StudentNumberRuleTests.cs`

**Interfaces:**
- Produces: `public sealed record StudentNumberRule(int ClassPad = 0, int NumberPad = 2)`; `string Compose(int grade, int classNo, int number)`; `static StudentNumberRule Default`.

- [ ] **Step 1: 실패 테스트**

```csharp
[Theory]
[InlineData(2, 2, 1, "2201")]
[InlineData(2, 10, 1, "21001")]
[InlineData(1, 3, 28, "1328")]
public void Default_rule_composes(int g, int c, int n, string expected)
    => Assert.Equal(expected, StudentNumberRule.Default.Compose(g, c, n));

[Fact]
public void Class_pad_two_and_number_pad_three()
    => Assert.Equal("202001", new StudentNumberRule(2, 3).Compose(2, 2, 1));

[Fact]
public void Number_wider_than_pad_is_rejected()
    => Assert.Throws<ArgumentOutOfRangeException>(() => StudentNumberRule.Default.Compose(2, 1, 100));
```

`ClassPad`는 0 또는 2, `NumberPad`는 2 또는 3만 허용(그 외 생성자에서 `ArgumentOutOfRangeException`). 학년·반·번호는 1 이상.

- [ ] **Step 2:** `dotnet test --filter StudentNumberRuleTests` → FAIL(컴파일 오류).
- [ ] **Step 3:** 구현.
- [ ] **Step 4:** 같은 명령 → PASS.
- [ ] **Step 5:** Commit `feat(core): student number composition rule`.

### Task 3: 명단 행 검증

**Files:**
- Create: `src/OcrMasterpiece.Core/Roster/RosterRow.cs`, `RosterValidator.cs`
- Test: `tests/OcrMasterpiece.Core.Tests/Roster/RosterValidatorTests.cs`

**Interfaces:**
- Consumes: `StudentNumberRule`.
- Produces:
  - `public sealed record RosterRow(int SourceRow, string? StudentNumber, string? Name, string? Grade, string? ClassNo, string? Number, string? ClassLabel, bool StudentNumberLeadingZeroUncertain = false)` — 셀 원문 문자열(트림 전).
  - `public enum RosterIssueKind { MissingName, MissingIdentity, InvalidNumber, DuplicateStudentNumber, PartialRow, StudentNumberMismatch, LeadingZeroUncertain }`
  - `public sealed record RosterIssue(int SourceRow, RosterIssueKind Kind, bool IsError, string Message)`
  - `public sealed record ValidRosterRow(int SourceRow, string StudentNumber, string Name, int? Grade, int? ClassNo, int? Number, string? ClassLabel, bool StudentNumberComposed)`
  - `public sealed record RosterValidationResult(IReadOnlyList<ValidRosterRow> Rows, IReadOnlyList<RosterIssue> Issues)`; `bool HasErrors`.
  - `public static RosterValidationResult RosterValidator.Validate(IEnumerable<RosterRow> rows, StudentNumberRule rule)`

규칙:
- 모든 셀 트림. 모든 셀이 비면 건너뜀. 이름만 비거나 이름만 있으면 `PartialRow`/`MissingName`/`MissingIdentity` 오류.
- 학번 있으면 그대로(숫자만 허용, 아니면 `InvalidNumber` 오류). 없고 학년·반·번호가 모두 양의 정수면 `rule.Compose`, `StudentNumberComposed=true`. 둘 다 없으면 `MissingIdentity` 오류.
- 학번과 학년·반·번호 모두 있고 `rule.Compose` 결과와 다르면 `StudentNumberMismatch` 경고(IsError=false), 학번 열 값 사용.
- 같은 학번 둘 이상 → 해당 행 전부 `DuplicateStudentNumber` 오류, `Rows`에서 제외.
- `StudentNumberLeadingZeroUncertain` → `LeadingZeroUncertain` 경고.

- [ ] **Step 1: 실패 테스트** (각 테스트는 합성 행 사용)

```csharp
[Fact] public void Uses_student_number_column_verbatim()
// Row("0107","가나다",null,null,null,null) → Rows[0].StudentNumber == "0107", StudentNumberComposed == false

[Fact] public void Composes_from_grade_class_number_when_no_student_number()
// Row(null,"가나다","2","10","1",null) → "21001", StudentNumberComposed == true

[Fact] public void Missing_identity_is_error()
// Row(null,"가나다","2",null,"1",null) → Issues 한 건 Kind==MissingIdentity, IsError, Rows 비어 있음

[Fact] public void Skips_blank_rows_and_reports_partial_rows()
// 행1 모두 null/공백 → 무시; 행2 ("2201", null, ...) → MissingName 오류; Rows.Count==0, Issues.Count==1

[Fact] public void Flags_duplicate_student_numbers()
// "2201" 두 행 → Issues 2건 DuplicateStudentNumber, Rows 비어 있음

[Fact] public void Warns_when_student_number_disagrees_with_grade_class_number()
// Row("2202","가나다","2","2","1") → Rows[0].StudentNumber=="2202", Issues 1건 StudentNumberMismatch, IsError==false, HasErrors==false

[Fact] public void Non_digit_student_number_is_error()
// "22O1"(영문 O) → InvalidNumber

[Fact] public void Leading_zero_uncertain_becomes_warning()
```

- [ ] **Step 2:** Run `dotnet test --filter RosterValidatorTests` → FAIL.
- [ ] **Step 3:** 구현.
- [ ] **Step 4:** PASS.
- [ ] **Step 5:** Commit `feat(core): roster row validation`.

### Task 4: 명단 XLSX 읽기와 샘플 생성

**Files:**
- Create: `src/OcrMasterpiece.Infrastructure/Xlsx/RosterXlsxReader.cs`, `RosterSampleWriter.cs`
- Test: `tests/OcrMasterpiece.Infrastructure.Tests/Xlsx/RosterXlsxTests.cs`, 테스트 헬퍼 `XlsxBuilder.cs`(Open XML로 셀 값·서식 지정 워크북 생성)

**Interfaces:**
- Consumes: `RosterRow`.
- Produces:
  - `public sealed record RosterSheet(IReadOnlyList<RosterRow> Rows, IReadOnlyList<string> MissingRequiredHeaders, string SheetName)`
  - `public static RosterSheet RosterXlsxReader.Read(Stream xlsx)`
  - `public static void RosterSampleWriter.Write(Stream output)`

머리글 인식: 첫 시트 중 이름 머리글을 가진 첫 시트의 첫 행. 공백·줄바꿈 제거 후 비교. 별칭: 학번{학번}, 이름{이름, 성명}, 학년{학년}, 반{반}, 번호{번호, 출석번호}, 학급{학급, 학반}. 이름 머리글이 없으면 `MissingRequiredHeaders`에 "이름". 학번 열도 (학년·반·번호) 전부도 없으면 "학번 또는 학년·반·번호".

셀 → 문자열:
- 공유·인라인 문자열: 그대로.
- 숫자 셀 + 숫자 서식이 `0`만으로 된 사용자 서식(`"0000"`, `"00000"`): 그 길이로 0 채움.
- 숫자 셀 + 일반 서식: 정수 문자열. 학번 열이면 같은 열 최장 학번보다 짧을 때 `StudentNumberLeadingZeroUncertain=true`.

샘플: 시트 `명단` 머리글 `학번, 이름, 학급, 학년, 반, 번호`, 학번 열 서식 텍스트(numFmtId 49), 예시 3행 `0107 가상학생1 1-1 1 1 7`, `01008 가상학생2 10-1 10 1 8`(5자리 예시), `2201 가상학생3 (빈칸) 2 2 1`. 시트 `작성 안내`에 한국어 안내 5줄(필수 열 규칙, 학번 텍스트, 학번 없으면 학년·반·번호, 예시 행 삭제, 미리보기 확인).

- [ ] **Step 1: 실패 테스트**

```csharp
[Fact] public void Sample_round_trips_with_leading_zeros()
// Write → Read: Rows의 StudentNumber == ["0107","01008","2201"], MissingRequiredHeaders 비어 있음, SheetName=="명단"

[Fact] public void Reads_grade_class_number_only_sheet()
// 머리글 학년,반,번호,이름 (숫자 셀) → StudentNumber null, Grade "2", ClassNo "2", Number "1"

[Fact] public void Reads_header_aliases_and_whitespace()
// 머리글 " 학번 ", "성 명", "출석번호" → 인식

[Fact] public void Zero_padded_number_format_keeps_leading_zero()
// 숫자 107 + 서식 "0000" → "0107"

[Fact] public void General_numeric_short_student_number_is_flagged()
// 학번 숫자 셀 107, 2201 → 107 행 LeadingZeroUncertain true, 2201 행 false

[Fact] public void Missing_name_header_is_reported()
```

- [ ] **Step 2:** `dotnet test tests/OcrMasterpiece.Infrastructure.Tests` → FAIL.
- [ ] **Step 3:** 구현(`SpreadsheetDocument.Open(stream,false)`, `WorkbookStylesPart`의 `NumberingFormats`로 서식 판별).
- [ ] **Step 4:** PASS.
- [ ] **Step 5:** Commit `feat(infra): roster xlsx reader and sample writer`.

### Task 5: 학급 결정

**Files:**
- Create: `src/OcrMasterpiece.Core/Roster/ClassAssigner.cs`
- Test: `tests/OcrMasterpiece.Core.Tests/Roster/ClassAssignerTests.cs`

**Interfaces:**
- Consumes: `ValidRosterRow`.
- Produces:
  - `public sealed record PrefixMapping(string Prefix, string ClassLabel)`
  - `public sealed record ClassAssignment(int SourceRow, string? ClassLabel, string? Problem)`
  - `public static IReadOnlyList<ClassAssignment> ClassAssigner.Assign(IReadOnlyList<ValidRosterRow> rows, IReadOnlyList<PrefixMapping> prefixes)`
  - `public static IReadOnlyList<string> ClassAssigner.ValidatePrefixes(IReadOnlyList<PrefixMapping> prefixes)` — 같은 접두사가 서로 다른 학급에 지정되면 문제 문구 반환.
  - 학년·반으로 만든 학급 표시: `$"{grade}-{classNo}"`.

- [ ] **Step 1: 실패 테스트**: `ClassLabel_column_wins`, `Grade_class_used_when_no_label` (`"2-10"`), `Longest_prefix_wins` (접두사 `21`→`2-1`, `210`→`2-10`, 학번 `21001` → `2-10`), `Same_prefix_two_classes_is_reported`, `Unassigned_row_reports_problem` (학급 결정 불가 → `ClassLabel null`, Problem not null).
- [ ] **Step 2–4:** FAIL → 구현 → PASS.
- [ ] **Step 5:** Commit `feat(core): class assignment`.

### Task 6: 학기·명단 저장과 재가져오기 차이

**Files:**
- Create: `src/OcrMasterpiece.Core/Domain/{Term,Student,ClassRoom,RosterEntry}.cs`, `src/OcrMasterpiece.Core/Roster/RosterDiff.cs`, `src/OcrMasterpiece.Infrastructure/Storage/{Database,RosterRepository}.cs`
- Test: `tests/OcrMasterpiece.Core.Tests/Roster/RosterDiffTests.cs`, `tests/OcrMasterpiece.Infrastructure.Tests/Storage/RosterRepositoryTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record Term(int SchoolYear, int Semester)` (Semester 1 또는 2); `override string ToString()` → `"2026학년도 1학기"`.
  - `public sealed record RosterEntry(Guid StudentId, Term Term, string StudentNumber, string Name, int? Grade, int? ClassNo, int? Number, string ClassLabel, DateOnly? EnrolledOn, DateOnly? WithdrawnOn)`
  - `public sealed record RosterDiff(IReadOnlyList<ValidRosterRow> Added, IReadOnlyList<(RosterEntry Existing, ValidRosterRow Incoming)> Changed, IReadOnlyList<RosterEntry> Missing, IReadOnlyList<(RosterEntry Existing, ValidRosterRow Incoming)> Unchanged)`
  - `public static RosterDiff RosterDiff.Compute(IReadOnlyList<RosterEntry> existing, IReadOnlyList<(ValidRosterRow Row, string ClassLabel)> incoming)` — 학번으로 짝짓기. 이름·학급·학년·반·번호 중 하나라도 다르면 Changed. 같은 학번은 기존 StudentId 유지.
  - `public sealed class Database(string path)`: `SqliteConnection Open()`, `void Migrate()` — 테이블 `terms`, `students(id TEXT PK)`, `roster_entries(student_id, school_year, semester, student_number TEXT, name, grade, class_no, number, class_label, enrolled_on, withdrawn_on, PRIMARY KEY(student_id, school_year, semester), UNIQUE(school_year, semester, student_number))`, `schema_version`.
  - `public sealed class RosterRepository(Database db)`: `IReadOnlyList<Term> ListTerms()`, `void AddTerm(Term)`, `IReadOnlyList<RosterEntry> Load(Term)`, `void Apply(Term term, RosterDiff diff, IReadOnlySet<Guid> withdrawStudentIds, DateOnly withdrawOn)` — Added는 새 GUID, Changed는 갱신, Missing 중 교사가 고른 학생만 `withdrawn_on` 기록(나머지는 그대로). 한 트랜잭션.

- [ ] **Step 1: 실패 테스트**
  - `RosterDiffTests`: `New_number_is_added`, `Missing_number_is_reported_not_deleted`, `Name_change_is_changed_and_keeps_student_id`.
  - `RosterRepositoryTests`(임시 파일 DB): `Apply_then_load_preserves_leading_zero` (`"0107"` 저장 후 그대로), `Missing_student_withdrawn_only_when_selected`, `Terms_are_isolated` (2026-1에 넣은 학생이 2026-2 Load에 없음), `Migrate_is_idempotent`.
- [ ] **Step 2–4:** FAIL → 구현 → PASS.
- [ ] **Step 5:** Commit `feat: term-scoped roster storage and reimport diff`.

### Task 7: 식별 칸 대조

**Files:**
- Create: `src/OcrMasterpiece.Core/Matching/{IdFieldReading,HangulDistance,StudentMatcher}.cs`
- Test: `tests/OcrMasterpiece.Core.Tests/Matching/{HangulDistanceTests,StudentMatcherTests}.cs`

**Interfaces:**
- Consumes: `RosterEntry`.
- Produces:
  - `public sealed record IdFieldReading(string? StudentNumber, int? Grade, int? ClassNo, int? Number, string? Name)` — 인식값 + 과제 고정값을 합친 결과.
  - `public static int HangulDistance.Compute(string a, string b)` — 완성형 한글을 초·중·종성으로 분해한 뒤 Levenshtein.
  - `public enum MatchOutcome { AutoLinked, NeedsReview, NoCandidate }`
  - `public sealed record MatchCandidate(RosterEntry Entry, int Score, IReadOnlyList<string> Reasons)` — 점수 높을수록 유력.
  - `public sealed record MatchResult(MatchOutcome Outcome, RosterEntry? Linked, IReadOnlyList<MatchCandidate> Candidates, IReadOnlyList<string> Conflicts)`
  - `public static MatchResult StudentMatcher.Match(IdFieldReading reading, IReadOnlyList<RosterEntry> targets)`

판정:
- 칸별로 가리키는 학생 집합을 구한다: 학번 정확 일치, (학년·)반·번호 정확 일치, 이름 정확 일치.
- 읽힌 칸이 전부 같은 단 한 학생을 가리키고 그 학생이 이름 칸과도 정확히 일치(이름 칸이 읽혔을 때)하면 `AutoLinked`.
- 반과 학번처럼 같은 정보를 담은 칸이 서로 다른 학생을 가리키거나, 학번이 가리키는 학생의 반이 읽힌 반과 다르면 `Conflicts`에 사유를 넣고 `NeedsReview`.
- 그 밖은 후보 최대 5명: 학번 편집 거리 ≤1, 이름 `HangulDistance` ≤2, 반·번호 일치를 점수로 합산해 정렬. 후보가 없으면 `NoCandidate`.

- [ ] **Step 1: 실패 테스트**

```csharp
[Fact] public void Hangul_distance_counts_jamo() => Assert.Equal(1, HangulDistance.Compute("도민솔", "도미솔")); // 종성 ㄴ 하나
[Fact] public void Exact_number_and_name_auto_links()
[Fact] public void Class_number_and_name_auto_links_without_student_number() // 학년 고정 2, 반 2, 번호 1, 이름 → 2201 학생
[Fact] public void Field_conflict_blocks_auto_link() // 반=1, 학번=2201(2반 학생) → NeedsReview, Conflicts 1건 이상
[Fact] public void Misread_digit_gives_candidates_not_link() // 학번 2210 읽힘, 실제 2201 학생 이름 정확 → NeedsReview, Candidates[0] 2201
[Fact] public void Homonyms_need_review() // 동명이인 2명, 학번 없음 → NeedsReview, Candidates 2명
[Fact] public void Nothing_close_is_no_candidate()
```

- [ ] **Step 2–4:** FAIL → 구현 → PASS.
- [ ] **Step 5:** Commit `feat(core): id field matching`.

### Task 8: WPF 명단 화면

**Files:**
- Create: `src/OcrMasterpiece.App/ViewModels/RosterViewModel.cs`, `Views/RosterView.xaml(.cs)`, `Services/IFileDialogService.cs`, `Services/FileDialogService.cs`
- Modify: `MainWindow.xaml`(학기 선택 + 명단 탭), `App.xaml.cs`(DB 경로 생성·`Migrate`)
- Test: `tests/OcrMasterpiece.App.Tests/RosterViewModelTests.cs`

**Interfaces:**
- Consumes: `RosterXlsxReader`, `RosterSampleWriter`, `RosterValidator`, `ClassAssigner`, `RosterDiff`, `RosterRepository`.
- Produces: `RosterViewModel(RosterRepository repo, IFileDialogService dialogs)` with
  - `ObservableCollection<Term> Terms`, `Term? SelectedTerm`, `AddTermCommand(int year, int semester)`
  - `SaveSampleCommand` → `dialogs.PickSavePath("학생명단_양식.xlsx")` 후 `RosterSampleWriter.Write`
  - `ImportCommand` → `dialogs.PickOpenPath()` 후 읽기·검증·학급 결정·차이 계산 → `Preview`(`ObservableCollection<PreviewRow>`: 학번, 이름, 학급, 조합 여부, 문제 문구), `Issues`
  - `int ClassPad`, `int NumberPad` 변경 시 미리보기 재계산
  - `ObservableCollection<PrefixMapping> Prefixes`
  - `ObservableCollection<MissingStudentChoice> Missing` (`RosterEntry Entry`, `bool Withdraw`), `DateOnly WithdrawOn`
  - `ApplyCommand` — `Issues`에 오류가 있거나 학급 미결정 행이 있으면 실행 불가.
  - `ObservableCollection<RosterEntry> Entries` — 현재 학기 명단.

- [ ] **Step 1: 실패 테스트**(가짜 `IFileDialogService`, 임시 DB, Task 4 헬퍼로 만든 XLSX)
  - `Import_grade_class_number_sheet_previews_composed_numbers` → Preview 학번 `"2201"`, 조합 표시 true.
  - `Changing_number_pad_recomputes_preview` → NumberPad=3 후 `"22001"`.
  - `Apply_disabled_when_errors` / `Apply_saves_and_reloads_entries`.
  - `Reimport_lists_missing_students`.
- [ ] **Step 2–4:** FAIL → 구현 → PASS.
- [ ] **Step 5:** XAML: 왼쪽 학기 목록·추가, 오른쪽 명단 탭(버튼: 샘플 XLSX 저장, 명단 XLSX 가져오기, 적용 / 반·번호 자릿수 콤보 / 접두사 표 / 미리보기 DataGrid / 빠진 학생 체크 목록과 전출일). `dotnet build` 경고 0, 앱 실행해 창이 뜨는지 확인.
- [ ] **Step 6:** Commit `feat(app): roster screen`.

### Task 9: 마일스톤 검증

- [ ] **Step 1:** `dotnet test` 전체 PASS, `dotnet build -c Release` 경고 0.
- [ ] **Step 2:** Codex(herdr 옆 창)에 브랜치 리뷰와 독립 검증 요청: 합성 XLSX 3종(학번형, 학년·반·번호형, 혼합·오류형)을 직접 만들어 앱 로직(테스트 프로젝트 경유)으로 가져오기 결과를 확인. 실제 학생 자료·파일명은 사용 금지.
- [ ] **Step 3:** 지적 사항 수정 후 Commit.
