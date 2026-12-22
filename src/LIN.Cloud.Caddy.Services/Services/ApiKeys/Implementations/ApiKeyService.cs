using System.Security.Cryptography;
using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Models.Results;
using LIN.Cloud.Caddy.Persistence.Repositories;

namespace LIN.Cloud.Caddy.Services.Services.ApiKeys.Implementations;

internal class ApiKeyService(IApiKeyRepository repository) : IApiKeyService
{
    private const int KeyByteLength = 32;

    public async Task<Result<ApiKeyEntity>> GenerateKeyAsync(string description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return Result<ApiKeyEntity>.Failure("Description is required.");

        var apiKey = new ApiKeyEntity
        {
            Key = GenerateSecureKey(),
            Description = description,
            CreatedAt = DateTime.UtcNow,
            IsActive = true
        };

        await repository.AddAsync(apiKey);
        await repository.SaveChangesAsync();

        return Result<ApiKeyEntity>.Success(apiKey);
    }

    public async Task<List<ApiKeyEntity>> GetAllKeysAsync()
    {
        return [.. await repository.GetAllAsync()];
    }

    public async Task<ApiKeyEntity?> GetActiveKeyAsync(string key)
    {
        var apiKey = await repository.GetByKeyAsync(key);
        return apiKey is { IsActive: true } ? apiKey : null;
    }

    public async Task<Result<string>> DeactivateKeyAsync(string key)
    {
        var apiKey = await repository.GetByKeyAsync(key);
        if (apiKey is null)
            return Result<string>.Failure("Key not found.");

        apiKey.IsActive = false;
        await repository.SaveChangesAsync();

        return Result<string>.Success("Key deactivated.");
    }

    private static string GenerateSecureKey()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeyByteLength))
            .Replace("+", "")
            .Replace("/", "")
            .TrimEnd('=');
    }
}
