using NotaryPro.Web.Contracts;

namespace NotaryPro.Web.Hosting;

/// <summary>Blocks cross-origin browser mutations before API endpoints run.</summary>
public sealed class OriginGuardMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            && !HttpMethods.IsGet(context.Request.Method)
            && !HttpMethods.IsHead(context.Request.Method)
            && !HttpMethods.IsOptions(context.Request.Method)
            && context.Request.Headers.TryGetValue("Origin", out var originValues))
        {
            var verdict = OriginGuard.Evaluate(
                originValues.ToString(), context.Request.Scheme, context.Request.Host.Value ?? string.Empty);
            if (verdict != OriginVerdict.Allowed)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                var message = verdict == OriginVerdict.Malformed
                    ? "مصدر الطلب (Origin) غير صالح."
                    : "تم رفض الطلب لحماية الجلسة من الطلبات العابرة للمواقع (CSRF).";
                await context.Response.WriteAsJsonAsync(new ApiErrorResponse(message));
                return;
            }
        }

        await next(context);
    }
}
