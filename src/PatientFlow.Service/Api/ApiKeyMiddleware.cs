using System.Net;
using System.Security.Cryptography;
using System.Text;
using PatientFlow.Service.Services;

namespace PatientFlow.Service.Api;

/// <summary>
/// Prístup z localhost je voľný (lokálna konzola a prehrávač). Zvonka treba API kľúč v hlavičke X-Api-Key
/// (alebo ?key= pre EventSource a obrázky). Statické súbory konzoly sú voľné, dáta nie.
/// </summary>
public sealed class ApiKeyMiddleware(RequestDelegate next, AppState state)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path;
        var protectedPath = path.StartsWithSegments("/api") || path.StartsWithSegments("/metrics");
        if (!protectedPath || IsLocal(ctx) || HasValidKey(ctx))
        {
            await next(ctx);
            return;
        }
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await ctx.Response.WriteAsJsonAsync(new { error = "Chýba alebo je nesprávny API kľúč (hlavička X-Api-Key)." });
    }

    public static bool IsLocal(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        return ip is null || IPAddress.IsLoopback(ip); // null = testovací server v pamäti
    }

    private bool HasValidKey(HttpContext ctx)
    {
        var expected = state.Settings.ApiKey;
        if (string.IsNullOrEmpty(expected)) return false;
        var given = ctx.Request.Headers["X-Api-Key"].FirstOrDefault() ?? ctx.Request.Query["key"].FirstOrDefault();
        if (string.IsNullOrEmpty(given)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));
    }
}
