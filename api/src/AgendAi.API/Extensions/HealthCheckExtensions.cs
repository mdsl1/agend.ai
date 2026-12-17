namespace AgendAi.API.Extensions;

using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

public static class HealthChecksExtensions
{
    private const string ReadyTag = "ready";

    public static IServiceCollection AddApiHealthChecks(
        this IServiceCollection services,
        string connectionString
    )
    {
        services
            .AddHealthChecks()
            .AddNpgSql(
                connectionString: connectionString,
                name: "postgresql",
                tags: [ReadyTag]
            );
        
        return services;
    }

    public static WebApplication MapApiHealthChecks(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = WriteJsonResponseAsync
        });

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(ReadyTag),
            ResponseWriter = WriteJsonResponseAsync
        });

        return app;
    }

    private static Task WriteJsonResponseAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";

        var payload = new
        {
            status = report.Status.ToString(),
            duracaoTotalMs = Math.Round(report.TotalDuration.TotalMilliseconds, 2),
            verificacoes = report.Entries.Select(entry => new
            {
                nome = entry.Key,
                status = entry.Value.Status.ToString(),
                duracaoMs = Math.Round(entry.Value.Duration.TotalMilliseconds, 2),
                erro = entry.Value.Exception?.Message
            })
        };

        return context.Response.WriteAsync(JsonSerializer.Serialize(payload));
    }
}