using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Zonit.Extensions.Databases.SqlServer.Migrations;

/// <summary>
/// The state of a <see cref="MigrationGate{TContext}"/>, for the health check.
/// </summary>
internal enum MigrationGateState
{
    /// <summary>Database uses do not wait: migrated, or no gated migration.</summary>
    Open,

    /// <summary>The gated migration has not finished (or not started) yet.</summary>
    Closed,

    /// <summary>The gated migration failed; database uses throw.</summary>
    Faulted,
}

/// <summary>
/// The startup migration of a context, for the health check and the host start.
/// </summary>
internal interface IMigrationGate
{
    Type ContextType { get; }

    MigrationGateState GetState(out Exception? failure);

    /// <summary>
    /// The host is starting: starts the migration if the context migrates with the host start.
    /// </summary>
    void StartWithHost();
}

/// <summary>
/// Health check over the startup-migration gates: Unhealthy while any gate is closed or faulted, Healthy when all are
/// open.
/// </summary>
/// <remarks>
/// A readiness check only (<see cref="Tags"/> has <c>ready</c>, never <c>live</c>): a liveness probe that failed during
/// a long migration would restart the app and start the migration again.
/// </remarks>
internal sealed class MigrationHealthCheck(IEnumerable<IMigrationGate> gates) : IHealthCheck
{
    public const string Name = "database-migrations";

    public static readonly string[] Tags = ["database", "migrations", "ready"];

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        Dictionary<string, object> data = [];
        Exception? failure = null;
        string? failed = null;
        List<string> closed = [];

        foreach (var gate in gates)
        {
            var state = gate.GetState(out var exception);
            var name = gate.ContextType.Name;
            data[gate.ContextType.FullName ?? name] = state.ToString();

            if (state == MigrationGateState.Faulted && failure is null)
            {
                failure = exception;
                failed = name;
            }
            else if (state == MigrationGateState.Closed)
            {
                closed.Add(name);
            }
        }

        if (failed is not null)
            return Task.FromResult(new HealthCheckResult(context.Registration.FailureStatus, $"Migration of {failed} failed.", failure, data));

        if (closed.Count > 0)
            return Task.FromResult(new HealthCheckResult(context.Registration.FailureStatus, $"Migration of {string.Join(", ", closed)} in progress.", data: data));

        return Task.FromResult(HealthCheckResult.Healthy("All startup migrations are applied.", data));
    }
}

/// <summary>
/// Adds <see cref="MigrationHealthCheck"/> to the host's health checks. Inert unless the host calls
/// <c>AddHealthChecks()</c>: nothing else reads <see cref="HealthCheckServiceOptions"/>.
/// </summary>
/// <remarks>
/// A post-configure step, so it sees every check the host adds (<c>AddCheck</c> configures these options) whatever the
/// registration order.
/// </remarks>
internal sealed class MigrationHealthCheckSetup : IPostConfigureOptions<HealthCheckServiceOptions>
{
    public void PostConfigure(string? name, HealthCheckServiceOptions options)
    {
        // A check of the host's own with this name wins (duplicate names would make HealthCheckService throw).
        if (options.Registrations.Any(registration => registration.Name == MigrationHealthCheck.Name))
            return;

        options.Registrations.Add(new HealthCheckRegistration(
            MigrationHealthCheck.Name,
            serviceProvider => new MigrationHealthCheck(serviceProvider.GetServices<IMigrationGate>()),
            failureStatus: null,
            tags: MigrationHealthCheck.Tags));
    }
}
