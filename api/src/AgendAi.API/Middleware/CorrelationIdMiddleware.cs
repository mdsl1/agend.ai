namespace AgendAi.API.Middleware;

using Serilog.Context;

public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = ObterOuGerarCorrelationId(context);

        context.TraceIdentifier = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });
        
        using (LogContext.PushProperty("CorrelationId", correlationId))
        {
            await next(context);
        }
    }

    private static string ObterOuGerarCorrelationId(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue(HeaderName, out var valorHeader))
        {
            var candidato = valorHeader.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(candidato) && candidato.Length <= 64)
            {
                return candidato;
            }
        }

        return Guid.CreateVersion7().ToString("N");
    }
}