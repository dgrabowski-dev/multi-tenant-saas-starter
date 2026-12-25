using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TaskBoard.Data.Catalog;
using TaskBoard.Data.Domain;
using TaskBoard.Data.Persistence;
using TaskBoard.Data.Tenancy;

namespace TaskBoard.Api;

public sealed record ProjectInput([property: Required, StringLength(200, MinimumLength = 1)] string Name, [property: StringLength(2000)] string? Description);

public sealed record ItemInput([property: Required, StringLength(500, MinimumLength = 1)] string Title);

public sealed record ProjectSummary(Guid Id, string Name, string? Description, int Items, int Done);

public sealed record ProjectDetail(Guid Id, string Name, string? Description, DateTimeOffset CreatedAt, IReadOnlyList<ItemView> Items);

public sealed record ItemView(Guid Id, string Title, bool Done);

public sealed record CreateTenantInput(string Slug, string Name, Isolation Isolation);

public sealed record TenantCreated(Guid Id, string Slug, Isolation Isolation, string ApiKey);

public static class Endpoints
{
    public static void MapTaskBoard(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/").RequireAuthorization();

        api.MapGet("/me", (HttpContext http) => TypedResults.Ok(new
        {
            tenant = http.User.FindFirst(TenantClaims.Slug)?.Value,
            isolation = http.User.FindFirst(TenantClaims.Isolation)?.Value,
        }));

        api.MapGet("/projects", async (TaskBoardDbContext db, CancellationToken ct) =>
            TypedResults.Ok(await db.Projects
                .OrderBy(p => p.Name)
                .Select(p => new ProjectSummary(p.Id, p.Name, p.Description, p.Items.Count, p.Items.Count(i => i.Done)))
                .ToListAsync(ct)));

        api.MapPost("/projects", async (ProjectInput input, TaskBoardDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            if (Validate(input) is { } problem)
            {
                return problem;
            }

            var project = new Project { Name = input.Name.Trim(), Description = input.Description, CreatedAt = clock.GetUtcNow() };
            db.Projects.Add(project);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/projects/{project.Id}", new ProjectSummary(project.Id, project.Name, project.Description, 0, 0));
        });

        // Another tenant's id gives 404, exactly like an id that does not exist, so ids reveal nothing.
        api.MapGet("/projects/{id:guid}", async (Guid id, TaskBoardDbContext db, CancellationToken ct) =>
            await db.Projects
                .Where(p => p.Id == id)
                .Select(p => new ProjectDetail(p.Id, p.Name, p.Description, p.CreatedAt, p.Items.OrderBy(i => i.Title).Select(i => new ItemView(i.Id, i.Title, i.Done)).ToList()))
                .SingleOrDefaultAsync(ct) is { } project
                ? Results.Ok(project)
                : Results.NotFound());

        api.MapPut("/projects/{id:guid}", async (Guid id, ProjectInput input, TaskBoardDbContext db, CancellationToken ct) =>
        {
            if (Validate(input) is { } problem)
            {
                return problem;
            }

            if (await db.Projects.SingleOrDefaultAsync(p => p.Id == id, ct) is not { } project)
            {
                return Results.NotFound();
            }

            project.Name = input.Name.Trim();
            project.Description = input.Description;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapDelete("/projects/{id:guid}", async (Guid id, TaskBoardDbContext db, CancellationToken ct) =>
            await db.Projects.Where(p => p.Id == id).ExecuteDeleteAsync(ct) == 1 ? Results.NoContent() : Results.NotFound());

        api.MapPost("/projects/{id:guid}/items", async (Guid id, ItemInput input, TaskBoardDbContext db, CancellationToken ct) =>
        {
            if (Validate(input) is { } problem)
            {
                return problem;
            }

            if (!await db.Projects.AnyAsync(p => p.Id == id, ct))
            {
                return Results.NotFound();
            }

            var item = new WorkItem { ProjectId = id, Title = input.Title.Trim() };
            db.WorkItems.Add(item);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/projects/{id}", new ItemView(item.Id, item.Title, item.Done));
        });

        api.MapGet("/search", async (string? q, TaskBoardDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(q) || q.Length > 100)
            {
                return Results.Problem("q is required, up to 100 characters.", statusCode: StatusCodes.Status400BadRequest);
            }

            var projects = await db.Projects.Where(p => p.Name.Contains(q) || (p.Description != null && p.Description.Contains(q))).Select(p => p.Id).ToListAsync(ct);
            var items = await db.WorkItems.Where(i => i.Title.Contains(q)).Select(i => new { i.Id, i.ProjectId }).ToListAsync(ct);
            return Results.Ok(new { projects, items });
        });

        app.MapPost("/admin/tenants", CreateTenant).AllowAnonymous();
    }

    private static async Task<IResult> CreateTenant(CreateTenantInput input, HttpRequest request, TenantDirectory directory, IOptions<TaskBoardOptions> options, CancellationToken ct)
    {
        // A platform operation, not a tenant one, so it uses its own secret. Compared in constant time.
        var supplied = Encoding.UTF8.GetBytes(request.Headers["X-Admin-Key"].ToString());
        if (!CryptographicOperations.FixedTimeEquals(supplied, Encoding.UTF8.GetBytes(options.Value.AdminKey)))
        {
            return Results.Unauthorized();
        }

        if (!TenantNaming.IsValidSlug(input.Slug) || string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 200)
        {
            return Results.Problem("slug must be 3 to 30 lowercase letters or digits, and name 1 to 200 characters.", statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            var created = await directory.CreateAsync(input.Slug, input.Name, input.Isolation, ct);
            return Results.Created($"/admin/tenants/{created.Tenant.Slug}", new TenantCreated(created.Tenant.Id, created.Tenant.Slug, created.Tenant.Isolation, created.ApiKey));
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("already exists", StringComparison.Ordinal))
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }

    private static IResult? Validate(object input)
    {
        var results = new List<ValidationResult>();
        if (Validator.TryValidateObject(input, new ValidationContext(input), results, validateAllProperties: true))
        {
            return null;
        }

        return Results.ValidationProblem(results
            .SelectMany(r => r.MemberNames.DefaultIfEmpty(string.Empty), (r, member) => (member, r.ErrorMessage ?? "Invalid."))
            .GroupBy(e => e.member)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Item2).ToArray()));
    }
}
