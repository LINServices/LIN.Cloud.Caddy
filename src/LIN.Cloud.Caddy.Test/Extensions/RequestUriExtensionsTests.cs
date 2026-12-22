using LIN.Cloud.Caddy.Services.Extensions;

namespace LIN.Cloud.Caddy.Test.Extensions;

public class RequestUriExtensionsTests
{
    [Theory]
    [InlineData("/api/x?y=1", "/api/x")]
    [InlineData("", "/")]
    [InlineData(null, "/")]
    [InlineData("/", "/")]
    [InlineData("/users/123/orders/456", "/users/{id}/orders/{id}")]
    [InlineData("/files/3f2504e0-4f89-11d3-9a0c-0305e82c3301", "/files/{id}")]
    [InlineData("/blob/a1b2c3d4e5f60718", "/blob/{id}")]
    [InlineData("/t/AbCdEfGhIjKlMnOpQrStUvWxYz0123456789", "/t/{id}")]
    [InlineData("/about/", "/about")]
    [InlineData("//a//b", "/a/b")]
    [InlineData("/v2/products", "/v2/products")]
    [InlineData("/2024/report", "/{id}/report")]
    [InlineData("https://x.com/a?b=1", "/a")]
    [InlineData("https://x.com", "/")]
    [InlineData("/Docs/Intro#top", "/Docs/Intro")]
    [InlineData("*", "/*")]
    [InlineData("/_framework/blazor.webassembly.js", "/_framework/blazor.webassembly.js")]
    [InlineData("/cafe", "/cafe")]
    public void ToRoutePath_Examples_ReturnsExpected(string? uri, string expected)
    {
        Assert.Equal(expected, uri.ToRoutePath());
    }

    [Fact]
    public void ToRoutePath_LongUriWithoutIds_TruncatesToMaxLength()
    {
        var uri = string.Concat(Enumerable.Repeat("/segment", 256));
        Assert.Equal(2048, uri.Length);

        var path = uri.ToRoutePath();

        Assert.Equal(RequestUriExtensions.MaxLength, path.Length);
        Assert.Equal(uri[..RequestUriExtensions.MaxLength], path);
    }
}
