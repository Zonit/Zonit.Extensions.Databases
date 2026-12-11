using Microsoft.Extensions.Options;

namespace Zonit.Extensions.Databases.Migrations;

/// <summary>
/// Validates <see cref="DatabaseMigrationOptions"/> when it is read, at host start: an undefined
/// <see cref="DatabaseMigrationOptions.Mode"/> (for example <c>"7"</c> in configuration) fails with
/// <see cref="OptionsValidationException"/>.
/// </summary>
/// <remarks>
/// Written by hand rather than generated with <c>[OptionsValidator]</c>: the generated validator creates a
/// <c>ValidationContext</c> for the instance, which roots <c>TypeDescriptor</c> in a NativeAOT app, and through
/// <c>DbConnectionStringBuilder</c>'s <c>ICustomTypeDescriptor</c> that adds 17 trim warnings from SqlClient. There is one
/// rule to check.
/// </remarks>
internal sealed class DatabaseMigrationOptionsValidator : IValidateOptions<DatabaseMigrationOptions>
{
    public ValidateOptionsResult Validate(string? name, DatabaseMigrationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return MigrationModeRule.Validate($"{nameof(DatabaseMigrationOptions)}.{nameof(DatabaseMigrationOptions.Mode)}", options.Mode);
    }
}

/// <summary>
/// Validates the per-context <see cref="ContextMigrationOptions"/>: <see cref="ContextMigrationOptions.Mode"/>, when
/// set, must be a <see cref="MigrationMode"/> member. See <see cref="DatabaseMigrationOptionsValidator"/>.
/// </summary>
internal sealed class MigrationOptionsValidator : IValidateOptions<ContextMigrationOptions>
{
    public ValidateOptionsResult Validate(string? name, ContextMigrationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.Mode is { } mode
            ? MigrationModeRule.Validate($"{nameof(ContextMigrationOptions)}.{nameof(ContextMigrationOptions.Mode)} of {name}", mode)
            : ValidateOptionsResult.Success;
    }
}

internal static class MigrationModeRule
{
    public static ValidateOptionsResult Validate(string field, MigrationMode mode)
        => Enum.IsDefined(mode)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"{field} must be Gated, Blocking or Background, not {(int)mode}.");
}
