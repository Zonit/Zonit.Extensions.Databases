using System.Data.SqlTypes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using PostgreSqlContextBase = Zonit.Extensions.Databases.PostgreSql.DatabaseContextBase<Zonit.Extensions.Databases.Tests.InstructionDocsTests.PostgreSqlColumnsContext>;
using SqlServerContextBase = Zonit.Extensions.Databases.SqlServer.DatabaseContextBase<Zonit.Extensions.Databases.Tests.InstructionDocsTests.SqlServerColumnsContext>;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// The AI-assistant docs in Instruction/ ship in the packages and are compiled into the consumer's editor files by
/// buildTransitive/Zonit.Extensions.Databases.Instructions.targets. The installer reads each doc's frontmatter for
/// its summary and globs, so a malformed header would drop the doc from the maps without any error there.
/// </summary>
public class InstructionDocsTests
{
    private static readonly string[] PackageFolders = ["abstractions", "core", "sqlserver", "postgresql", "testing"];

    private static readonly string Root = FindRepositoryRoot();

    public static TheoryData<string> Docs()
    {
        var data = new TheoryData<string>();
        foreach (var folder in PackageFolders)
        {
            var directory = Path.Combine(Root, "Instruction", folder);
            if (!Directory.Exists(directory))
                continue;

            foreach (var file in Directory.GetFiles(directory, "*.md").Order(StringComparer.Ordinal))
                data.Add(Path.GetRelativePath(Root, file).Replace('\\', '/'));
        }

        return data;
    }

    [Fact]
    public void EveryPackageFolder_IsMappedAndHasDocs()
    {
        var buildTargets = File.ReadAllText(Path.Combine(Root, "Source", "Directory.Build.targets"));

        foreach (var folder in PackageFolders)
        {
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(Root, "Instruction", folder), "*.md"));
            Assert.Contains($">{folder}</ZonitDbInstructionFolder>", buildTargets);
        }

        Assert.Equal(
            PackageFolders.Order(StringComparer.Ordinal),
            Directory.GetDirectories(Path.Combine(Root, "Instruction")).Select(d => Path.GetFileName(d)).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Docs))]
    public void Doc_HasFrontmatterTheInstallerReads(string relativePath)
    {
        var lines = File.ReadAllText(Path.Combine(Root, relativePath)).Replace("\r\n", "\n").Split('\n');

        Assert.Equal("---", lines[0]);
        var close = Array.IndexOf(lines, "---", 1);
        Assert.True(close > 1, "The frontmatter has no closing '---' line.");

        var fields = lines[1..close].Select(line => line.Split(": ", 2)).ToDictionary(pair => pair[0], pair => pair[1]);
        Assert.Subset(new HashSet<string> { "description", "globs" }, fields.Keys.ToHashSet());

        // Quoted: a description holds ': ' and a glob starts with '*', both invalid as plain YAML scalars.
        Assert.Matches("^\"[^\"]{20,300}\"$", fields["description"]);
        if (fields.TryGetValue("globs", out var globs))
            Assert.Matches("^\"\\*\\*/[^\",]+(,\\*\\*/[^\",]+)*\"$", globs);

        Assert.Equal("", lines[close + 1]);
        Assert.StartsWith("# ", lines[close + 2]);
    }

    [Fact]
    public void DocNames_AreUniqueAndKnownToTheInstaller()
    {
        // Every package's docs land in one folder of the consumer, so a name used twice would overwrite a doc.
        var names = PackageFolders
            .SelectMany(folder => Directory.GetFiles(Path.Combine(Root, "Instruction", folder), "*.md"))
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        // The installer lists the docs in a fixed reading order; a doc it does not know is listed last.
        var installer = File.ReadAllText(Path.Combine(Root, "Source", "buildTransitive", "Zonit.Extensions.Databases.Instructions.targets"));
        foreach (var name in names)
            Assert.Contains($"\"{name}\"", installer);
    }

    [Fact]
    public void BuildTransitiveFiles_AreWellFormedAndWiredTogether()
    {
        var directory = Path.Combine(Root, "Source", "buildTransitive");
        var installer = XDocument.Load(Path.Combine(directory, "Zonit.Extensions.Databases.Instructions.targets"));
        var stub = XDocument.Load(Path.Combine(directory, "Zonit.Extensions.Databases.Package.targets"));

        Assert.Equal("ZonitDbInstallInstructions", installer.Root!.Elements("Target").Single().Attribute("Name")!.Value);

        var import = stub.Root!.Elements("Import").Single();
        Assert.Equal("$(MSBuildThisFileDirectory)Zonit.Extensions.Databases.Instructions.targets", import.Attribute("Project")!.Value);
        Assert.Contains("_ZonitDbInstallerSeen", import.Attribute("Condition")!.Value);

        var docRoot = stub.Root.Elements("ItemGroup").Elements("ZonitDbDocRoot").Single();
        Assert.Equal(@"$(MSBuildThisFileDirectory)..\Instruction\extensions\databases", docRoot.Attribute("Include")!.Value);
    }

    [Theory]
    [InlineData("Instruction/core/entities.md")]
    [InlineData("Instruction/core/value-objects.md")]
    public void ValueObjectColumnTable_MatchesTheSqlServerModel(string relativePath)
    {
        // Rows like "| `Title` | `nvarchar(60)` |" or "| `Price` / `Money` | `decimal(19,8)` |".
        var rows = Regex.Matches(File.ReadAllText(Path.Combine(Root, relativePath)), @"^\| ((?:`\w+`(?:, | / )?)+) \| `([^`]+)` \|", RegexOptions.Multiline);
        Assert.NotEmpty(rows);

        using var context = new SqlServerColumnsContext();
        var entity = context.Model.FindEntityType(typeof(ValueObjectColumns))!;
        foreach (Match row in rows)
        {
            foreach (Match name in Regex.Matches(row.Groups[1].Value, @"`(\w+)`"))
                Assert.Equal((name.Groups[1].Value, row.Groups[2].Value), (name.Groups[1].Value, entity.FindProperty(name.Groups[1].Value)?.GetColumnType()));
        }
    }

    [Fact]
    public void GuidKey_GeneratedOnAdd_IsSequentialOnSqlServerAndVersion7OnPostgreSql()
    {
        // entities.md tells entities not to assign Id: SQL Server generates values in uniqueidentifier order,
        // Npgsql generates UUIDv7.
        using var sqlServer = new SqlServerColumnsContext();
        var ids = Enumerable.Range(0, 100).Select(_ => sqlServer.Add(new ValueObjectColumns()).Entity.Id).ToList();
        Assert.All(ids.Zip(ids.Skip(1)), pair => Assert.True(new SqlGuid(pair.First).CompareTo(new SqlGuid(pair.Second)) < 0));

        using var postgreSql = new PostgreSqlColumnsContext();
        Assert.Equal(7, postgreSql.Add(new ValueObjectColumns()).Entity.Id.Version);
    }

    public class ValueObjectColumns
    {
        public Guid Id { get; set; }
        public Title Title { get; set; }
        public Description Description { get; set; }
        public Content Content { get; set; }
        public UrlSlug UrlSlug { get; set; }
        public Slug Slug { get; set; }
        public Url Url { get; set; }
        public Culture Culture { get; set; }
        public Country Country { get; set; }
        public Currency Currency { get; set; }
        public Price Price { get; set; }
        public Money Money { get; set; }
        public Percent Percent { get; set; }
        public Asset Asset { get; set; }
        public FileSize FileSize { get; set; }
        public Color Color { get; set; }
        public IpAddress IpAddress { get; set; }
        public UserAgent UserAgent { get; set; }
        public Schedule Schedule { get; set; }
    }

    public class SqlServerColumnsContext() : SqlServerContextBase(new DbContextOptionsBuilder<SqlServerColumnsContext>()
        .UseSqlServer("Server=localhost;Database=Columns;Trusted_Connection=True;TrustServerCertificate=True").Options)
    {
        public DbSet<ValueObjectColumns> Rows { get; set; }
    }

    public class PostgreSqlColumnsContext() : PostgreSqlContextBase(new DbContextOptionsBuilder<PostgreSqlColumnsContext>()
        .UseNpgsql("Host=localhost;Database=columns").Options)
    {
        public DbSet<ValueObjectColumns> Rows { get; set; }
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Zonit.Extensions.Databases.sln")))
                return directory.FullName;
        }

        throw new InvalidOperationException("Zonit.Extensions.Databases.sln not found above " + AppContext.BaseDirectory);
    }
}
