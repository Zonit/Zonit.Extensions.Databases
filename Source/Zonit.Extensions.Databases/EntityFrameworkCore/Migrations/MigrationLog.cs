using Microsoft.Extensions.Logging;

namespace Zonit.Extensions.Databases.Migrations;

/// <summary>
/// The startup-migration log messages, in the category <c>Zonit.Extensions.Databases.Migrations.MigrationGate</c>.
/// </summary>
/// <remarks>
/// The event ids and names are stable: filter and alert on them, not on the text. Never renumber one.
/// Zonit.Extensions.Databases owns ids 2000–2999 in the Zonit observability registry; startup migrations use
/// 2100–2199: 2101 for the setup, 2111–2114 for the progress of a migration, 2121–2123 for failures.
/// </remarks>
internal static partial class MigrationLog
{
    [LoggerMessage(
        EventId = 2101,
        EventName = "MigrationGateNotWired",
        Level = LogLevel.Warning,
        Message = "MigrationMode.Gated needs the migration gate in the options of {Context} (AddDbContextSqlServer, AddDbContextPostgreSql or " +
                  "options.AddMigrationGate<TContext>(serviceProvider)). Its migrations block startup instead " +
                  "(MigrationMode.Blocking).")]
    public static partial void GateNotWired(ILogger logger, string context);

    [LoggerMessage(
        EventId = 2111,
        EventName = "MigrationsApplying",
        Level = LogLevel.Information,
        Message = "Applying {Count} pending migrations for {Context}...")]
    public static partial void Applying(ILogger logger, int count, string context);

    [LoggerMessage(
        EventId = 2112,
        EventName = "MigrationsApplyingUncounted",
        Level = LogLevel.Information,
        Message = "Applying pending migrations for {Context}...")]
    public static partial void ApplyingUncounted(ILogger logger, string context);

    [LoggerMessage(
        EventId = 2113,
        EventName = "MigrationsApplied",
        Level = LogLevel.Information,
        Message = "Successfully applied migrations for {Context}")]
    public static partial void Applied(ILogger logger, string context);

    [LoggerMessage(
        EventId = 2114,
        EventName = "MigrationsUpToDate",
        Level = LogLevel.Debug,
        Message = "No pending migrations for {Context}.")]
    public static partial void UpToDate(ILogger logger, string context);

    [LoggerMessage(
        EventId = 2121,
        EventName = "MigrationFailed",
        Level = LogLevel.Error,
        Message = "Failed to migrate database for {Context}")]
    public static partial void Failed(ILogger logger, Exception exception, string context);

    [LoggerMessage(
        EventId = 2122,
        EventName = "MigrationStoppingApplication",
        Level = LogLevel.Critical,
        Message = "Stopping the application because the migration of {Context} failed.")]
    public static partial void StoppingApplication(ILogger logger, string context);

    [LoggerMessage(
        EventId = 2123,
        EventName = "MigrationCheckFailed",
        Level = LogLevel.Debug,
        Message = "Could not read the pending migrations of {Context}; applying them in turn.")]
    public static partial void CheckFailed(ILogger logger, Exception exception, string context);
}
