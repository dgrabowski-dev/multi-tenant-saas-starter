using System.ComponentModel.DataAnnotations;

namespace TaskBoard.Api;

public sealed class TaskBoardOptions
{
    public const string Section = "TaskBoard";

    /// <summary>Prefix for every database the app creates, so test runs and environments do not collide.</summary>
    [Required, RegularExpression("^[A-Za-z][A-Za-z0-9_]{0,40}$")]
    public string DatabasePrefix { get; set; } = "TaskBoard";

    /// <summary>Secret for POST /admin/tenants. Set it through user-secrets or the environment, never in appsettings.json.</summary>
    [Required, MinLength(32)]
    public string AdminKey { get; set; } = "";
}
