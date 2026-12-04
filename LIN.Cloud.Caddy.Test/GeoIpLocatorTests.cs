using LIN.Cloud.Caddy.Services.Services;
using LIN.Cloud.Caddy.Services.Services.Implementations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LIN.Cloud.Caddy.Test;

// Usa la base de prueba oficial de MaxMind (TestData/GeoIP2-City-Test.mmdb), copiada al directorio de salida.
// Valores esperados tomados del spike S2.
// No cubierto: el truncado de Region/City a 128 caracteres; la base de prueba no tiene nombres tan largos.
public sealed class GeoIpLocatorTests : IDisposable
{
    private static readonly string TestDatabasePath = Path.Combine(AppContext.BaseDirectory, "TestData", "GeoIP2-City-Test.mmdb");

    private readonly GeoIpLocator _locator = Create(TestDatabasePath);
    private readonly List<string> _tempFiles = [];

    public void Dispose()
    {
        _locator.Dispose();
        foreach (var file in _tempFiles)
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    [Fact]
    public void TestDatabase_IsCopiedToOutput()
    {
        Assert.True(File.Exists(TestDatabasePath), $"Falta la base de prueba en {TestDatabasePath}");
    }

    [Fact]
    public void IsAvailable_WithTestDatabase_IsTrue()
    {
        Assert.True(_locator.IsAvailable);
    }

    [Theory]
    [InlineData("81.2.69.142", "GB", "England", "London")]
    [InlineData("2.125.160.216", "GB", "West Berkshire", "Boxford")]
    [InlineData("214.0.0.5", "SG", null, "Singapore")]
    [InlineData("149.101.100.0", "US", null, null)]
    public void Locate_KnownIp_ReturnsLocation(string ip, string country, string? region, string? city)
    {
        Assert.Equal(new GeoLocation(country, region, city), _locator.Locate(ip));
    }

    [Theory]
    [InlineData("::ffff:81.2.69.142")]
    [InlineData("81.2.69.142/32")]
    [InlineData("  81.2.69.142  ")]
    public void Locate_MappedOrCidrOrPadded_SameAsIpv4(string ip)
    {
        Assert.Equal(new GeoLocation("GB", "England", "London"), _locator.Locate(ip));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-ip")]
    public void Locate_EmptyOrInvalid_ReturnsUnknown(string? ip)
    {
        AssertUnknown(_locator.Locate(ip));
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("192.168.1.5")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void Locate_PrivateOrLoopback_ReturnsUnknown(string ip)
    {
        AssertUnknown(_locator.Locate(ip));
    }

    [Fact]
    public void Locate_IpNotInDatabase_ReturnsUnknown()
    {
        AssertUnknown(_locator.Locate("1.1.1.1"));
    }

    [Fact]
    public void Locate_RelativePath_ResolvesAgainstBaseDirectory()
    {
        using var locator = Create(Path.Combine("TestData", "GeoIP2-City-Test.mmdb"));

        Assert.True(locator.IsAvailable);
        Assert.Equal("GB", locator.Locate("81.2.69.142")?.Country);
    }

    [Fact]
    public void Locate_MissingDatabase_NotAvailableAndReturnsNull()
    {
        var logger = new CountingLogger<GeoIpLocator>();
        using var locator = Create(Path.Combine(AppContext.BaseDirectory, "TestData", $"no-existe-{Guid.NewGuid():N}.mmdb"), logger);

        Assert.False(locator.IsAvailable);
        Assert.Null(locator.Locate("81.2.69.142"));
        Assert.Null(locator.Locate("10.0.0.1"));
        Assert.False(locator.IsAvailable);
        Assert.Equal(1, logger.Count(LogLevel.Warning));
    }

    [Fact]
    public void Locate_CorruptDatabase_NotAvailableAndReturnsNull()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lin-caddy-corrupt-{Guid.NewGuid():N}.mmdb");
        _tempFiles.Add(path);
        var bytes = new byte[1024];
        new Random(42).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);

        var logger = new CountingLogger<GeoIpLocator>();
        using var locator = Create(path, logger);

        Assert.False(locator.IsAvailable);
        Assert.Null(locator.Locate("81.2.69.142"));
        Assert.Null(locator.Locate("81.2.69.142"));
        Assert.Equal(1, logger.Count(LogLevel.Warning));
    }

    [Fact]
    public void Locate_EmptyPath_NotAvailableAndReturnsNull()
    {
        using var locator = Create("");

        Assert.False(locator.IsAvailable);
        Assert.Null(locator.Locate("81.2.69.142"));
    }

    private static GeoIpLocator Create(string? path, ILogger<GeoIpLocator>? logger = null)
    {
        return new GeoIpLocator(Options.Create(new GeoIpOptions { CityDatabasePath = path }), logger ?? NullLogger<GeoIpLocator>.Instance);
    }

    private static void AssertUnknown(GeoLocation? location)
    {
        Assert.NotNull(location);
        Assert.Equal(GeoLocation.Unknown, location);
        Assert.Equal("ZZ", location.Country);
        Assert.Null(location.Region);
        Assert.Null(location.City);
    }

    private sealed class CountingLogger<T> : ILogger<T>
    {
        private readonly List<LogLevel> _levels = [];

        public int Count(LogLevel level)
        {
            lock (_levels)
                return _levels.Count(l => l == level);
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_levels)
                _levels.Add(logLevel);
        }
    }
}
