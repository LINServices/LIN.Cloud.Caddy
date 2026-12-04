using LIN.Cloud.Caddy.Persistence.Dtos;
using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
using LIN.Cloud.Caddy.Services.Services;
using LIN.Cloud.Caddy.Services.Services.Implementations;
using Moq;

namespace LIN.Cloud.Caddy.Test;

public class TelemetryServiceTests
{
    private const string SampleLine = """{"level":"info","ts":1764547200.5,"logger":"http.log.access.access","msg":"handled request","request":{"remote_ip":"10.0.0.1","remote_port":"51234","client_ip":"181.1.2.3","proto":"HTTP/2.0","method":"GET","host":"App.LinApps.xyz:443","uri":"/api/x?y=1","headers":{}},"bytes_read":0,"user_id":"","duration":0.0425,"size":512,"status":404,"resp_headers":{}}""";

    private readonly Mock<IRequestLogRepository> _repoMock = new();
    private readonly TelemetryService _service;

    public TelemetryServiceTests()
    {
        _service = new TelemetryService(_repoMock.Object, new Mock<IGeoLocator>().Object);
    }

    [Fact]
    public void Parse_CaddyAccessLog_MapsFields()
    {
        var log = TelemetryService.Parse(SampleLine);

        Assert.NotNull(log);
        Assert.Equal("app.linapps.xyz", log.Host);
        Assert.Equal("GET", log.Method);
        Assert.Equal("/api/x?y=1", log.Uri);
        Assert.Equal(404, log.Status);
        Assert.Equal(42.5, log.DurationMs, 3);
        Assert.Equal(512, log.Size);
        Assert.Equal("181.1.2.3", log.RemoteIp);
        Assert.Equal(new DateTime(2025, 12, 1, 0, 0, 0, 500, DateTimeKind.Utc), log.Timestamp);
        Assert.Equal(64, log.Id.Length);
    }

    [Fact]
    public void Parse_SameEvent_SameId()
    {
        Assert.Equal(TelemetryService.Parse(SampleLine)!.Id, TelemetryService.Parse(SampleLine + "\r")!.Id);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"level":"info","msg":"other"}""")]
    [InlineData("""{"request":{"host":"a"}}""")]
    [InlineData("123")]
    [InlineData("[1,2]")]
    [InlineData("\"text\"")]
    [InlineData("""{"ts":1e20,"request":{"host":"a"}}""")]
    [InlineData("""{"ts":-1e20,"request":{"host":"a"}}""")]
    [InlineData("""{"ts":"9999-01-01T00:00:00Z","request":{"host":"a"}}""")]
    public void Parse_Invalid_ReturnsNull(string raw)
    {
        Assert.Null(TelemetryService.Parse(raw));
    }

    [Theory]
    [InlineData("Example.com", "example.com")]
    [InlineData("example.com:8080", "example.com")]
    [InlineData("[::1]:80", "[::1]")]
    [InlineData("::1", "::1")]
    public void NormalizeHost_Works(string input, string expected)
    {
        Assert.Equal(expected, TelemetryService.NormalizeHost(input));
    }

    [Theory]
    [InlineData(null, 60)]
    [InlineData("minute", 1)]
    [InlineData("5m", 5)]
    [InlineData("6h", 360)]
    [InlineData("1d", 1440)]
    [InlineData("abc", null)]
    [InlineData("0m", null)]
    public void ParseInterval_Works(string? input, int? expected)
    {
        Assert.Equal(expected, TelemetryService.ParseInterval(input));
    }

    [Fact]
    public async Task Ingest_Ndjson_CountsInvalidAndSavesValid()
    {
        IReadOnlyCollection<RequestLogEntity>? saved = null;
        _repoMock.Setup(r => r.AddNewAsync(It.IsAny<IReadOnlyCollection<RequestLogEntity>>()))
            .Callback<IReadOnlyCollection<RequestLogEntity>>(l => saved = l)
            .ReturnsAsync(1);

        var result = await _service.Ingest(SampleLine + "\n\ngarbage\n");

        Assert.Equal(2, result.Received);
        Assert.Equal(1, result.Invalid);
        Assert.Equal(1, result.Inserted);
        Assert.Single(saved!);
    }

    [Fact]
    public async Task Ingest_JsonArray_IsAccepted()
    {
        _repoMock.Setup(r => r.AddNewAsync(It.IsAny<IReadOnlyCollection<RequestLogEntity>>()))
            .ReturnsAsync((IReadOnlyCollection<RequestLogEntity> l) => l.Count);

        var result = await _service.Ingest($"[{SampleLine},{SampleLine}]");

        Assert.Equal(2, result.Received);
        Assert.Equal(0, result.Invalid);
    }

    [Fact]
    public async Task Ingest_PoisonLines_DoNotFailBatch()
    {
        _repoMock.Setup(r => r.AddNewAsync(It.IsAny<IReadOnlyCollection<RequestLogEntity>>()))
            .ReturnsAsync((IReadOnlyCollection<RequestLogEntity> l) => l.Count);

        var result = await _service.Ingest($"[{SampleLine},123,\"x\",{{\"ts\":1e300,\"request\":{{}}}}]");

        Assert.Equal(4, result.Received);
        Assert.Equal(3, result.Invalid);
        Assert.Equal(1, result.Inserted);
    }

    [Fact]
    public async Task Ingest_RepositoryFails_Throws()
    {
        _repoMock.Setup(r => r.AddNewAsync(It.IsAny<IReadOnlyCollection<RequestLogEntity>>()))
            .ThrowsAsync(new InvalidOperationException("db down"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.Ingest(SampleLine));
    }

    [Fact]
    public void NormalizeHosts_SplitsCommasLowercasesAndDedupes()
    {
        var hosts = TelemetryService.NormalizeHosts(["App.com, www.app.com", "app.com:443", " ", "WWW.APP.COM"]);

        Assert.Equal(["app.com", "www.app.com"], hosts);
    }

    [Fact]
    public async Task GroupQueries_ValidateHostList()
    {
        var empty = await _service.GetStatusCounts([" ", ","], null, null);
        Assert.False(empty.Success);

        var tooMany = await _service.GetTimeline(Enumerable.Range(0, 101).Select(i => $"h{i}.com"), null, null, null);
        Assert.False(tooMany.Success);

        _repoMock.Verify(r => r.GetStatusCountsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>()), Times.Never);
    }

    [Fact]
    public async Task GetHostSummary_GroupsHostsAndReturnsNullWhenEmpty()
    {
        _repoMock.Setup(r => r.GetGroupSummaryAsync(It.Is<IReadOnlyCollection<string>>(h => h.SequenceEqual(new[] { "a.com", "b.com" })), It.IsAny<DateTime>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new HostTelemetrySummary { Total = 7 });

        var found = await _service.GetHostSummary(["a.com", "B.com"], null, null);
        Assert.True(found.Success);
        Assert.Equal("a.com,b.com", found.Data!.Host);
        Assert.Equal(7, found.Data.Total);

        _repoMock.Setup(r => r.GetGroupSummaryAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new HostTelemetrySummary());
        var none = await _service.GetHostSummary(["c.com"], null, null);
        Assert.True(none.Success);
        Assert.Null(none.Data);
    }

    [Fact]
    public void Parse_SampleLine_SetsNormalizedPath()
    {
        var log = TelemetryService.Parse(SampleLine);

        Assert.NotNull(log);
        Assert.Equal("/api/x?y=1", log.Uri);
        Assert.Equal("/api/x", log.Path);
    }

    [Fact]
    public void Parse_WithoutUri_SetsRootPath()
    {
        var log = TelemetryService.Parse("""{"ts":1764547200.5,"request":{"host":"a.com","method":"GET"},"status":200}""");

        Assert.NotNull(log);
        Assert.Equal(string.Empty, log.Uri);
        Assert.Equal("/", log.Path);
    }

    [Fact]
    public async Task GetRoutes_NoHosts_ReturnsHostError()
    {
        var result = await _service.GetRoutes([" ", ","], null, null, null, null);

        Assert.False(result.Success);
        Assert.Equal("Se requiere al menos un host.", result.Message);
        VerifyGetRoutesNeverCalled();
    }

    [Fact]
    public async Task GetRoutes_TooManyHosts_ReturnsHostError()
    {
        var result = await _service.GetRoutes(Enumerable.Range(0, 101).Select(i => $"h{i}.com"), null, null, null, null);

        Assert.False(result.Success);
        Assert.Equal("Se admiten como máximo 100 hosts por consulta.", result.Message);
        VerifyGetRoutesNeverCalled();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GetRoutes_FromNotBeforeTo_ReturnsError(int offsetHours)
    {
        var to = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);

        var result = await _service.GetRoutes(["a.com"], to.AddHours(-offsetHours), to, null, null);

        Assert.False(result.Success);
        Assert.Equal("'from' debe ser anterior a 'to'.", result.Message);
        VerifyGetRoutesNeverCalled();
    }

    [Fact]
    public async Task GetRoutes_ToAtMinValue_ReturnsError()
    {
        var to = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);

        var result = await _service.GetRoutes(["a.com"], null, to, null, null);

        Assert.False(result.Success);
        Assert.Equal("'from' debe ser anterior a 'to'.", result.Message);
        VerifyGetRoutesNeverCalled();
    }

    [Fact]
    public async Task GetRoutes_RangeOver31Days_ReturnsError()
    {
        var to = new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc);

        var result = await _service.GetRoutes(["a.com"], to.AddDays(-40), to, null, null);

        Assert.False(result.Success);
        Assert.Equal("El rango no puede superar 31 días.", result.Message);
        VerifyGetRoutesNeverCalled();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public async Task GetRoutes_TopOutOfRange_ReturnsError(int top)
    {
        var to = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);

        var result = await _service.GetRoutes(["a.com"], to.AddDays(-1), to, null, top);

        Assert.False(result.Success);
        Assert.Equal("'top' debe estar entre 1 y 500.", result.Message);
        VerifyGetRoutesNeverCalled();
    }

    [Fact]
    public async Task GetRoutes_SearchTooLong_ReturnsError()
    {
        var to = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);

        var result = await _service.GetRoutes(["a.com"], to.AddDays(-1), to, new string('a', 201), null);

        Assert.False(result.Success);
        Assert.Equal("'search' admite como máximo 200 caracteres.", result.Message);
        VerifyGetRoutesNeverCalled();
    }

    [Fact]
    public async Task GetRoutes_BlankSearch_QueriesWithoutFilter()
    {
        var to = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        _repoMock.Setup(r => r.GetRoutesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string?>(), It.IsAny<int>()))
            .ReturnsAsync([]);

        var result = await _service.GetRoutes(["a.com"], to.AddDays(-1), to, "   ", null);

        Assert.True(result.Success);
        _repoMock.Verify(r => r.GetRoutesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), null, It.IsAny<int>()), Times.Once);
    }

    [Fact]
    public async Task GetRoutes_WithoutTop_UsesDefaultAndReturnsData()
    {
        var to = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var from = to.AddDays(-1);
        List<RouteTelemetry> routes = [new RouteTelemetry { Method = "GET", Path = "/api/x", Total = 3 }];
        _repoMock.Setup(r => r.GetRoutesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string?>(), It.IsAny<int>()))
            .ReturnsAsync(routes);

        var result = await _service.GetRoutes(["A.com", "b.com"], from, to, null, null);

        Assert.True(result.Success);
        Assert.Equal(string.Empty, result.Message);
        Assert.Same(routes, result.Data);
        _repoMock.Verify(r => r.GetRoutesAsync(It.Is<IReadOnlyCollection<string>>(h => h.SequenceEqual(new[] { "a.com", "b.com" })), from, to, null, 100), Times.Once);
    }

    [Fact]
    public async Task BackfillPaths_GroupsByPath_UpdatesEachRouteAndReturnsRows()
    {
        _repoMock.Setup(r => r.GetWithoutPathAsync(2000, It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new RequestLogUri { Id = "1", Uri = "/users/1" },
                new RequestLogUri { Id = "2", Uri = "/users/2?x=1" },
                new RequestLogUri { Id = "3", Uri = "/about" }
            ]);
        _repoMock.Setup(r => r.SetPathAsync(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyCollection<string> ids, CancellationToken _) => ids.Count);

        var processed = await _service.BackfillPaths(2000);

        Assert.Equal(3, processed);
        _repoMock.Verify(r => r.SetPathAsync("/users/{id}", It.Is<IReadOnlyCollection<string>>(ids => ids.OrderBy(i => i).SequenceEqual(new[] { "1", "2" })), It.IsAny<CancellationToken>()), Times.Once);
        _repoMock.Verify(r => r.SetPathAsync("/about", It.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { "3" })), It.IsAny<CancellationToken>()), Times.Once);
        _repoMock.Verify(r => r.SetPathAsync(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task BackfillPaths_NoRows_ReturnsZero()
    {
        _repoMock.Setup(r => r.GetWithoutPathAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var processed = await _service.BackfillPaths(2000);

        Assert.Equal(0, processed);
        _repoMock.Verify(r => r.SetPathAsync(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task BackfillPaths_NothingUpdated_ReturnsZero()
    {
        _repoMock.Setup(r => r.GetWithoutPathAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new RequestLogUri { Id = "1", Uri = "/a" },
                new RequestLogUri { Id = "2", Uri = "/b" }
            ]);
        _repoMock.Setup(r => r.SetPathAsync(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var processed = await _service.BackfillPaths(2000);

        Assert.Equal(0, processed);
    }

    [Fact]
    public async Task Ingest_SameIpInBatch_LocatesOnceAndSharesLocation()
    {
        var geoMock = new Mock<IGeoLocator>();
        var location = new GeoLocation("CO", "Bogota D.C.", "Bogota");
        geoMock.Setup(g => g.Locate(It.IsAny<string?>())).Returns(location);
        var service = new TelemetryService(_repoMock.Object, geoMock.Object);
        IReadOnlyCollection<RequestLogEntity>? saved = null;
        _repoMock.Setup(r => r.AddNewAsync(It.IsAny<IReadOnlyCollection<RequestLogEntity>>()))
            .Callback<IReadOnlyCollection<RequestLogEntity>>(l => saved = l)
            .ReturnsAsync((IReadOnlyCollection<RequestLogEntity> l) => l.Count);

        var result = await service.Ingest(string.Join("\n", SampleLineAt(1), SampleLineAt(2), SampleLineAt(3)));

        Assert.Equal(3, result.Received);
        Assert.Equal(3, result.Inserted);
        Assert.Equal(0, result.Invalid);
        geoMock.Verify(g => g.Locate("181.1.2.3"), Times.Once);
        geoMock.Verify(g => g.Locate(It.IsAny<string?>()), Times.Once);
        Assert.Equal(3, saved!.Count);
        Assert.All(saved, log =>
        {
            Assert.Equal("CO", log.Country);
            Assert.Equal("Bogota D.C.", log.Region);
            Assert.Equal("Bogota", log.City);
        });
    }

    [Fact]
    public async Task Ingest_LocatorWithoutDatabase_LeavesGeoNull()
    {
        var geoMock = new Mock<IGeoLocator>();
        geoMock.Setup(g => g.Locate(It.IsAny<string?>())).Returns((GeoLocation?)null);
        var service = new TelemetryService(_repoMock.Object, geoMock.Object);
        IReadOnlyCollection<RequestLogEntity>? saved = null;
        _repoMock.Setup(r => r.AddNewAsync(It.IsAny<IReadOnlyCollection<RequestLogEntity>>()))
            .Callback<IReadOnlyCollection<RequestLogEntity>>(l => saved = l)
            .ReturnsAsync(1);

        var result = await service.Ingest(SampleLine + "\n\ngarbage\n");

        Assert.Equal(2, result.Received);
        Assert.Equal(1, result.Invalid);
        Assert.Equal(1, result.Inserted);
        var log = Assert.Single(saved!);
        Assert.Null(log.Country);
        Assert.Null(log.Region);
        Assert.Null(log.City);
    }

    [Fact]
    public async Task Ingest_ClientIpDiffersFromRemoteIp_LocatesClientIp()
    {
        var geoMock = new Mock<IGeoLocator>();
        geoMock.Setup(g => g.Locate("181.1.2.3")).Returns(new GeoLocation("CO", null, null));
        geoMock.Setup(g => g.Locate("10.0.0.1")).Returns(GeoLocation.Unknown);
        var service = new TelemetryService(_repoMock.Object, geoMock.Object);
        IReadOnlyCollection<RequestLogEntity>? saved = null;
        _repoMock.Setup(r => r.AddNewAsync(It.IsAny<IReadOnlyCollection<RequestLogEntity>>()))
            .Callback<IReadOnlyCollection<RequestLogEntity>>(l => saved = l)
            .ReturnsAsync(1);

        await service.Ingest(SampleLine);

        geoMock.Verify(g => g.Locate("181.1.2.3"), Times.Once);
        geoMock.Verify(g => g.Locate("10.0.0.1"), Times.Never);
        Assert.Equal("CO", Assert.Single(saved!).Country);
    }

    [Fact]
    public async Task GetCountries_NoHosts_ReturnsHostError()
    {
        var result = await _service.GetCountries([" ", ","], null, null);

        Assert.False(result.Success);
        Assert.Equal("Se requiere al menos un host.", result.Message);
        Assert.Empty(result.Data);
        VerifyGetCountriesNeverCalled();
    }

    [Fact]
    public async Task GetCountries_TooManyHosts_ReturnsHostError()
    {
        var result = await _service.GetCountries(Enumerable.Range(0, 101).Select(i => $"h{i}.com"), null, null);

        Assert.False(result.Success);
        Assert.Equal("Se admiten como máximo 100 hosts por consulta.", result.Message);
        VerifyGetCountriesNeverCalled();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GetCountries_FromNotBeforeTo_ReturnsError(int offsetHours)
    {
        var to = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);

        var result = await _service.GetCountries(["a.com"], to.AddHours(-offsetHours), to);

        Assert.False(result.Success);
        Assert.Equal("'from' debe ser anterior a 'to'.", result.Message);
        VerifyGetCountriesNeverCalled();
    }

    [Fact]
    public async Task GetCountries_RangeOver31Days_ReturnsError()
    {
        var to = new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc);

        var result = await _service.GetCountries(["a.com"], to.AddDays(-31).AddSeconds(-1), to);

        Assert.False(result.Success);
        Assert.Equal("El rango no puede superar 31 días.", result.Message);
        VerifyGetCountriesNeverCalled();
    }

    [Fact]
    public async Task GetCountries_Exactly31Days_QueriesRepository()
    {
        var to = new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc);
        var from = to.AddDays(-31);
        _repoMock.Setup(r => r.GetCountriesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>()))
            .ReturnsAsync([]);

        var result = await _service.GetCountries(["a.com"], from, to);

        Assert.True(result.Success);
        _repoMock.Verify(r => r.GetCountriesAsync(It.IsAny<IReadOnlyCollection<string>>(), from, to), Times.Once);
    }

    [Fact]
    public async Task GetCountries_WithoutRange_UsesLast24Hours()
    {
        DateTime? start = null, end = null;
        _repoMock.Setup(r => r.GetCountriesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>()))
            .Callback<IReadOnlyCollection<string>, DateTime, DateTime>((_, f, t) => (start, end) = (f, t))
            .ReturnsAsync([]);

        var before = DateTime.UtcNow;
        var result = await _service.GetCountries(["a.com"], null, null);
        var after = DateTime.UtcNow;

        Assert.True(result.Success);
        Assert.NotNull(end);
        Assert.InRange(end!.Value, before, after);
        Assert.Equal(TimeSpan.FromHours(24), end.Value - start!.Value);
    }

    [Fact]
    public async Task GetCountries_Valid_ReturnsRepositoryDataWithNormalizedHosts()
    {
        var to = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var from = to.AddDays(-1);
        List<CountryTelemetry> countries =
        [
            new CountryTelemetry { Country = "CO", Total = 90 },
            new CountryTelemetry { Country = "ZZ", Total = 5 },
            new CountryTelemetry { Country = null, Total = 7 }
        ];
        _repoMock.Setup(r => r.GetCountriesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>()))
            .ReturnsAsync(countries);

        var result = await _service.GetCountries(["A.com", "b.com:443"], from, to);

        Assert.True(result.Success);
        Assert.Equal(string.Empty, result.Message);
        Assert.Same(countries, result.Data);
        _repoMock.Verify(r => r.GetCountriesAsync(It.Is<IReadOnlyCollection<string>>(h => h.SequenceEqual(new[] { "a.com", "b.com" })), from, to), Times.Once);
    }

    private static string SampleLineAt(int second)
    {
        return SampleLine.Replace("\"ts\":1764547200.5", $"\"ts\":{1764547200 + second}.5");
    }

    private void VerifyGetCountriesNeverCalled()
    {
        _repoMock.Verify(r => r.GetCountriesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>()), Times.Never);
    }

    private void VerifyGetRoutesNeverCalled()
    {
        _repoMock.Verify(r => r.GetRoutesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string?>(), It.IsAny<int>()), Times.Never);
    }
}
