using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Zonit.Extensions.Databases.SqlServer.Migrations;

/// <summary>
/// Makes every connection open of <typeparamref name="TContext"/> wait for its <see cref="MigrationGate{TContext}"/>.
/// </summary>
/// <remarks>
/// The wait sits at connection open, not at context creation, because context creation is synchronous (scoped
/// contexts, <c>IDbContextFactory.CreateDbContext</c>) and creating a context does not touch the database. Once the gate
/// is open, each open costs a single completed-check: no await, no allocation.
/// </remarks>
internal sealed class MigrationGateInterceptor<TContext>(MigrationGate<TContext> gate) : DbConnectionInterceptor
    where TContext : DbContext
{
    public MigrationGate<TContext> Gate { get; } = gate;

    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        if (!Gate.IsOpen)
            Gate.Wait();

        return result;
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
        => Gate.IsOpen
            ? new ValueTask<InterceptionResult>(result)
            : WaitAsync(result, cancellationToken);

    private async ValueTask<InterceptionResult> WaitAsync(InterceptionResult result, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }
}
