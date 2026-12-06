using Microsoft.AspNetCore.Http;
using NotaryPro.Web.Hosting;

namespace NotaryPro.Web.Services;

/// <summary>Classifies API results without storing response bodies or exception messages.</summary>
public readonly record struct AuditOutcome(string Outcome, int HttpStatus)
{
    public static AuditOutcome FromResult(object? result, int responseStatusCode)
    {
        var status = (result as IStatusCodeHttpResult)?.StatusCode ?? responseStatusCode;
        return new(status >= 400 ? "Failure" : "Success", status);
    }

    public static AuditOutcome FromException(Exception exception)
    {
        var status = ApiExceptionMapper.Map(exception).StatusCode;
        return new("Failure", status);
    }
}
