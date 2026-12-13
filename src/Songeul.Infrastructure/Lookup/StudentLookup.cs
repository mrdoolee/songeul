using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Infrastructure.Export;
using Songeul.Infrastructure.Storage;
using static Songeul.Infrastructure.Storage.SqlHelpers;

namespace Songeul.Infrastructure.Lookup;

/// <summary>학생 조회 링크 상태. Code는 현재 유효한 코드(보호 저장소에서 풀어 낸 값, 없으면 null).</summary>
public sealed record LookupCode(Guid StudentId, Term Term, string PublicId, string? Code, DateTime? IssuedAt, DateTime? RevokedAt,
    string? Deployment = null, string? PendingCode = null, int LinkVersion = LookupRepository.CurrentLinkVersion, string? IssuedNumber = null)
{
    public bool Active => Code is not null && RevokedAt is null;

    /// <summary>이 웹 앱 배포에 등록한 링크인지(링크 방식은 따지지 않음).</summary>
    public bool IssuedFor(string? webAppUrl) => Active && PendingCode is null && webAppUrl is not null && Deployment == LookupRepository.DeploymentKey(webAppUrl);

    /// <summary>이 웹 앱 배포에서 지금 열리는 링크인지(학번을 함께 확인하는 지금 방식으로 발급한 링크).</summary>
    public bool ActiveFor(string? webAppUrl) => IssuedFor(webAppUrl) && LinkVersion >= LookupRepository.CurrentLinkVersion;

    /// <summary>발급할 때의 학번과 지금 학번이 같은지(명단에서 학번을 고치면 링크 해시가 맞지 않아 다시 발급해야 한다).</summary>
    public bool NumberMatches(string studentNumber) => IssuedNumber == LookupRepository.NormalizeNumber(studentNumber);
}

/// <summary>조회코드·무작위 학생 ID·현황 전송 기록 저장소. 코드는 현재 Windows 사용자만 풀 수 있게(DPAPI) 저장한다.</summary>
public sealed class LookupRepository(Database db)
{
    // 예전 이름(OCR Masterpiece) 때 저장한 값도 풀 수 있게 바꾸지 않는다.
    private static readonly byte[] Entropy = "OcrMasterpiece.v2.lookup"u8.ToArray();

    public IReadOnlyList<LookupCode> List(Term term)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, "SELECT student_id, public_id, code_protected, issued_at, revoked_at, deployment, pending_protected, link_version, issued_number FROM lookup_codes WHERE school_year = $y AND semester = $s",
            ("$y", term.SchoolYear), ("$s", term.Semester));
        using var r = cmd.ExecuteReader();
        var list = new List<LookupCode>();
        while (r.Read())
            list.Add(new LookupCode(Guid.Parse(r.GetString(0)), term, r.GetString(1), r.IsDBNull(2) ? null : Unprotect(r.GetString(2)),
                r.IsDBNull(3) ? null : Time(r.GetString(3)), r.IsDBNull(4) ? null : Time(r.GetString(4)),
                r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : Unprotect(r.GetString(6)), r.GetInt32(7),
                r.IsDBNull(8) ? null : r.GetString(8)));
        return list;
    }

    public LookupCode? Get(Guid studentId, Term term) => List(term).FirstOrDefault(c => c.StudentId == studentId);

    /// <summary>배포 주소를 구분하는 값(주소 자체는 저장하지 않는다).</summary>
    public static string DeploymentKey(string url) => Hash(url.Trim().TrimEnd('/'))[..16];

    /// <summary>보낼 새 코드를 먼저 보호 저장소에 둔다(응답을 못 받아도 같은 코드로 다시 등록할 수 있게).</summary>
    public void SavePending(Guid studentId, Term term, string code)
    {
        using var c = db.Open();
        Run(c, null, "UPDATE lookup_codes SET pending_protected = $p WHERE student_id = $id AND school_year = $y AND semester = $s",
            ("$p", Protect(code)), ("$id", studentId.ToString()), ("$y", term.SchoolYear), ("$s", term.Semester));
    }

    /// <summary>
    /// 발급할 코드를 잡아 둔다: 그 학기 명단에 있는지 확인하고, 무작위 ID와 보낼 코드(지난번에 못 보낸 코드가 있으면 그 코드)를
    /// 한 트랜잭션으로 저장한다. 명단에 없는 학생(그사이 지운 학생)이면 null.
    /// </summary>
    public (string PublicId, string Code)? ReserveIssue(Guid studentId, Term term)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        (string, object?)[] args = [("$id", studentId.ToString()), ("$y", term.SchoolYear), ("$s", term.Semester)];
        using (var check = Command(c, tx, "SELECT COUNT(*) FROM roster_entries WHERE student_id = $id AND school_year = $y AND semester = $s", args))
            if ((long)check.ExecuteScalar()! == 0) return null;
        string? publicId = null, pending = null;
        using (var cmd = Command(c, tx, "SELECT public_id, pending_protected FROM lookup_codes WHERE student_id = $id AND school_year = $y AND semester = $s", args))
        using (var r = cmd.ExecuteReader())
            if (r.Read())
            {
                publicId = r.GetString(0);
                pending = r.IsDBNull(1) ? null : Unprotect(r.GetString(1));
            }
        if (publicId is null)
        {
            publicId = Token(9);
            Run(c, tx, "INSERT INTO lookup_codes (student_id, school_year, semester, public_id) VALUES ($id, $y, $s, $p)", [.. args, ("$p", publicId)]);
        }
        var code = pending ?? NewCode();
        Run(c, tx, "UPDATE lookup_codes SET pending_protected = $p WHERE student_id = $id AND school_year = $y AND semester = $s", [.. args, ("$p", Protect(code))]);
        tx.Commit();
        return (publicId, code);
    }

    /// <summary>학생의 무작위 ID(시트에 쓰는 값). 없으면 만든다. 학기마다 다르다.</summary>
    public string EnsurePublicId(Guid studentId, Term term)
    {
        using var c = db.Open();
        using (var cmd = Command(c, null, "SELECT public_id FROM lookup_codes WHERE student_id = $id AND school_year = $y AND semester = $s",
                   ("$id", studentId.ToString()), ("$y", term.SchoolYear), ("$s", term.Semester)))
            if (cmd.ExecuteScalar() is string existing) return existing;
        var id = Token(9);
        Run(c, null, "INSERT INTO lookup_codes (student_id, school_year, semester, public_id) VALUES ($id, $y, $s, $p)",
            ("$id", studentId.ToString()), ("$y", term.SchoolYear), ("$s", term.Semester), ("$p", id));
        return id;
    }

    /// <summary>웹 앱이 등록을 확인한 코드를 현재 코드로 둔다.</summary>
    public void SaveCode(Guid studentId, Term term, string code, string deployment, string studentNumber)
    {
        using var c = db.Open();
        Run(c, null, "UPDATE lookup_codes SET code_protected = $c, code_hash = $h, issued_at = $now, revoked_at = NULL, deployment = $d, pending_protected = NULL, link_version = $v, issued_number = $n WHERE student_id = $id AND school_year = $y AND semester = $s",
            ("$c", Protect(code)), ("$h", Hash(code)), ("$now", Now()), ("$d", deployment), ("$v", CurrentLinkVersion), ("$n", NormalizeNumber(studentNumber)), ("$id", studentId.ToString()), ("$y", term.SchoolYear), ("$s", term.Semester));
    }

    public void Revoke(Guid studentId, Term term)
    {
        using var c = db.Open();
        Run(c, null, "UPDATE lookup_codes SET code_protected = NULL, code_hash = NULL, pending_protected = NULL, revoked_at = $now WHERE student_id = $id AND school_year = $y AND semester = $s",
            ("$now", Now()), ("$id", studentId.ToString()), ("$y", term.SchoolYear), ("$s", term.Semester));
    }

    /// <summary>학생 페이지에 보일 과제 설정(교사가 정한 순서와 보이기). 정하지 않은 과제는 목록에 없다.</summary>
    public IReadOnlyList<LayoutItem> LoadLayout(Term term)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, "SELECT assignment_id, position, visible FROM lookup_layout WHERE school_year = $y AND semester = $s ORDER BY position",
            ("$y", term.SchoolYear), ("$s", term.Semester));
        using var r = cmd.ExecuteReader();
        var list = new List<LayoutItem>();
        while (r.Read()) list.Add(new LayoutItem(Guid.Parse(r.GetString(0)), r.GetInt32(1), r.GetInt64(2) != 0));
        return list;
    }

    /// <summary>그 학기의 설정을 통째로 바꾼다.</summary>
    public void SaveLayout(Term term, IReadOnlyList<LayoutItem> items)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        Run(c, tx, "DELETE FROM lookup_layout WHERE school_year = $y AND semester = $s", ("$y", term.SchoolYear), ("$s", term.Semester));
        foreach (var i in items)
            Run(c, tx, "INSERT INTO lookup_layout (school_year, semester, assignment_id, position, visible) VALUES ($y, $s, $a, $p, $v)",
                ("$y", term.SchoolYear), ("$s", term.Semester), ("$a", i.AssignmentId.ToString()), ("$p", i.Position), ("$v", i.Visible ? 1 : 0));
        tx.Commit();
    }

    /// <summary>앱에서 지운 과제를 그 웹 앱 배포의 시트에서도 지울 목록에 넣는다(그 배포가 지웠다고 답할 때까지 남는다).</summary>
    public void QueueRemoval(Term term, string sheetId, string deployment)
    {
        using var c = db.Open();
        Run(c, null, "INSERT OR IGNORE INTO lookup_pending_removals (school_year, semester, sheet_id, deployment) VALUES ($y, $s, $id, $d)",
            ("$y", term.SchoolYear), ("$s", term.Semester), ("$id", sheetId), ("$d", deployment));
    }

    /// <summary>그 배포에서 지울 과제(배포를 바꾸었으면 예전 배포의 것은 나오지 않는다).</summary>
    public IReadOnlyList<(Term Term, string SheetId)> PendingRemovals(string deployment)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, "SELECT school_year, semester, sheet_id FROM lookup_pending_removals WHERE deployment = $d", ("$d", deployment));
        using var r = cmd.ExecuteReader();
        var list = new List<(Term, string)>();
        while (r.Read()) list.Add((new Term(r.GetInt32(0), r.GetInt32(1)), r.GetString(2)));
        return list;
    }

    public void DropRemoval(Term term, string sheetId, string deployment)
    {
        using var c = db.Open();
        Run(c, null, "DELETE FROM lookup_pending_removals WHERE school_year = $y AND semester = $s AND sheet_id = $id AND deployment = $d",
            ("$y", term.SchoolYear), ("$s", term.Semester), ("$id", sheetId), ("$d", deployment));
    }

    public string? LastPushHash(Guid assignmentId)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, "SELECT payload_hash FROM status_pushes WHERE assignment_id = $a", ("$a", assignmentId.ToString()));
        return cmd.ExecuteScalar() as string;
    }

    public void RecordPush(Guid assignmentId, string payloadHash)
    {
        using var c = db.Open();
        Run(c, null, """
            INSERT INTO status_pushes (assignment_id, payload_hash, pushed_at) VALUES ($a, $h, $now)
            ON CONFLICT (assignment_id) DO UPDATE SET payload_hash = excluded.payload_hash, pushed_at = excluded.pushed_at
            """, ("$a", assignmentId.ToString()), ("$h", payloadHash), ("$now", Now()));
    }

    /// <summary>링크 방식. 2: 시트에 SHA-256(조회코드 + 줄바꿈 + 학번)을 두어, 링크와 학번을 함께 알아야 열린다.</summary>
    public const int CurrentLinkVersion = 2;

    /// <summary>학번 표기를 맞춘다: 공백·하이픈을 빼고 앞의 0을 지운다(gas/Logic.js의 normNumber_와 같다).</summary>
    public static string NormalizeNumber(string? number)
        => System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(number ?? "", @"[\s-]", ""), "^0+(?=.)", "");

    /// <summary>시트에 두는 링크 해시. 학번은 조회코드와 함께 해시해서, 시트만으로는 학번을 알 수 없다.</summary>
    public static string LinkHash(string code, string studentNumber) => Hash(code + "\n" + NormalizeNumber(studentNumber));

    /// <summary>조회코드: 128비트 무작위, URL에 그대로 쓰는 문자만.</summary>
    public static string NewCode() => Token(16);

    public static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code))).ToLowerInvariant();

    private static string Token(int bytes)
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Protect(string code)
        => Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(code), Entropy, DataProtectionScope.CurrentUser));

    private static string? Unprotect(string value)
    {
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }

    private static DateTime Time(string s) => DateTime.Parse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
}

/// <summary>교사 소유 Apps Script 웹 앱 호출. 실패하면 Error에 이유.</summary>
public sealed record GasResult(bool Ok, string? Error, JsonNode? Body);

public interface IGasClient
{
    Task<GasResult> PostAsync(string url, JsonObject payload, CancellationToken cancellation);
}

public sealed class GasClient(HttpClient http) : IGasClient
{
    /// <summary>
    /// 앱이 쓰는 HTTP 클라이언트. 리디렉트를 자동으로 따라가지 않는다. 교사 토큰(본문)이나 API 키(머리글)가
    /// 예상하지 못한 곳으로 다시 보내지지 않게 한다. Apps Script 응답 리디렉트는 GasClient가 직접 확인해 따라간다.
    /// </summary>
    public static HttpClient CreateHttpClient()
        => new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Apps Script가 결과를 내주는 곳(POST 뒤 302로 보낸다). https의 이 호스트로만, 본문 없이 따라간다.</summary>
    public static bool IsResponseUrl(Uri? uri)
        => uri is { IsAbsoluteUri: true } && uri.Scheme == Uri.UriSchemeHttps && uri.Port == 443 && string.IsNullOrEmpty(uri.UserInfo)
           && (string.Equals(uri.Host, "script.googleusercontent.com", StringComparison.OrdinalIgnoreCase)
               || string.Equals(uri.Host, "script.google.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Apps Script 웹 앱 배포 주소인지(호스트·경로를 정확히 본다). 다른 주소로는 교사 토큰을 보내지 않는다.</summary>
    public static bool IsWebAppUrl(string? url, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u)) return false;
        uri = u;
        return u.Scheme == Uri.UriSchemeHttps && u.Port == 443 && string.Equals(u.Host, "script.google.com", StringComparison.OrdinalIgnoreCase)
               && System.Text.RegularExpressions.Regex.IsMatch(u.AbsolutePath, @"^/(a/[^/]+/)?macros/s/[A-Za-z0-9_-]{20,}/exec$")
               && string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.Fragment) && string.IsNullOrEmpty(u.UserInfo);
    }

    public async Task<GasResult> PostAsync(string url, JsonObject payload, CancellationToken cancellation)
    {
        if (!IsWebAppUrl(url, out var uri))
            return new GasResult(false, "웹 앱 주소는 https://script.google.com/macros/s/…/exec 형식이어야 합니다.", null);
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timer.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            using var content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
            using var posted = await http.PostAsync(uri, content, timer.Token).ConfigureAwait(false);
            using var redirected = await FollowAsync(uri, posted, timer.Token).ConfigureAwait(false);
            if (redirected is null && IsRedirect(posted.StatusCode))
                return new GasResult(false, "웹 앱이 예상하지 못한 주소로 보냈습니다. 배포 주소와 접근 권한(모든 사용자)을 확인하세요.", null);
            var response = redirected ?? posted;
            var text = await response.Content.ReadAsStringAsync(timer.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new GasResult(false, $"웹 앱이 오류를 돌려주었습니다({(int)response.StatusCode}).", null);
            JsonNode? body;
            try { body = JsonNode.Parse(text); }
            catch (JsonException) { return new GasResult(false, "웹 앱 응답을 읽지 못했습니다. 배포 주소와 접근 권한(모든 사용자)을 확인하세요.", null); }
            var ok = body?["ok"]?.GetValue<bool>() == true;
            var error = body?["error"]?.GetValue<string>();
            return new GasResult(ok, ok ? null : error switch
            {
                "unauthorized" => StudentLookupService.NotThisCode,
                "not-configured" => "손글 앱의 [코드 복사]로 받은 코드를 붙여 넣으세요.",
                _ => error ?? "알 수 없는 오류",
            }, body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new GasResult(false, "웹 앱에 연결하지 못했습니다: " + ex.Message, null);
        }
    }

    private static bool IsRedirect(System.Net.HttpStatusCode status) => (int)status is >= 300 and < 400;

    /// <summary>리디렉트면 허용한 Google 응답 주소일 때만 GET으로 한 번 따라간다. 아니면 null.</summary>
    private async Task<HttpResponseMessage?> FollowAsync(Uri from, HttpResponseMessage response, CancellationToken cancellation)
    {
        if (!IsRedirect(response.StatusCode) || response.Headers.Location is not Uri location) return null;
        var target = location.IsAbsoluteUri ? location : new Uri(from, location);
        if (!IsResponseUrl(target)) return null;
        return await http.GetAsync(target, cancellation).ConfigureAwait(false);
    }
}

/// <summary>학생 페이지에 보일 과제 하나의 순서와 보이기.</summary>
public sealed record LayoutItem(Guid AssignmentId, int Position, bool Visible);

/// <summary>학생 페이지의 과제 한 줄(앱 화면용): 과제와 보이기.</summary>
public sealed record LayoutEntry(Assignment Assignment, bool Visible);

/// <summary>교사용 제출 현황표 한 줄: 과제, 학생 페이지에 보이는지, 학생별 표시(학생 순서는 표를 만들 때 준 순서).</summary>
public sealed record StatusGridRow(Assignment Assignment, bool Visible, IReadOnlyList<string> Cells);

/// <summary>학생이 쓴 답 하나(문항 이름과 최종 답).</summary>
public sealed record AnswerItem(string Question, string Answer);

/// <summary>한 학생의 과제 현황 전송 행. 답은 정한 문항이 있는 과제의 처리된 제출본만.</summary>
public sealed record StatusRow(RosterEntry Student, string PublicId, string Status, IReadOnlyList<AnswerItem> Answers);

/// <summary>조회코드 발급·갱신·폐기와 과제별 제출 현황 전송.</summary>
public sealed class StudentLookupService(LookupRepository repo, IGasClient gas, SubmissionOverview overview, AssignmentRepository assignments, RosterRepository roster)
{
    public static string TermKey(Term t) => $"{t.SchoolYear}-{t.Semester}";

    public const string CodeParameter = "k";

    public static string Link(string webAppUrl, string code)
        => new UriBuilder(webAppUrl.Trim()) { Query = CodeParameter + "=" + Uri.EscapeDataString(code), Fragment = "" }.Uri.AbsoluteUri;

    /// <summary>
    /// 새 조회코드를 발급하거나 갱신한다. 웹 앱에 새 해시를 먼저 등록하고, 성공했을 때만 PC에 저장한다
    /// (성공하면 이전 코드·링크·QR은 더 이상 쓸 수 없다).
    /// </summary>
    public async Task<string?> IssueAsync(string url, string token, RosterEntry student, CancellationToken cancellation)
    {
        // 지난번에 보내고 응답을 못 받은 코드가 있으면 그 코드를 다시 등록한다(같은 해시라 몇 번 보내도 같다).
        // 명단 확인과 코드 예약을 한 번에 해서, 그사이 지운 학생에게 코드를 만들지 않는다(예약한 뒤에는 삭제가 막힌다).
        if (repo.ReserveIssue(student.StudentId, student.Term) is not { } reserved)
            return "명단에서 지운 학생이라 링크를 만들지 않았습니다.";
        var (publicId, code) = reserved;
        var result = await gas.PostAsync(url, new JsonObject
        {
            ["token"] = token, ["action"] = "setCode", ["term"] = TermKey(student.Term), ["publicId"] = publicId, ["codeHash"] = LookupRepository.LinkHash(code, student.StudentNumber),
        }, cancellation).ConfigureAwait(false);
        if (!result.Ok) return result.Error;
        repo.SaveCode(student.StudentId, student.Term, code, LookupRepository.DeploymentKey(url), student.StudentNumber);
        return null;
    }

    public async Task<string?> RevokeAsync(string url, string token, RosterEntry student, CancellationToken cancellation)
    {
        var publicId = repo.EnsurePublicId(student.StudentId, student.Term);
        var result = await gas.PostAsync(url, new JsonObject
        {
            ["token"] = token, ["action"] = "revoke", ["term"] = TermKey(student.Term), ["publicId"] = publicId,
        }, cancellation).ConfigureAwait(false);
        if (!result.Ok) return result.Error;
        repo.Revoke(student.StudentId, student.Term);
        return null;
    }

    /// <summary>
    /// 새 주소에 토큰을 보내기 전에, 그 웹 앱이 같은 교사 토큰을 가진 코드인지 확인한다(토큰은 보내지 않는다).
    /// 맞으면 null, 아니면 이유.
    /// </summary>
    public async Task<string?> VerifyAsync(string url, string token, CancellationToken cancellation)
    {
        var nonce = LookupRepository.NewCode();
        var result = await gas.PostAsync(url, new JsonObject { ["action"] = "hello", ["nonce"] = nonce }, cancellation).ConfigureAwait(false);
        if (!result.Ok) return result.Error;
        var proof = result.Body?["proof"] is { } p && p.GetValueKind() == JsonValueKind.String ? p.GetValue<string>() : "";
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(proof), Encoding.ASCII.GetBytes(Proof(token, nonce)))
            ? null
            : NotThisCode;
    }

    public const string NotThisCode = "이 주소의 Apps Script는 이 PC에서 복사한 코드가 아닙니다. 웹 앱 주소를 확인하거나, [코드 복사]로 다시 붙여 넣고 새 버전으로 배포하세요.";

    /// <summary>교사 토큰으로 만든 HMAC-SHA256(소문자 16진수). Main.js의 hello_와 같다.</summary>
    public static string Proof(string token, string nonce)
        => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(nonce))).ToLowerInvariant();

    /// <summary>
    /// 학생 페이지에 보일 과제 순서: 교사가 정한 과제를 정한 순서로, 정하지 않은 과제는 그 뒤에 배정일·이름순으로
    /// (gas/Logic.js의 lookup_과 같은 규칙). 지운 과제의 설정은 빠진다.
    /// </summary>
    public IReadOnlyList<LayoutEntry> Layout(Term term)
    {
        var saved = repo.LoadLayout(term).ToDictionary(i => i.AssignmentId);
        return assignments.List(term)
            .OrderBy(a => saved.ContainsKey(a.Id) ? 0 : 1)
            .ThenBy(a => saved.TryGetValue(a.Id, out var i) ? i.Position : 0)
            .ThenBy(a => a.AssignedOn)
            .ThenBy(a => a.Name, StringComparer.Ordinal)
            .Select(a => new LayoutEntry(a, !saved.TryGetValue(a.Id, out var i) || i.Visible))
            .ToList();
    }

    public void SaveLayout(Term term, IReadOnlyList<LayoutEntry> entries)
        => repo.SaveLayout(term, entries.Select((e, i) => new LayoutItem(e.Assignment.Id, i, e.Visible)).ToList());

    /// <summary>학생 페이지에 보일 과제와 순서를 시트에 보낸다(그 학기 설정을 통째로 바꾼다).</summary>
    public async Task<string?> PushLayoutAsync(string url, string token, Term term, CancellationToken cancellation)
    {
        var items = Layout(term).Select((e, i) => (JsonNode)new JsonObject
        {
            ["assignmentId"] = SheetId(e.Assignment), ["position"] = i, ["visible"] = e.Visible,
        }).ToArray();
        var result = await gas.PostAsync(url, new JsonObject
        {
            ["token"] = token, ["action"] = "setLayout", ["term"] = TermKey(term), ["items"] = new JsonArray(items),
        }, cancellation).ConfigureAwait(false);
        return result.Ok ? null : result.Error;
    }

    /// <summary>
    /// 교사용 제출 현황표: 과제(학생 페이지 순서, 숨긴 과제 포함)마다 학생별 표시. 제출 ○, 확인 중 …, 미제출 ✕,
    /// 그 과제의 대상이 아니면 빈칸. PC 안의 자료만 읽는다.
    /// </summary>
    public IReadOnlyList<StatusGridRow> StatusGrid(Term term, IReadOnlyList<RosterEntry> students)
        => Layout(term).Select(e =>
        {
            var targets = assignments.Targets(e.Assignment.Id).ToHashSet();
            var infos = overview.Load(e.Assignment);
            return new StatusGridRow(e.Assignment, e.Visible, students
                .Select(s => targets.Contains(s.StudentId) ? Mark(StudentStatus(ResultExport.StatusOf(ResultExport.CurrentFor(s, infos)))) : "")
                .ToList());
        }).ToList();

    /// <summary>제출 현황표 기호 풀이(내보낸 파일에도 함께 적는다).</summary>
    public const string StatusLegend = "○ 제출 · … 확인 중 · ✕ 미제출 · 빈칸은 대상 아님";

    /// <summary>
    /// 제출 현황표를 내보낼 표로 바꾼다. 화면과 달리 학생당 한 행, 과제는 열이다(학생이 많아도 인쇄·정렬하기 쉽게).
    /// 맨 아래 줄은 과제별 제출 수(○ 수/대상 수)다. 여러 학급을 함께 내보내면 학급 열을 넣는다.
    /// </summary>
    public static ExportTable StatusExportTable(string name, IReadOnlyList<RosterEntry> students, IReadOnlyList<StatusGridRow> grid, bool withClass)
    {
        var header = new List<string>();
        if (withClass) header.Add("학급");
        header.AddRange(["번호", "학번", "이름"]);
        header.AddRange(grid.Select(g => g.Visible ? g.Assignment.Name : g.Assignment.Name + " (숨김)"));
        var rows = new List<IReadOnlyList<string>>();
        for (var i = 0; i < students.Count; i++)
        {
            var s = students[i];
            var row = new List<string>();
            if (withClass) row.Add(s.ClassLabel);
            row.AddRange([s.Number?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", s.StudentNumber, s.Name]);
            row.AddRange(grid.Select(g => i < g.Cells.Count ? g.Cells[i] : ""));
            rows.Add(row);
        }
        var total = new List<string>();
        if (withClass) total.Add("");
        total.AddRange(["", "", "제출 수"]);
        total.AddRange(grid.Select(g => $"{g.Cells.Count(c => c == "○")}/{g.Cells.Count(c => c.Length > 0)}"));
        rows.Add(total);
        return new ExportTable(ResultExport.Sheet(name), header, rows);
    }

    public static string Mark(string studentStatus) => studentStatus switch
    {
        "제출" => "○",
        "미제출" => "✕",
        _ => "…",
    };

    /// <summary>앱에서 지우는 과제를 지금 연결된 배포의 시트에서도 지울 목록에 넣는다(앱을 닫거나 실패해도 다음에 다시 지운다).</summary>
    public void QueueRemoval(Assignment a, string url) => repo.QueueRemoval(a.Term, SheetId(a), RemovalKey(url));

    /// <summary>지울 목록의 배포 구분 값: 표기가 달라도(호스트 대소문자, :443) 같은 배포면 같다.</summary>
    public static string RemovalKey(string url)
        => LookupRepository.DeploymentKey(GasClient.IsWebAppUrl(url, out var uri) ? uri.AbsoluteUri : url);

    /// <summary>이 배포의 지울 목록을 시트에서 지운다. 남은 것이 없으면 null, 실패하면 첫 이유.</summary>
    public async Task<string?> FlushRemovalsAsync(string url, string token, CancellationToken cancellation)
    {
        var deployment = RemovalKey(url);
        string? first = null;
        foreach (var (term, id) in repo.PendingRemovals(deployment))
        {
            var result = await gas.PostAsync(url, new JsonObject
            {
                ["token"] = token, ["action"] = "removeAssignment", ["term"] = TermKey(term), ["assignmentId"] = id,
            }, cancellation).ConfigureAwait(false);
            if (result.Ok) repo.DropRemoval(term, id, deployment);
            else first ??= result.Error;
        }
        return first;
    }

    public bool HasPendingRemovals(string url) => repo.PendingRemovals(RemovalKey(url)).Count > 0;

    /// <summary>시트에 쓰는 과제 ID.</summary>
    public static string SheetId(Assignment a) => a.Id.ToString("N")[..16];

    public Task<GasResult> PingAsync(string url, string token, CancellationToken cancellation)
        => gas.PostAsync(url, new JsonObject { ["token"] = token, ["action"] = "ping" }, cancellation);

    /// <summary>과제 대상 학생마다 제출 상태(제출·미제출·확인 중). 시트에는 무작위 ID만 쓴다.</summary>
    public IReadOnlyList<StatusRow> StatusRows(Assignment a)
    {
        var ids = assignments.Targets(a.Id).ToHashSet();
        var infos = overview.Load(a);
        return ResultExport.Ordered(roster.Load(a.Term).Where(s => ids.Contains(s.StudentId)))
            .Select(s =>
            {
                var info = ResultExport.CurrentFor(s, infos);
                return new StatusRow(s, repo.EnsurePublicId(s.StudentId, a.Term), StudentStatus(ResultExport.StatusOf(info)), Answers(a, info));
            })
            .ToList();
    }

    /// <summary>
    /// 학생 페이지에 올릴 답: 정한 문항이 있는 과제의, 처리된 현재 제출본의 최종 답(교사 수정 우선)을 정한 문항 순서로.
    /// 문항을 정하지 않았거나 아직 처리되지 않았으면 없다. 전문은 올리지 않는다.
    /// </summary>
    public static IReadOnlyList<AnswerItem> Answers(Assignment a, SubmissionInfo? info)
    {
        if (a.Settings.Questions.Count == 0 || info is null || !ResultExport.Final(info) || info.Student is not RosterEntry s) return [];
        var answers = info.FinalAnswers();
        return a.Settings.Questions.Select(q => new AnswerItem(Cut(q.Label, 200), Cut(Mask(answers.GetValueOrDefault(q.Label) ?? "", s), AnswerMax))).ToList();
    }

    /// <summary>답 하나의 길이 상한(gas/Logic.js의 ANSWER_MAX와 같다).</summary>
    public const int AnswerMax = 2000;

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];

    /// <summary>
    /// 학생이 답에 직접 적은 자기 이름·학번을 가린다(이름은 가운데를 O로: 홍길동 → 홍O동, 학번은 ****).
    /// 학번은 네 자 이상일 때만 가린다(짧은 수는 답의 다른 숫자와 헷갈린다).
    /// </summary>
    public static string Mask(string text, RosterEntry s)
    {
        // 글자 사이에 공백(이름)이나 공백·하이픈(학번)을 넣어 적어도 가린다: 홍 길 동, 01-01.
        var name = System.Text.RegularExpressions.Regex.Replace(s.Name, @"\s", "");
        if (name.Length >= 2)
            text = System.Text.RegularExpressions.Regex.Replace(text, string.Join(@"\s*", name.Select(c => System.Text.RegularExpressions.Regex.Escape(c.ToString()))), MaskName(name));
        var number = System.Text.RegularExpressions.Regex.Replace(s.StudentNumber, @"[\s-]", "");
        var normalized = LookupRepository.NormalizeNumber(number);
        foreach (var n in new[] { number, normalized }.Distinct().Where(n => n.Length >= 4))
            text = System.Text.RegularExpressions.Regex.Replace(text, string.Join(@"[\s-]*", n.Select(c => System.Text.RegularExpressions.Regex.Escape(c.ToString()))), new string('*', n.Length));
        return text;
    }

    public static string MaskName(string name) => name.Length switch
    {
        <= 1 => "O",
        2 => name[0] + "O",
        _ => name[0] + new string('O', name.Length - 2) + name[^1],
    };

    public static string StudentStatus(string status) => status switch
    {
        ResultExport.Submitted => "제출",
        ResultExport.NotSubmitted => "미제출",
        _ => "확인 중",
    };

    private static string PayloadHash(string? url, Assignment a, IReadOnlyList<StatusRow> rows)
        => LookupRepository.Hash((url is null ? "" : LookupRepository.DeploymentKey(url)) + "|" + a.Name + "|" + a.AssignedOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "|"
                                 + string.Join(";", rows.Select(r => r.PublicId + "=" + r.Status + "=" + string.Join("\u001f", r.Answers.Select(x => x.Question + "\u001e" + x.Answer)))));

    /// <summary>마지막 전송 뒤 바뀐 것이 있는지(정정·추가 제출 등).</summary>
    public bool HasUnsentChanges(string? url, Assignment a) => repo.LastPushHash(a.Id) != PayloadHash(url, a, StatusRows(a));

    public async Task<string?> PushStatusAsync(string url, string token, Assignment a, CancellationToken cancellation)
    {
        var rows = StatusRows(a);
        var now = DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var result = await gas.PostAsync(url, new JsonObject
        {
            ["token"] = token,
            ["action"] = "pushStatus",
            ["term"] = TermKey(a.Term),
            ["assignment"] = new JsonObject
            {
                ["id"] = SheetId(a), ["name"] = a.Name,
                ["assignedOn"] = a.AssignedOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            },
            ["rows"] = new JsonArray(rows.Select(r => (JsonNode)new JsonObject
            {
                ["publicId"] = r.PublicId, ["status"] = r.Status, ["updatedAt"] = now,
                ["answers"] = new JsonArray(r.Answers.Select(x => (JsonNode)new JsonObject { ["q"] = x.Question, ["a"] = x.Answer }).ToArray()),
            }).ToArray()),
        }, cancellation).ConfigureAwait(false);
        if (!result.Ok) return result.Error;
        repo.RecordPush(a.Id, PayloadHash(url, a, rows));
        return null;
    }
}
