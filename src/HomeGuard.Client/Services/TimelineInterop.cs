using Microsoft.JSInterop;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HomeGuard.Client.Services;

/// <summary>
/// JS interop for the self-contained HomeGuard timeline (see wwwroot/js/homeguard-timeline.js).
/// The JS side owns all rendering, pan/zoom/hover interaction and the detail card —
/// this class only ships row data across the interop boundary, and relays the
/// "Materialize now" click on a Predicted event back to Blazor.
/// </summary>
public sealed class TimelineInterop : IAsyncDisposable
{
    private readonly IJSRuntime _js;
    private string? _elementId;
    private DotNetObjectReference<TimelineInterop>? _selfRef;

    public TimelineInterop(IJSRuntime js) => _js = js;

    /// <summary>Raised when the user clicks "Materialize now" on a Predicted event's card.</summary>
    public event Func<Guid, Task>? MaterializeRequested;

    /// <summary>
    /// <paramref name="options"/> carries the language across the interop boundary: the
    /// JS side renders the detail card and formats dates itself, so it needs the same
    /// strings and the same culture the rest of the app is using.
    /// </summary>
    public async Task CreateAsync(
        string elementId, IEnumerable<TimelineRow> rows, TimelineOptions options)
    {
        _elementId = elementId;
        _selfRef = DotNetObjectReference.Create(this);
        var rowsJson    = JsonSerializer.Serialize(rows, Json.Options);
        var optionsJson = JsonSerializer.Serialize(options, Json.Options);
        await _js.InvokeVoidAsync(
            "homeGuardTimeline.create", elementId, rowsJson, _selfRef, optionsJson);
    }

    public async Task UpdateAsync(IEnumerable<TimelineRow> rows)
    {
        if (_elementId is null) return;
        var rowsJson = JsonSerializer.Serialize(rows, Json.Options);
        await _js.InvokeVoidAsync("homeGuardTimeline.update", _elementId, rowsJson);
    }

    public Task FitAsync() => _js.InvokeVoidAsync("homeGuardTimeline.fit", _elementId).AsTask();
    public Task FocusTodayAsync() => _js.InvokeVoidAsync("homeGuardTimeline.focusToday", _elementId).AsTask();
    /// <summary>Above 1 zooms in, below 1 out.</summary>
    public Task ZoomAsync(double factor) => _js.InvokeVoidAsync("homeGuardTimeline.zoom", _elementId, factor).AsTask();

    [JSInvokable]
    public async Task NotifyMaterializeRequested(string ruleId)
    {
        if (Guid.TryParse(ruleId, out var id) && MaterializeRequested is not null)
            await MaterializeRequested(id);
    }

    public async ValueTask DisposeAsync()
    {
        if (_elementId is not null)
            await _js.InvokeVoidAsync("homeGuardTimeline.destroy", _elementId);
        _selfRef?.Dispose();
    }
}

// ── Data records ──────────────────────────────────────────────────────────────

/// <summary>
/// Everything the JS side needs that is not row data: the culture to format dates and
/// numbers with, the labels on the detail card, and the display names of the service
/// statuses it receives as raw enum names.
/// </summary>
public sealed record TimelineOptions(
    string Locale,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Statuses);

/// <summary>One label row on the timeline — a service cluster or a single warranty.</summary>
public sealed record TimelineRow(
    string Id,
    string Label,
    /// <summary>Equipment name, shown only above the first row of that equipment's cluster.</summary>
    string? Group,
    string Color,
    List<TimelineEvent> Events,
    /// <summary>Standalone meter readings (Manual/Auto) — drawn as small ticks at the bottom of the row.</summary>
    List<TimelineMark>? Marks = null
);

/// <summary>
/// A small tick on a row: a standalone meter reading, or (contracts) a payment due date
/// riding on the contract's bar row rather than getting a row of its own — the app
/// already had this mechanism, so payments just became its second user.
/// </summary>
public sealed record TimelineMark(
    [property: JsonPropertyName("date")] string DateIso,
    decimal Value,
    string? Unit,
    string Source,
    string? Note = null
);

/// <summary>
/// One button on a row: a service record, a warranty/contract start-or-expiry point, or a
/// computed prediction. <see cref="EquipmentId"/> is null for a household-level contract
/// (no equipment to link to); <see cref="ContractId"/> is set only for contract events, and
/// is what the detail card's "Open contract" action and the start/expiry wording key off.
/// </summary>
public sealed record TimelineEvent(
    string Id,
    [property: JsonPropertyName("date")] string DateIso,
    string Title,
    string EquipmentName,
    Guid? EquipmentId,
    decimal? MeterReading = null,
    string? MeterUnit = null,
    decimal? Cost = null,
    string? Currency = null,
    string? ServiceProvider = null,
    string? Notes = null,
    /// <summary>"Completed" | "Planned" for service events; null for warranty/contract events.</summary>
    string? Status = null,
    bool IsStart = false,
    bool IsExpiry = false,
    /// <summary>Computed ahead of time, not a stored record — dashed on the timeline.</summary>
    bool IsPredicted = false,
    /// <summary>Set when IsPredicted — lets the "Materialize now" / "Open recurring rule" buttons target the right rule.</summary>
    Guid? RuleId = null,
    /// <summary>Set for real (non-predicted) service records — lets the "Edit record" button deep-link to it.</summary>
    Guid? RecordId = null,
    /// <summary>Set for a contract's start/expiry bar events — deep-links the "Open contract" action.</summary>
    Guid? ContractId = null
);

file static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}
