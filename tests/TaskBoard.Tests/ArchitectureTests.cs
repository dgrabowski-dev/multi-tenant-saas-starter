namespace TaskBoard.Tests;

/// <summary>Rules that keep the tenant safeguards from being bypassed by accident.</summary>
public sealed class ArchitectureTests
{
    private static readonly string SourceRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src"));

    public static TheoryData<string> Banned => new()
    {
        "IgnoreQueryFilters", // would switch off the tenant filter
        "FromSqlRaw", // raw SQL with string concatenation; use FromSql with interpolation, which parameterises
        "ExecuteSqlRaw",
    };

    [Theory]
    [MemberData(nameof(Banned))]
    public void Application_code_does_not_use(string api)
    {
        var offenders = Directory.EnumerateFiles(SourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains(api, StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(SourceRoot, f))
            .ToList();

        Assert.True(Directory.Exists(SourceRoot), $"Source folder not found at {SourceRoot}");
        Assert.Empty(offenders);
    }
}
