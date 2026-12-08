using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using NotaryPro.Web.Hosting;

namespace NotaryPro.Domain.Tests.Web;

public sealed class RequestBodySizeLimitMiddlewareTests
{
    [Theory]
    [InlineData("POST", "/api/backup/restore", 90L * 1024 * 1024)]
    [InlineData("POST", "/api/attachments", 36L * 1024 * 1024)]
    public async Task LargeUploadRoutes_ReceiveOnlyTheirExplicitBoundedLimit(
        string method,
        string path,
        long expectedLimit)
    {
        var context = NewContext(method, path);
        var feature = new MutableRequestBodySizeFeature
        {
            MaxRequestBodySize = RequestBodySizeLimitMiddleware.DefaultRequestBodyLimitBytes
        };
        context.Features.Set<IHttpMaxRequestBodySizeFeature>(feature);
        var nextCalled = false;
        var middleware = new RequestBodySizeLimitMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        Assert.Equal(expectedLimit, feature.MaxRequestBodySize);
        Assert.True(nextCalled);
    }

    [Theory]
    [InlineData("GET", "/api/backup/restore")]
    [InlineData("POST", "/api/backup/export")]
    [InlineData("POST", "/api/ledger/entries")]
    [InlineData("POST", "/api/attachments/123/content")]
    [InlineData("POST", "/api/backup/restore/")]
    public async Task OtherRoutes_KeepTheApplicationWideLimit(string method, string path)
    {
        var context = NewContext(method, path);
        var feature = new MutableRequestBodySizeFeature
        {
            MaxRequestBodySize = RequestBodySizeLimitMiddleware.DefaultRequestBodyLimitBytes
        };
        context.Features.Set<IHttpMaxRequestBodySizeFeature>(feature);
        var middleware = new RequestBodySizeLimitMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        Assert.Equal(RequestBodySizeLimitMiddleware.DefaultRequestBodyLimitBytes, feature.MaxRequestBodySize);
    }

    [Fact]
    public async Task ReadOnlyRequestBodyFeature_IsNotChanged()
    {
        var context = NewContext("POST", "/api/backup/restore");
        var feature = new MutableRequestBodySizeFeature
        {
            MaxRequestBodySize = RequestBodySizeLimitMiddleware.DefaultRequestBodyLimitBytes,
            IsReadOnly = true
        };
        context.Features.Set<IHttpMaxRequestBodySizeFeature>(feature);
        var middleware = new RequestBodySizeLimitMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        Assert.Equal(RequestBodySizeLimitMiddleware.DefaultRequestBodyLimitBytes, feature.MaxRequestBodySize);
    }

    [Fact]
    public void RestoreLimit_CoversBase64ExpansionOfTheMaximumDecodedBackup()
    {
        const long maxDecodedBackupBytes = 64L * 1024 * 1024;
        var base64Length = 4L * ((maxDecodedBackupBytes + 2L) / 3L);

        Assert.True(base64Length < RequestBodySizeLimitMiddleware.RestoreRequestBodyLimitBytes);
        Assert.True(
            RequestBodySizeLimitMiddleware.RestoreRequestBodyLimitBytes - base64Length
            >= 4L * 1024 * 1024,
            "The restore body limit must leave bounded room for JSON fields around the Base64 payload.");
    }

    [Fact]
    public void AttachmentLimit_CoversBase64ExpansionOfTheMaximumDecodedAttachment()
    {
        const long maxDecodedAttachmentBytes = 25L * 1024 * 1024;
        var base64Length = 4L * ((maxDecodedAttachmentBytes + 2L) / 3L);

        Assert.True(base64Length < RequestBodySizeLimitMiddleware.AttachmentRequestBodyLimitBytes);
        Assert.True(
            RequestBodySizeLimitMiddleware.AttachmentRequestBodyLimitBytes - base64Length
            >= 1024 * 1024,
            "The attachment body limit must leave room for JSON fields around the Base64 payload.");
    }

    private static DefaultHttpContext NewContext(string method, string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        return context;
    }

    private sealed class MutableRequestBodySizeFeature : IHttpMaxRequestBodySizeFeature
    {
        public long? MaxRequestBodySize { get; set; }
        public bool IsReadOnly { get; set; }
    }
}
