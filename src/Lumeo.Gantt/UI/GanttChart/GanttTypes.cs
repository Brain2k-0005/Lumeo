namespace Lumeo;

/// <summary>
/// A task bar rendered on the Gantt chart. Used as the data contract between
/// Blazor and the Lumeo SVG Gantt renderer.
/// </summary>
public record GanttTask(
    string Id,
    string Name,
    DateTime Start,
    DateTime End,
    int Progress = 0,                // 0-100
    string[]? Dependencies = null,   // array of Task Ids
    string? CustomClass = null,
    bool IsMilestone = false,        // renders as a diamond; zero-duration point event
    string? GroupLabel = null        // optional swim-lane / group header label
)
{
    // Trim safety: this record is deserialized from JS (JsOnTaskClick/JsOnDateChange/
    // JsOnProgressChange [JSInvokable] parameters). JSRuntime's reflection-based
    // serializer must never bind the positional ctor — the trimmer strips its parameter
    // names ("ConstructorContainsNullParameterNames", crashes the component under a
    // trimmed publish). With this parameterless ctor STJ uses property-based
    // (de)serialization instead. Do not remove.
    public GanttTask() : this("", "", default, default) { }

    /// <summary>
    /// Optional parent task id, enabling GanttV3's tree-pane hierarchy (design spec
    /// "Public API" &gt; Additive: "GanttTask.ParentId (new optional field -&gt;
    /// hierarchy; GroupBy keeps working as flat grouping)"). Null (the default) means
    /// a root-level task — the same as every existing task before this field existed.
    ///
    /// Deliberately added as a non-positional <c>init</c> property in the record body
    /// rather than a new positional-constructor parameter: the positional constructor
    /// and <c>Deconstruct</c> are already-shipped public API (PublicAPI.Shipped.txt),
    /// and CONTRIBUTING.md's API-stability policy forbids changing a shipped member's
    /// signature outside the Obsolete-one-minor-then-major flow. A body property is
    /// purely additive — it does not touch the existing constructor/Deconstruct
    /// signatures, so v2 (which never sets or reads it) keeps compiling and behaving
    /// identically. It IS still picked up by System.Text.Json's property-based
    /// (de)serialization (the parameterless ctor above), by the compiler-generated
    /// record Equals/GetHashCode (so <see cref="GanttTask"/> equality still reflects a
    /// ParentId-only change), and by <c>with</c>-expressions.
    /// </summary>
    public string? ParentId { get; init; }

    /// <summary>
    /// Marks this task as originating from a recurring series (styling-hooks audit —
    /// see <see cref="Lumeo.GanttBar"/>'s <c>data-recurring</c> attribute). GanttV3
    /// has no recurrence-EXPANSION engine of its own (unlike <c>Lumeo.Scheduler</c>'s
    /// <c>SchedulerRecurrenceRule</c>/<c>SchedulerRecurrenceExpander</c>) — a consumer
    /// who generates repeating tasks externally (e.g. one <see cref="GanttTask"/> per
    /// week of a weekly standup) sets this flag on each generated occurrence so the
    /// rendered bar can still be styled as "part of a series" via CSS, the same way
    /// ReUI's Gantt marks an expanded recurring occurrence. Default <c>false</c> — every
    /// existing task (which never set this) renders byte-identically.
    ///
    /// Added the same way <see cref="ParentId"/> was (a non-positional <c>init</c>
    /// property in the record body, not a new positional-constructor parameter) —
    /// see <see cref="ParentId"/>'s own remarks for why: the positional constructor
    /// and <c>Deconstruct</c> are shipped API, and CONTRIBUTING.md's stability policy
    /// forbids changing either outside the Obsolete-one-minor-then-major flow.
    /// </summary>
    public bool IsRecurring { get; init; }
}

/// <summary>
/// Gantt timeline zoom level. Supported by the Lumeo SVG engine:
/// QuarterDay = 6-hour columns, HalfDay = 12-hour columns,
/// Day = 1 column/day, Week = 1 column/week,
/// Month = 1 column/month, Year = 1 column/year.
/// </summary>
public enum GanttViewMode
{
    QuarterDay,
    HalfDay,
    Day,
    Week,
    Month,
    Year,

    /// <summary>
    /// 3-month columns (design spec Phase 3, T2 — REUI parity matrix "Quarter
    /// scale", a gap v2 never had: legacy-gantt.js's own <c>VIEW_MODES</c> table has
    /// no quarter entry, and there is no toolbar button or query-string route
    /// that can reach it on the v2 side of the parity harness). v3-ONLY: driving
    /// v2's <c>Gantt</c> component with this value is unsupported — v2's
    /// <c>VIEW_MODES[viewMode]</c> JS lookup has no <c>'Quarter'</c> key and
    /// would fail — see <c>the removed v2 harness page</c>'s explicit guard against it in
    /// the parity test harness. Appended at the END of the enum (value 6) so
    /// every existing shipped member keeps its numeric value.
    /// </summary>
    Quarter
}
