namespace TaskBoard.Data.Domain;

/// <summary>Every tenant-owned row carries its tenant, whatever the isolation mode.</summary>
public interface ITenantOwned
{
    Guid TenantId { get; set; }
}

public sealed class Project : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public List<WorkItem> Items { get; set; } = [];
}

public sealed class WorkItem : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    public Guid ProjectId { get; set; }

    public required string Title { get; set; }

    public bool Done { get; set; }
}
