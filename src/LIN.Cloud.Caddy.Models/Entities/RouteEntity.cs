using System.ComponentModel.DataAnnotations;

namespace LIN.Cloud.Caddy.Models.Entities;

public class RouteEntity
{
    [Key]
    public string Id { get; init; } = string.Empty;

    [Required]
    public string Host { get; set; } = string.Empty;

    [Required]
    public string Target { get; set; } = "127.0.0.1";

    public int Port { get; set; }

    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    public bool IsActive { get; set; } = true;

    // Dueño lógico de la ruta (por ejemplo "res:{appResourceId}"). Null en rutas de plataforma.
    [MaxLength(200)]
    public string? Owner { get; set; }
}
