using System.ComponentModel.DataAnnotations;

namespace LIN.Cloud.Caddy.Models.Entities;

public class ApiKeyEntity
{
    [Key]
    public string Key { get; init; } = string.Empty;

    [Required]
    public string Description { get; init; } = string.Empty;

    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    public bool IsActive { get; set; } = true;
}
