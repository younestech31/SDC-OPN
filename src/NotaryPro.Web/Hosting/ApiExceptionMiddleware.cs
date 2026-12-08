using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Exceptions;
using NotaryPro.Web.Contracts;

namespace NotaryPro.Web.Hosting;

/// <summary>Maps API failures to fixed public messages, never exception text.</summary>
public sealed class ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The client has disconnected; there is no response to send.
        }
        catch (Exception exception)
        {
            // Once a response has started we cannot replace it with a JSON error.
            if (context.Response.HasStarted)
                throw;

            var error = ApiExceptionMapper.Map(exception);
            if (error.StatusCode == StatusCodes.Status500InternalServerError)
            {
                // Do not log exception messages, stack traces, request paths or inputs:
                // these may contain credentials, database paths or financial data.
                logger.LogError("An unexpected API error occurred.");
            }

            context.Response.Clear();
            context.Response.StatusCode = error.StatusCode;
            await context.Response.WriteAsJsonAsync(new ApiErrorResponse(error.Message));
        }
    }
}

public readonly record struct PublicApiError(int StatusCode, string Message);

public static class ApiExceptionMapper
{
    public static PublicApiError Map(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            BackupExportSizeLimitExceededException limit => new(StatusCodes.Status413PayloadTooLarge,
                $"حجم قاعدة البيانات يتجاوز الحد الأقصى لتصدير نسخة قابلة للاستعادة عبر الواجهة ({limit.MaximumSizeBytes / (1024 * 1024)} ميغابايت). لم تُنشر نسخة غير قابلة للاستعادة."),
            UnauthorizedAccessException => new(StatusCodes.Status401Unauthorized,
                "تعذر التحقق من الصلاحية أو الوصول إلى المورد المطلوب."),
            KeyNotFoundException or OfficeFileNotFoundException => new(StatusCodes.Status404NotFound,
                "المورد المطلوب غير موجود."),
            SqliteException { SqliteErrorCode: 26 } => new(StatusCodes.Status401Unauthorized,
                "عبارة المرور غير صحيحة أو أن ملف قاعدة البيانات المشفرة غير صالح."),
            SqliteException or DbUpdateException => new(StatusCodes.Status400BadRequest,
                "تعذر حفظ العملية في قاعدة البيانات. تحقق من البيانات وحالة العملية ثم أعد المحاولة."),
            ArgumentException or InvalidOperationException or InvalidDataException
                or DuplicateOfficeFileReferenceException or FormatException or IOException =>
                new(StatusCodes.Status400BadRequest,
                    "تعذر تنفيذ العملية. تحقق من البيانات وحالة العملية ثم أعد المحاولة."),
            _ => new(StatusCodes.Status500InternalServerError,
                "حدث خطأ داخلي أثناء معالجة الطلب المحاسبي.")
        };
    }
}
