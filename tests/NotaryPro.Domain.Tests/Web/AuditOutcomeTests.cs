using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

public sealed class AuditOutcomeTests
{
    [Fact]
    public void HttpResults_AreClassifiedByActualStatus()
    {
        Assert.Equal(new AuditOutcome("Success", 200), AuditOutcome.FromResult(Results.Ok(), 200));
        Assert.Equal(new AuditOutcome("Success", 201), AuditOutcome.FromResult(Results.Created("/api/synthetic", null), 200));
        Assert.Equal(new AuditOutcome("Success", 204), AuditOutcome.FromResult(Results.NoContent(), 200));
        Assert.Equal(new AuditOutcome("Failure", 400), AuditOutcome.FromResult(Results.BadRequest(), 200));
        Assert.Equal(new AuditOutcome("Failure", 404), AuditOutcome.FromResult(Results.NotFound(), 200));
        Assert.Equal(new AuditOutcome("Failure", 503), AuditOutcome.FromResult(Results.StatusCode(503), 200));
        Assert.Equal(new AuditOutcome("Failure", 409), AuditOutcome.FromResult(null, 409));
    }

    [Fact]
    public void Exceptions_UsePublicExceptionMappingAndNeverIncludeExceptionText()
    {
        Assert.Equal(new AuditOutcome("Failure", 401), AuditOutcome.FromException(new SqliteException("SYN-secret", 26)));
        Assert.Equal(new AuditOutcome("Failure", 400), AuditOutcome.FromException(new DbUpdateException("SYN-secret")));
        Assert.Equal(new AuditOutcome("Failure", 404), AuditOutcome.FromException(new KeyNotFoundException("SYN-secret")));
        Assert.Equal(new AuditOutcome("Failure", 500), AuditOutcome.FromException(new Exception("SYN-secret")));
    }
}
