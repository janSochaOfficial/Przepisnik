using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using RecipesList.Api.Middleware;
using RecipesList.Core.Common;

namespace RecipesList.Api.Hosting;

/// <summary>Names of the rate-limiter policies (TECHNICAL §3.5). Features attach them with <c>RequireRateLimiting</c>.</summary>
internal static class RateLimitPolicies
{
    /// <summary><c>auth/*</c>: per IP.</summary>
    public const string Auth = "auth";

    /// <summary><c>GET auth/config</c>: per IP, apart from the login limit so the sign-in page can always load.</summary>
    public const string AuthConfig = "auth-config";

    /// <summary>Creating products, tags and utensils (the shared catalog): per user, on top of the general write limit.</summary>
    public const string CatalogCreate = "catalog-create";

    /// <summary>Image uploads: per user.</summary>
    public const string Images = "images";

    /// <summary>Recipe import: per user.</summary>
    public const string Import = "import";
}

/// <summary>Permits per minute, configurable under <c>RateLimiting</c> (tests raise them).</summary>
internal sealed class RateLimitingOptions
{
    public const string Section = "RateLimiting";

    public int AuthPerMinute { get; set; } = 10;

    public int AuthConfigPerMinute { get; set; } = 60;

    /// <summary>All <c>POST</c>, <c>PUT</c>, <c>PATCH</c> and <c>DELETE</c> under <c>/api/v1</c>, per user (per IP when anonymous).</summary>
    public int WritesPerMinute { get; set; } = 120;

    public int CatalogCreatePerMinute { get; set; } = 30;

    public int ImagesPerMinute { get; set; } = 30;

    public int ImportPerMinute { get; set; } = 10;
}

internal static class RateLimitingSetup
{
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var limits = configuration.GetSection(RateLimitingOptions.Section).Get<RateLimitingOptions>() ?? new RateLimitingOptions();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, ct) =>
            {
                var problem = new ProblemDetails { Status = StatusCodes.Status429TooManyRequests, Title = "Too Many Requests" };
                problem.Extensions[ProblemCodes.CodeExtension] = ErrorCodes.RateLimited;
                var writer = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await writer.WriteAsync(new ProblemDetailsContext { HttpContext = context.HttpContext, ProblemDetails = problem });
            };

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                IsApiWrite(http.Request)
                    ? FixedWindow($"write:{UserKey(http)}", limits.WritesPerMinute)
                    : RateLimitPartition.GetNoLimiter("none"));

            options.AddPolicy(RateLimitPolicies.AuthConfig, http =>
                FixedWindow($"ip:{http.Connection.RemoteIpAddress}", limits.AuthConfigPerMinute));
            options.AddPolicy(RateLimitPolicies.CatalogCreate, http =>
                FixedWindow(UserKey(http), limits.CatalogCreatePerMinute));
            options.AddPolicy(RateLimitPolicies.Auth, http =>
                FixedWindow($"ip:{http.Connection.RemoteIpAddress}", limits.AuthPerMinute));
            options.AddPolicy(RateLimitPolicies.Images, http => FixedWindow(UserKey(http), limits.ImagesPerMinute));
            options.AddPolicy(RateLimitPolicies.Import, http => FixedWindow(UserKey(http), limits.ImportPerMinute));
        });

        return services;
    }

    private static bool IsApiWrite(HttpRequest request) =>
        request.Path.StartsWithSegments("/api/v1", StringComparison.OrdinalIgnoreCase)
        && (HttpMethods.IsPost(request.Method) || HttpMethods.IsPut(request.Method)
            || HttpMethods.IsPatch(request.Method) || HttpMethods.IsDelete(request.Method));

    private static RateLimitPartition<string> FixedWindow(string key, int permitsPerMinute) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });

    private static string UserKey(HttpContext http) =>
        http.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } id ? $"user:{id}" : $"ip:{http.Connection.RemoteIpAddress}";
}
