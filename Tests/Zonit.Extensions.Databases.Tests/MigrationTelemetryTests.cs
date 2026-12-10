using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Zonit.Extensions.Databases.SqlServer.Migrations;
using Zonit.Extensions.Databases.Tests.Infrastructure;
using static Zonit.Extensions.Databases.Tests.Infrastructure.MigrationHosts;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Context used only by <see cref="MigrationTelemetryTests"/>, so that the process-wide activity listener sees no
/// other test's spans for it.
/// </summary>
public class TelemetryDbContext(DbContextOptions<TelemetryDbContext> options) : DbContext(options);

[DbContext(typeof(TelemetryDbContext))]
[Migration(Id)]
public class CreateTelemetryMigration : Migration
{
    public const string Id = "20260101000000_CreateTelemetry";

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("CREATE TABLE Telemetry (Id INTEGER PRIMARY KEY)");
}

/// <summary>
/// Context whose only migration fails, used only by <see cref="MigrationTelemetryTests"/>.
/// </summary>
public class BrokenTelemetryDbContext(DbContextOptions<BrokenTelemetryDbContext> options) : DbContext(options);

[DbContext(typeof(BrokenTelemetryDbContext))]
[Migration("20260101000000_BrokenTelemetry")]
public class BrokenTelemetryMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("THIS IS NOT SQL");
}

public class MigrationTelemetryTests
{
    private const string Category = "Zonit.Extensions.Databases.SqlServer.Migrations.MigrationGate";

    [Fact]
    public async Task AppliedThenUpToDate_RecordDurationAppliedMigrationsSpansAndLogEvents()
    {
        using var database = new SqliteTestDatabase();
        using var spans = new SpanCollector(typeof(TelemetryDbContext));

        var logs = new LogCollector();
        using (var host = Build<TelemetryDbContext>(database, MigrationMode.Gated, logs: logs, configure: DebugLogs))
        {
            using var metrics = new MetricCollector(host);
            await host.StartAsync().WaitAsync(TestTimeout);
            await UseAsync<TelemetryDbContext>(host).WaitAsync(TestTimeout);

            var duration = Assert.Single(metrics.Durations);
            Assert.True(duration.Value > 0);
            Assert.Equal(typeof(TelemetryDbContext).FullName, duration.Tags["zonit.db_context.name"]);
            Assert.Equal("applied", duration.Tags["zonit.migration.outcome"]);
            Assert.False(duration.Tags.ContainsKey("error.type"));

            var applied = Assert.Single(metrics.Applied);
            Assert.Equal(1, applied.Value);
            Assert.Equal(typeof(TelemetryDbContext).FullName, applied.Tags["zonit.db_context.name"]);

            Assert.Equal("s", metrics.Units[MigrationTelemetry.DurationInstrument]);
            Assert.Equal("{migration}", metrics.Units[MigrationTelemetry.AppliedInstrument]);
            await host.StopAsync();
        }

        var span = Assert.Single(spans.Stopped);
        Assert.Equal("migrate TelemetryDbContext", span.DisplayName);
        Assert.Null(span.ParentId);
        Assert.Equal(ActivityStatusCode.Unset, span.Status);
        Assert.Equal("applied", span.GetTagItem("zonit.migration.outcome"));

        var events = logs.Events.Where(e => e.Category == Category).Select(e => e.EventId).ToList();
        Assert.Equal([2111, 2113], events.Select(e => e.Id));
        Assert.Equal(["MigrationsApplying", "MigrationsApplied"], events.Select(e => e.Name));

        // Restart: nothing pending.
        var restartLogs = new LogCollector();
        using (var host = Build<TelemetryDbContext>(database, MigrationMode.Gated, logs: restartLogs, configure: DebugLogs))
        {
            using var metrics = new MetricCollector(host);
            await host.StartAsync().WaitAsync(TestTimeout);
            await UseAsync<TelemetryDbContext>(host).WaitAsync(TestTimeout);

            Assert.Equal("up_to_date", Assert.Single(metrics.Durations).Tags["zonit.migration.outcome"]);
            Assert.Empty(metrics.Applied);
            await host.StopAsync();
        }

        Assert.Equal("up_to_date", spans.Stopped.Last().GetTagItem("zonit.migration.outcome"));
        Assert.Equal(
            [2114],
            restartLogs.Events.Where(e => e.Category == Category).Select(e => e.EventId.Id));
    }

    [Fact]
    public async Task Failure_RecordsErrorTypeOnTheDurationAndTheSpan()
    {
        using var database = new SqliteTestDatabase();
        using var spans = new SpanCollector(typeof(BrokenTelemetryDbContext));

        var logs = new LogCollector();
        using var host = Build<BrokenTelemetryDbContext>(database, MigrationMode.Gated, logs: logs, configure: DebugLogs);
        using var metrics = new MetricCollector(host);

        await host.StartAsync().WaitAsync(TestTimeout);
        await Assert.ThrowsAsync<DatabaseMigrationException>(() => UseAsync<BrokenTelemetryDbContext>(host).WaitAsync(TestTimeout));

        var duration = Assert.Single(metrics.Durations);
        Assert.Equal("failed", duration.Tags["zonit.migration.outcome"]);
        Assert.Equal("Microsoft.Data.Sqlite.SqliteException", duration.Tags["error.type"]);
        Assert.Empty(metrics.Applied);

        var span = Assert.Single(spans.Stopped);
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal("Microsoft.Data.Sqlite.SqliteException", span.GetTagItem("error.type"));
        Assert.Contains(span.Events, e => e.Name == "exception");

        var events = logs.Events.Where(e => e.Category == Category).ToList();
        Assert.Contains(events, e => e.EventId.Id == 2121 && e.Level == LogLevel.Error);
        Assert.Contains(events, e => e.EventId.Id == 2122 && e.Level == LogLevel.Critical);
        await host.StopAsync().WaitAsync(TestTimeout);
    }

    [Fact]
    public void NobodyListening_RecordingCostsNoAllocation()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var telemetry = new MigrationTelemetry(services.GetRequiredService<IMeterFactory>());
        var failure = new InvalidOperationException();

        Assert.False(telemetry.IsDurationEnabled);
        telemetry.Record(null, "Context", MigrationOutcome.Applied, 3, null, null);
        telemetry.Record(null, "Context", MigrationOutcome.Failed, 0, failure, null);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            telemetry.Record(null, "Context", MigrationOutcome.Applied, 3, null, null);
            telemetry.Record(null, "Context", MigrationOutcome.Failed, 0, failure, null);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void MeterAndActivitySource_AreNamedAfterTheAssembly()
    {
        Assert.Equal("Zonit.Extensions.Databases.SqlServer", typeof(MigrationTelemetry).Assembly.GetName().Name);
        Assert.Equal("Zonit.Extensions.Databases.SqlServer", MigrationTelemetry.Name);
        Assert.Equal("Zonit.Extensions.Databases.SqlServer", MigrationTelemetry.ActivitySource.Name);

        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        using var metrics = new MetricCollector(services.GetRequiredService<IMeterFactory>());
        _ = new MigrationTelemetry(services.GetRequiredService<IMeterFactory>());

        Assert.Equal(
            [MigrationTelemetry.AppliedInstrument, MigrationTelemetry.DurationInstrument],
            metrics.Units.Keys.Order());
    }

    private static void DebugLogs(IServiceCollection services) => services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Debug));

    /// <summary>
    /// The measurements of the migration meter created by one host's <see cref="IMeterFactory"/>.
    /// </summary>
    private sealed class MetricCollector : IDisposable
    {
        private readonly MeterListener _listener = new();

        public MetricCollector(IHost host)
            : this(host.Services.GetRequiredService<IMeterFactory>())
        {
        }

        public MetricCollector(IMeterFactory factory)
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == MigrationTelemetry.Name && ReferenceEquals(instrument.Meter.Scope, factory))
                {
                    Units[instrument.Name] = instrument.Unit;
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Durations.Add((value, ToDictionary(tags))));
            _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Applied.Add((value, ToDictionary(tags))));
            _listener.Start();
        }

        public ConcurrentDictionary<string, string?> Units { get; } = new();

        public ConcurrentBag<(double Value, Dictionary<string, object?> Tags)> Durations { get; } = [];

        public ConcurrentBag<(long Value, Dictionary<string, object?> Tags)> Applied { get; } = [];

        public void Dispose() => _listener.Dispose();

        private static Dictionary<string, object?> ToDictionary(ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            var result = new Dictionary<string, object?>();
            foreach (var tag in tags)
                result[tag.Key] = tag.Value;

            return result;
        }
    }

    /// <summary>
    /// The stopped migration spans of one context type.
    /// </summary>
    private sealed class SpanCollector : IDisposable
    {
        private readonly ActivityListener _listener;
        private readonly ConcurrentQueue<Activity> _stopped = new();

        public SpanCollector(Type context)
        {
            _listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == MigrationTelemetry.Name,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = activity =>
                {
                    if (Equals(activity.GetTagItem("zonit.db_context.name"), context.FullName))
                        _stopped.Enqueue(activity);
                },
            };
            ActivitySource.AddActivityListener(_listener);
        }

        public IReadOnlyList<Activity> Stopped => _stopped.ToList();

        public void Dispose() => _listener.Dispose();
    }
}
