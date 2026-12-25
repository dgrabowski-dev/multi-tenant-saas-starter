using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TaskBoard.Data.Catalog;
using TaskBoard.Data.Domain;
using TaskBoard.Data.Persistence;
using TaskBoard.Data.Tenancy;

// Measures what each isolation mode costs to provision and to query, on the server you point it at.
//   dotnet run -c Release --project tools/TaskBoard.ProvisioningBenchmark -- "<server connection string>" [tenants per mode]
// It creates databases named TBBench_* and drops them when it finishes.

if (args.Length == 0)
{
    Console.Error.WriteLine("Usage: TaskBoard.ProvisioningBenchmark \"<server connection string>\" [tenants per mode, default 10]");
    return 2;
}

var server = args[0];
var perMode = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 10;
const string Prefix = "TBBench";
var naming = new TenantNaming(server, Prefix);

await using var catalog = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseSqlServer(naming.ConnectionString(naming.CatalogDatabase)).Options);
await catalog.Database.MigrateAsync();
var directory = new TenantDirectory(catalog, naming, TimeProvider.System);

try
{
    Console.WriteLine($"{perMode} tenants per mode, each with 200 projects of 5 items");
    Console.WriteLine();
    Console.WriteLine("| Mode | First tenant | Later tenants (median) | List 200 projects (median of 50) |");
    Console.WriteLine("|---|---:|---:|---:|");

    foreach (var mode in Enum.GetValues<Isolation>())
    {
        var provisioning = new List<double>();
        TenantContext? last = null;
        for (var i = 0; i < perMode; i++)
        {
            var started = Stopwatch.GetTimestamp();
            var created = await directory.CreateAsync($"b{mode.ToString()[..2].ToLowerInvariant()}{i}", $"Bench {i}", mode, CancellationToken.None);
            provisioning.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            last = directory.ContextFor(created.Tenant);
            await SeedAsync(last);
        }

        var queries = new List<double>();
        for (var i = 0; i < 55; i++)
        {
            await using var db = TaskBoardDbContextOptions.Create(last!);
            var started = Stopwatch.GetTimestamp();
            _ = await db.Projects.AsNoTracking().OrderBy(p => p.Name).Select(p => new { p.Id, p.Name, Items = p.Items.Count }).ToListAsync();
            if (i >= 5)
            {
                queries.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"| {mode} | {provisioning[0]:N0} ms | {Median(provisioning.Skip(1)):N0} ms | {Median(queries):N1} ms |"));
    }
}
finally
{
    SqlConnection.ClearAllPools();
    await using var connection = new SqlConnection(server);
    await connection.OpenAsync();
    var names = new List<string>();
    await using (var list = new SqlCommand($"SELECT name FROM sys.databases WHERE name LIKE '{Prefix}[_]%'", connection))
    await using (var reader = await list.ExecuteReaderAsync())
    {
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }
    }

    foreach (var name in names)
    {
        await using var drop = new SqlCommand($"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}];", connection);
        await drop.ExecuteNonQueryAsync();
    }
}

return 0;

static async Task SeedAsync(TenantContext tenant)
{
    await using var db = TaskBoardDbContextOptions.Create(tenant);
    for (var p = 0; p < 200; p++)
    {
        var project = new Project { Name = $"Project {p:000}", CreatedAt = DateTimeOffset.UtcNow };
        project.Items.AddRange(Enumerable.Range(0, 5).Select(i => new WorkItem { Title = $"Item {i}" }));
        db.Projects.Add(project);
    }

    await db.SaveChangesAsync();
}

static double Median(IEnumerable<double> values)
{
    var sorted = values.Order().ToArray();
    return sorted.Length == 0 ? 0 : sorted[sorted.Length / 2];
}
