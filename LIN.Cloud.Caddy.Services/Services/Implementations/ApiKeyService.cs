using System.Security.Cryptography;
using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;

namespace LIN.Cloud.Caddy.Services.Services.Implementations;

internal class ApiKeyService(IApiKeyRepository repository) : IApiKeyService
{
    public async Task<ApiKeyEntity> GenerateKey(string description)
    {
        var entity = new ApiKeyEntity
        {
            Key = GenerateSecureKey(),
            Description = description,
            CreatedAt = DateTime.UtcNow,
            IsActive = true
        };

        await repository.AddAsync(entity);
        await repository.SaveChangesAsync();

        return entity;
    }

    public async Task<List<ApiKeyEntity>> GetAllKeys()
    {
        return [.. await repository.GetAllAsync()];
    }

    public async Task<bool> DeactivateKey(string key)
    {
        var entity = await repository.GetByKeyAsync(key);
        if (entity is null)
            return false;

        entity.IsActive = false;
        await repository.SaveChangesAsync();
        return true;
    }

    private static string GenerateSecureKey()
    {
        var bytes = new byte[32];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        return Convert.ToBase64String(bytes)
            .Replace("+", "")
            .Replace("/", "")
            .TrimEnd('=');
    }
}
