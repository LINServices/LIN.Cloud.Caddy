using LIN.Cloud.Caddy.Models.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Services.ApiKeys.Implementations;
using Moq;

namespace LIN.Cloud.Caddy.Test.Services.ApiKeys;

public class ApiKeyServiceTests
{
    private readonly Mock<IApiKeyRepository> _repositoryMock;
    private readonly ApiKeyService _apiKeyService;

    public ApiKeyServiceTests()
    {
        _repositoryMock = new Mock<IApiKeyRepository>();
        _apiKeyService = new ApiKeyService(_repositoryMock.Object);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetActiveKey_ReturnsOnlyActiveKeysAsync(bool isActive)
    {
        var apiKey = new ApiKeyEntity { Key = "k1", Description = "Agent", IsActive = isActive };
        _repositoryMock.Setup(r => r.GetByKeyAsync("k1")).ReturnsAsync(apiKey);

        Assert.Equal(isActive ? apiKey : null, await _apiKeyService.GetActiveKeyAsync("k1"));
        Assert.Null(await _apiKeyService.GetActiveKeyAsync("missing"));
    }

    [Fact]
    public async Task GenerateKey_CreatesAndReturnsKeyAsync()
    {
        var description = "Test Key";
        _repositoryMock.Setup(r => r.AddAsync(It.IsAny<ApiKeyEntity>())).Returns(Task.CompletedTask);
        _repositoryMock.Setup(r => r.SaveChangesAsync()).Returns(Task.CompletedTask);

        var result = await _apiKeyService.GenerateKeyAsync(description);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(description, result.Value.Description);
        Assert.False(string.IsNullOrEmpty(result.Value.Key));
        Assert.True(result.Value.IsActive);
        _repositoryMock.Verify(r => r.AddAsync(It.IsAny<ApiKeyEntity>()), Times.Once);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Once);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GenerateKey_BlankDescription_ReturnsFailureAsync(string description)
    {
        var result = await _apiKeyService.GenerateKeyAsync(description);

        Assert.False(result.IsSuccess);
        Assert.Equal("Description is required.", result.Error);
        _repositoryMock.Verify(r => r.AddAsync(It.IsAny<ApiKeyEntity>()), Times.Never);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task DeactivateKey_ExistingKey_ReturnsSuccessAsync()
    {
        var key = "existing-key";
        var entity = new ApiKeyEntity { Key = key, IsActive = true };
        _repositoryMock.Setup(r => r.GetByKeyAsync(key)).ReturnsAsync(entity);
        _repositoryMock.Setup(r => r.SaveChangesAsync()).Returns(Task.CompletedTask);

        var result = await _apiKeyService.DeactivateKeyAsync(key);

        Assert.True(result.IsSuccess);
        Assert.Equal("Key deactivated.", result.Value);
        Assert.False(entity.IsActive);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task DeactivateKey_NonExistingKey_ReturnsFailureAsync()
    {
        var key = "non-existing-key";
        _repositoryMock.Setup(r => r.GetByKeyAsync(key)).ReturnsAsync((ApiKeyEntity?)null);

        var result = await _apiKeyService.DeactivateKeyAsync(key);

        Assert.False(result.IsSuccess);
        Assert.Equal("Key not found.", result.Error);
        _repositoryMock.Verify(r => r.SaveChangesAsync(), Times.Never);
    }
}
