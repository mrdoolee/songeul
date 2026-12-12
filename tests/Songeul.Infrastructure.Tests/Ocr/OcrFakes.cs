using Songeul.Core.Ocr;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Ocr.Engines;

namespace Songeul.Infrastructure.Tests.Ocr;

public sealed class FakeEngine(EngineKind kind) : IOcrEngine
{
    public EngineKind Kind => kind;
    public Queue<Func<OcrRequest, OcrOutcome>> Script { get; } = new();
    public List<OcrRequest> Requests { get; } = [];
    public string Fingerprint { get; set; } = "fp-1";
    public string? Problem { get; set; }
    public Func<CancellationToken, Task>? Hang { get; set; }

    public static OcrOutcome Ok(string text = "산소") => OcrOutcome.Success(new OcrPageResult(text, [new OcrItem("1", text, false)]), new OcrUsage("m", 1, 1));

    public async Task<OcrOutcome> RecognizeAsync(OcrRequest request, CancellationToken cancellation)
    {
        Requests.Add(request);
        if (Hang is not null) await Hang(cancellation);
        return Script.Count > 0 ? Script.Dequeue()(request) : Ok();
    }

    public Task<AccountCheck> CheckAccountAsync(CancellationToken cancellation)
        => Task.FromResult(new AccountCheck(Problem is null ? Fingerprint : null, "가짜", Problem));
}

public sealed class FakeClock : IClock
{
    public DateTime Now { get; set; } = new(2026, 11, 25, 9, 0, 0);
    public List<TimeSpan> Delays { get; } = [];

    public Task Delay(TimeSpan delay, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        Delays.Add(delay);
        Now += delay;
        return Task.CompletedTask;
    }
}
