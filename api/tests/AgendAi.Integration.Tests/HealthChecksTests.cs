namespace AgendAi.Integration.Tests;

using System.Net;
using AgendAi.Integration.Tests.Infrastructure;

public sealed class HealthChecksTests(ApiWebApplicationFactory factory) :IClassFixture<ApiWebApplicationFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task HealthLive_DeveRetornar200ECorrelationIdHeader()
    {
        var res = await _client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True(res.Headers.Contains("X-Correlation-Id"));
    }

    [Fact]
    public async Task HealthReady_ComPostgresSaudavel_DeveRetornar200()
    {
        var res = await _client.GetAsync("/health/ready");
        var body = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("\"postgresql\"", body);
        Assert.Contains("\"Healthy\"", body);
    }
}