using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NotaryPro.Application.Exceptions;
using NotaryPro.Web.Hosting;

namespace NotaryPro.Domain.Tests.Web;

public sealed class ApiExceptionMiddlewareTests
{
    private const string Sensitive = @"SYN-SECRET C:\office\private.db Data Source=secret; Password=secret";

    public static IEnumerable<object[]> Failures()
    {
        yield return [new UnauthorizedAccessException(Sensitive), StatusCodes.Status401Unauthorized];
        yield return [new KeyNotFoundException(Sensitive), StatusCodes.Status404NotFound];
        yield return [new OfficeFileNotFoundException(Guid.NewGuid()), StatusCodes.Status404NotFound];
        yield return [new SqliteException(Sensitive, 26), StatusCodes.Status401Unauthorized];
        yield return [new SqliteException(Sensitive, 19), StatusCodes.Status400BadRequest];
        yield return [new DbUpdateException(Sensitive, new Exception(Sensitive)), StatusCodes.Status400BadRequest];
        yield return [new ArgumentException(Sensitive), StatusCodes.Status400BadRequest];
        yield return [new InvalidOperationException(Sensitive), StatusCodes.Status400BadRequest];
        yield return [new InvalidDataException(Sensitive), StatusCodes.Status400BadRequest];
        yield return [new DuplicateOfficeFileReferenceException(Sensitive), StatusCodes.Status400BadRequest];
        yield return [new FormatException(Sensitive), StatusCodes.Status400BadRequest];
        yield return [new IOException(Sensitive), StatusCodes.Status400BadRequest];
        yield return [new Exception(Sensitive, new Exception(Sensitive)), StatusCodes.Status500InternalServerError];
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task ApiFailure_ReturnsFixedMessageWithoutSensitiveDetails(Exception failure, int expectedStatus)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/synthetic";
        context.Response.Body = new MemoryStream();
        context.RequestServices = new ServiceCollection().AddOptions().BuildServiceProvider();
        var middleware = new ApiExceptionMiddleware(_ => throw failure, NullLogger<ApiExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.Equal(expectedStatus, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        var message = json.RootElement.GetProperty("error").GetString();
        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.DoesNotContain("SYN-SECRET", message!, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\office", message!, StringComparison.Ordinal);
        Assert.DoesNotContain("Data Source", message!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Password", message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task NonApiFailure_IsNotIntercepted()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/assets/test";
        var middleware = new ApiExceptionMiddleware(_ => throw new IOException(Sensitive), NullLogger<ApiExceptionMiddleware>.Instance);
        await Assert.ThrowsAsync<IOException>(() => middleware.InvokeAsync(context));
    }

    [Fact]
    public async Task ApiFailure_WhenResponseFeatureReportsStarted_IsRethrownWithoutReplacingTheResponse()
    {
        var body = new MemoryStream();
        var responseFeature = new StartedResponseFeature(body);
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(responseFeature);
        context.Request.Path = "/api/stream";
        context.Response.Body = body;
        context.RequestServices = new ServiceCollection().AddOptions().BuildServiceProvider();

        var middleware = new ApiExceptionMiddleware(
            async httpContext =>
            {
                httpContext.Response.StatusCode = StatusCodes.Status202Accepted;
                await httpContext.Response.WriteAsync(
                    "partial-response", TestContext.Current.CancellationToken);
                responseFeature.MarkStarted();
                throw new InvalidOperationException(Sensitive);
            },
            NullLogger<ApiExceptionMiddleware>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.InvokeAsync(context));

        Assert.True(context.Response.HasStarted);
        Assert.Equal(StatusCodes.Status202Accepted, context.Response.StatusCode);
        body.Position = 0;
        using var reader = new StreamReader(body);
        var responseBody = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Equal("partial-response", responseBody);
        Assert.DoesNotContain("SYN-SECRET", responseBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Data Source", responseBody, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class StartedResponseFeature(Stream body) : IHttpResponseFeature
    {
        private bool _hasStarted;

        public int StatusCode { get; set; } = StatusCodes.Status200OK;
        public string? ReasonPhrase { get; set; }
        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
        public Stream Body { get; set; } = body;
        public bool HasStarted => _hasStarted;

        public void MarkStarted() => _hasStarted = true;

        public void OnStarting(Func<object, Task> callback, object state) { }

        public void OnCompleted(Func<object, Task> callback, object state) { }
    }

    [Fact]
    public async Task ClientDisconnect_DoesNotWriteAnError()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var context = new DefaultHttpContext { RequestAborted = cancellation.Token };
        context.Request.Path = "/api/synthetic";
        context.Response.Body = new MemoryStream();
        context.RequestServices = new ServiceCollection().AddOptions().BuildServiceProvider();
        var middleware = new ApiExceptionMiddleware(_ => throw new OperationCanceledException(), NullLogger<ApiExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.Equal(0, context.Response.Body.Length);
    }
}
