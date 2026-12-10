using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Zonit.Extensions.Databases.SqlServer.Migrations;

/// <summary>
/// How a startup migration of a context ended, as the <see cref="MigrationTelemetry.OutcomeTag"/> attribute.
/// </summary>
internal enum MigrationOutcome
{
    /// <summary><c>up_to_date</c>: nothing was pending.</summary>
    UpToDate,

    /// <summary><c>applied</c>: the pending migrations were applied.</summary>
    Applied,

    /// <summary><c>failed</c>: the check or the migration threw; <c>error.type</c> names the exception.</summary>
    Failed,

    /// <summary><c>cancelled</c>: the host stopped first.</summary>
    Cancelled,
}

/// <summary>
/// Metrics and traces of the startup migrations, named after this assembly.
/// </summary>
/// <remarks>
/// <para>
/// One meter per service provider, created with its <see cref="IMeterFactory"/> (none without one, for example a bare
/// <c>ServiceCollection</c>). The <see cref="ActivitySource"/> is process-wide, as activity sources are.
/// </para>
/// <para>
/// Nothing is measured while nobody listens: the caller takes timestamps only when <see cref="IsDurationEnabled"/>, and
/// <see cref="ActivitySource.StartActivity(string, ActivityKind)"/> returns <see langword="null"/> without a listener.
/// </para>
/// </remarks>
internal sealed class MigrationTelemetry
{
    /// <summary>The name of the meter and of the activity source: this assembly's name.</summary>
    public const string Name = "Zonit.Extensions.Databases.SqlServer";

    /// <summary>Histogram, seconds: from the start of a context's startup migration until it is done.</summary>
    public const string DurationInstrument = "zonit.databases.migration.duration";

    /// <summary>Counter, <c>{migration}</c>: EF Core migrations applied at startup.</summary>
    public const string AppliedInstrument = "zonit.databases.applied_migrations";

    /// <summary>The full name of the DbContext type.</summary>
    public const string ContextTag = "zonit.db_context.name";

    /// <summary><c>up_to_date</c>, <c>applied</c>, <c>failed</c> or <c>cancelled</c>.</summary>
    public const string OutcomeTag = "zonit.migration.outcome";

    /// <summary>OpenTelemetry's <c>error.type</c>: the full name of the exception type, on failure only.</summary>
    public const string ErrorTypeTag = "error.type";

    private static readonly string? Version = typeof(MigrationTelemetry).Assembly.GetName().Version?.ToString(3);

    // Seconds: from a check of an up-to-date context (milliseconds) to a long data migration (minutes).
    private static readonly double[] DurationBuckets = [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 120, 300, 600];

    private readonly Histogram<double>? _duration;
    private readonly Counter<long>? _applied;

    public MigrationTelemetry(IMeterFactory? meterFactory)
    {
        if (meterFactory is null)
            return;

        var meter = meterFactory.Create(new MeterOptions(Name) { Version = Version });

        _duration = meter.CreateHistogram(
            DurationInstrument,
            unit: "s",
            description: "Duration of the startup migration of a context: the pending check, the wait for earlier " +
                         "migrations of the same database, and applying the pending migrations.",
            tags: null,
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = DurationBuckets });

        _applied = meter.CreateCounter<long>(
            AppliedInstrument,
            unit: "{migration}",
            description: "Number of EF Core migrations applied at startup.");
    }

    public static ActivitySource ActivitySource { get; } = new(Name, Version);

    /// <summary>
    /// Whether the duration has a listener: take a start timestamp only then.
    /// </summary>
    public bool IsDurationEnabled => _duration is { Enabled: true };

    /// <summary>
    /// Records the end of a startup migration on the metrics and on <paramref name="activity"/>.
    /// </summary>
    /// <param name="activity">The migration's span, or <see langword="null"/> when nobody listens.</param>
    /// <param name="context">The full name of the DbContext type.</param>
    /// <param name="outcome">How the migration ended.</param>
    /// <param name="applied">How many EF Core migrations were applied.</param>
    /// <param name="failure">The exception, when <paramref name="outcome"/> is <see cref="MigrationOutcome.Failed"/>.</param>
    /// <param name="elapsed">The duration, or <see langword="null"/> if it was not measured.</param>
    public void Record(
        Activity? activity,
        string context,
        MigrationOutcome outcome,
        int applied,
        Exception? failure,
        TimeSpan? elapsed)
    {
        if (elapsed is { } duration && _duration is { Enabled: true } histogram)
        {
            var tags = new TagList
            {
                { ContextTag, context },
                { OutcomeTag, OutcomeName(outcome) },
            };

            if (failure is not null)
                tags.Add(ErrorTypeTag, ErrorType(failure));

            histogram.Record(duration.TotalSeconds, tags);
        }

        if (applied > 0 && _applied is { Enabled: true } counter)
            counter.Add(applied, new KeyValuePair<string, object?>(ContextTag, context));

        if (activity is null)
            return;

        activity.SetTag(OutcomeTag, OutcomeName(outcome));

        if (failure is not null)
        {
            activity.SetTag(ErrorTypeTag, ErrorType(failure));
            activity.SetStatus(ActivityStatusCode.Error, failure.Message);
            activity.AddException(failure);
        }
    }

    private static string OutcomeName(MigrationOutcome outcome) => outcome switch
    {
        MigrationOutcome.UpToDate => "up_to_date",
        MigrationOutcome.Applied => "applied",
        MigrationOutcome.Failed => "failed",
        _ => "cancelled",
    };

    private static string ErrorType(Exception failure) => failure.GetType().FullName ?? failure.GetType().Name;
}
