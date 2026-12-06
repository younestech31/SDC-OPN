using NotaryPro.Web.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace NotaryPro.Domain.Tests.Web;

public sealed class OriginGuardTests
{
    [Fact]
    public void MissingOrigin_IsAllowed_ButAuthenticationStillApplies()
    {
        Assert.Equal(OriginVerdict.Allowed, OriginGuard.Evaluate(null, "http", "localhost:3000"));
        Assert.Equal(OriginVerdict.Allowed, OriginGuard.Evaluate("  ", "http", "localhost:3000"));
    }

    [Theory]
    [InlineData("http://localhost:3000", "http", "localhost:3000")]
    [InlineData("http://LOCALHOST:3000", "http", "localhost:3000")]
    [InlineData("http://127.0.0.1:8080", "http", "127.0.0.1:8080")]
    [InlineData("https://office.example", "https", "office.example:443")]
    [InlineData("http://[::1]:3000", "http", "[::1]:3000")]
    public void MatchingSchemeHostAndPort_AreAllowed(string origin, string scheme, string host)
    {
        Assert.Equal(OriginVerdict.Allowed, OriginGuard.Evaluate(origin, scheme, host));
    }

    [Theory]
    [InlineData("http://127.0.0.1:9999", "http", "127.0.0.1:3000")]
    [InlineData("https://localhost:3000", "http", "localhost:3000")]
    [InlineData("http://localhost:3000", "https", "localhost:3000")]
    [InlineData("http://localhost:5173", "http", "127.0.0.1:3000")]
    [InlineData("https://evil.example", "https", "office.example")]
    [InlineData("null", "http", "localhost:3000")]
    public void DifferentOrigin_IsRejected(string origin, string scheme, string host)
    {
        Assert.Equal(OriginVerdict.Rejected, OriginGuard.Evaluate(origin, scheme, host));
    }

    [Theory]
    [InlineData("not-a-uri")]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://user:password@localhost:3000")]
    [InlineData("http://localhost:3000/path")]
    [InlineData("http://localhost:3000?query=1")]
    [InlineData("http://localhost:3000#fragment")]
    [InlineData("http://localhost:3000 https://evil.example")]
    public void MalformedOrigin_IsRejected(string origin)
    {
        Assert.Equal(OriginVerdict.Malformed, OriginGuard.Evaluate(origin, "http", "localhost:3000"));
    }

    [Fact]
    public void InvalidRequestAuthority_IsNotTrusted()
    {
        Assert.Equal(OriginVerdict.Rejected, OriginGuard.Evaluate("http://localhost", "http", "localhost/path"));
    }
}

public sealed class OriginGuardMiddlewareTests
{
    [Fact]
    public async Task ForgedForwardedHost_CannotAuthorizeCrossOriginMutation()
    {
        var context = NewContext("POST", "/api/auth/unlock");
        context.Request.Headers.Origin = "https://evil.example";
        context.Request.Headers["X-Forwarded-Host"] = "evil.example";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        var called = false;
        var middleware = new OriginGuardMiddleware(_ => { called = true; return Task.CompletedTask; });

        await middleware.InvokeAsync(context);

        Assert.False(called);
        Assert.Equal(403, context.Response.StatusCode);
    }

    [Fact]
    public async Task SameOriginMutation_AndReadOnlyRequest_ReachNextMiddleware()
    {
        var called = 0;
        var middleware = new OriginGuardMiddleware(_ => { called++; return Task.CompletedTask; });
        var same = NewContext("POST", "/api/auth/unlock");
        same.Request.Headers.Origin = "http://localhost:3000";
        await middleware.InvokeAsync(same);
        var read = NewContext("GET", "/api/health");
        read.Request.Headers.Origin = "https://evil.example";
        await middleware.InvokeAsync(read);
        Assert.Equal(2, called);
    }

    private static Microsoft.AspNetCore.Http.DefaultHttpContext NewContext(string method, string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("localhost", 3000);
        context.Response.Body = new MemoryStream();
        context.RequestServices = new ServiceCollection().AddOptions().BuildServiceProvider();
        return context;
    }
}
