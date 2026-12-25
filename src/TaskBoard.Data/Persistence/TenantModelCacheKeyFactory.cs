using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace TaskBoard.Data.Persistence;

/// <summary>
/// EF Core builds a model once per context type and caches it. With schema-per-tenant the model differs per
/// schema, so the schema must be part of the cache key; otherwise every tenant would get the first tenant's schema.
/// </summary>
internal sealed class TenantModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) =>
        (context.GetType(), (context as TaskBoardDbContext)?.Schema, designTime);
}
