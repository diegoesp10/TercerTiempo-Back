using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using TercerTiempo.Application.Abstractions.Errors;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Hosting;

// Lo que puede pedir cada dirección IP para recuperar la contraseña, aparte del límite general (Throttling): 5 enlaces
// cada 15 minutos, y 20 comprobaciones del enlace o intentos de poner la contraseña. Lo que llega a una misma cuenta lo
// limita aparte PasswordResetLimiter. Detrás del proxy la IP es la del visitante (UseForwardedHeaders).
public static class PasswordResetRateLimits
{
    public const string Forgot = "password-forgot";
    public const string Reset = "password-reset";

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    public static IServiceCollection AddPasswordResetRateLimits(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.AddPolicy(Forgot, http => PerIp(http, permits: 5));
            options.AddPolicy(Reset, http => PerIp(http, permits: 20));
            options.OnRejected = RejectAsync;
        });

    private static RateLimitPartition<string> PerIp(HttpContext http, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "desconocida", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = Window,
            QueueLimit = 0,
            AutoReplenishment = true,
        });

    private static async ValueTask RejectAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : Window;
        var minutes = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes));

        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        http.Response.Headers[HeaderNames.RetryAfter] = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

        var language = GlobalExceptionHandler.Language(http.Request);
        var messages = http.RequestServices.GetRequiredService<IErrorMessageResolver>();
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = await messages.ResolveAsync(ErrorCode.TitleTooManyRequests, language, [], cancellationToken),
            Detail = await messages.ResolveAsync(ErrorCode.AuthResetTooMany, language, [minutes], cancellationToken),
        };
        problem.Extensions["code"] = ErrorCode.AuthResetTooMany;

        await http.RequestServices.GetRequiredService<IProblemDetailsService>()
            .WriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem });
    }
}
