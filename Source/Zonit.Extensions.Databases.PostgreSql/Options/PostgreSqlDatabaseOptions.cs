namespace Zonit.Extensions.Databases.PostgreSql;

/// <summary>
/// The PostgreSQL settings of a context: the connection (<see cref="DatabaseOptions"/>) and PostgreSQL's own settings.
/// Bound from the <c>Database</c> section, with a context's <c>Database:Contexts:{ContextTypeName}</c> section over it,
/// key by key.
/// </summary>
/// <remarks>
/// <c>AddDbPostgreSql</c> and <c>AddDbContextPostgreSql</c> read it; configure it in code with
/// <c>services.Configure&lt;PostgreSqlDatabaseOptions&gt;(...)</c>. <see cref="DatabaseOptions"/> is bound from the same
/// section for applications that read the shared settings, but configuring that class in code does not change the
/// connection.
/// </remarks>
public class PostgreSqlDatabaseOptions : DatabaseOptions
{
    /// <summary>
    /// The text search configuration used when none is set: <c>simple</c>, which lower-cases words and does no
    /// stemming, so it suits any language.
    /// </summary>
    public const string DefaultFullTextConfiguration = "simple";

    /// <summary>
    /// The text search configuration of <c>WhereFullText</c> and <c>WhereFreeText</c>: <c>simple</c> (the default),
    /// <c>english</c>, <c>polish</c> (when installed), or any configuration in the database. A call can name another
    /// one (<c>WhereFullText(x =&gt; x.Body, term, "english")</c>).
    /// </summary>
    /// <remarks>
    /// It is written into the SQL as a literal, so a GIN index on the same expression is used:
    /// <c>CREATE INDEX ... USING GIN (to_tsvector('english', "Body"))</c>, or in a migration
    /// <c>entity.HasIndex(x =&gt; x.Body).HasMethod("GIN").IsTsVectorExpressionIndex("english")</c>.
    /// </remarks>
    public string FullTextConfiguration { get; init; } = DefaultFullTextConfiguration;
}
