using LIN.Cloud.Caddy.Persistence.Dtos;
using LIN.Cloud.Caddy.Persistence.Entities;
using LIN.Cloud.Caddy.Persistence.Repositories;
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
        _service = new TelemetryService(_repoMock.Object);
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
}
