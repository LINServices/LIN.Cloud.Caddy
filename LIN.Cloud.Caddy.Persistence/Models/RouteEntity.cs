using System.ComponentModel.DataAnnotations;

namespace LIN.Cloud.Caddy.Persistence.Models;

public class RouteEntity
{
    [Key]
    public string Id { get; set; } = string.Empty;

    [Required]
    public string Host { get; set; } = string.Empty;

    [Required]
    public string Target { get; set; } = "127.0.0.1";

    public int Port { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Dueño lógico de la ruta (por ejemplo "res:{appResourceId}"). Null en rutas de plataforma.
    /// </summary>
    [MaxLength(200)]
    public string? Owner { get; set; }
}