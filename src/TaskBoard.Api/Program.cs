using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TaskBoard.Api;
using TaskBoard.Data.Catalog;
using TaskBoard.Data.Persistence;
using TaskBoard.Data.Tenancy;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<TaskBoardOptions>()
    .Bind(builder.Configuration.GetSection(TaskBoardOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();

var server = builder.Configuration.GetConnectionString("SqlServer")
    ?? throw new InvalidOperationException("Connection string 'SqlServer' (a server, no database) is not configured.");

builder.Services.AddSingleton(sp => new TenantNaming(server, sp.GetRequiredService<IOptions<TaskBoardOptions>>().Value.DatabasePrefix));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<CatalogDbContext>((sp, options) =>
{
    var naming = sp.GetRequiredService<TenantNaming>();
    options.UseSqlServer(naming.ConnectionString(naming.CatalogDatabase));
});
builder.Services.AddScoped<TenantDirectory>();

// The tenant comes from the authenticated principal; everything tenant-scoped is built from it per request.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext>(sp =>
    TenantClaims.FromUser(sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.User, sp.GetRequiredService<TenantNaming>()));
builder.Services.AddScoped(sp => TaskBoardDbContextOptions.Create(sp.GetRequiredService<ITenantContext>()));

builder.Services.AddAuthentication(ApiKeyAuthentication.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, ApiKeyAuthentication>(ApiKeyAuthentication.SchemeName, null);
builder.Services.AddAuthorization();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddHealthChecks().AddDbContextCheck<CatalogDbContext>();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.MigrateAsync();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health").AllowAnonymous();
app.MapTaskBoard();

await app.RunAsync();

/// <summary>Visible to WebApplicationFactory.</summary>
public partial class Program;
