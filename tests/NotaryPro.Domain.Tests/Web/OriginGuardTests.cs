using NotaryPro.Web.Hosting;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// SEC-02: the CSRF Origin rules applied to mutating /api requests must be
/// deterministic and must never trust cross-site or opaque ("null") origins.
/// </summary>
public sealed class OriginGuardTests
{
    [Fact]
    public void MissingOrEmptyOrigin_IsAllowed_SessionStillRequired()
    {
        Assert.Equal(
            OriginVerdict.Allowed,
            OriginGuard.Evaluate(null, "localhost:3000", "localhost", null, false));
        Assert.Equal(
            OriginVerdict.Allowed,
            OriginGuard.Evaluate("   ", "localhost:3000", "localhost", null, false));
    }

    [Fact]
    public void SameAuthorityOrigin_IsAllowed()
    {
        Assert.Equal(
            OriginVerdict.Allowed,
            OriginGuard.Evaluate("http://localhost:3000", "localhost:3000", "localhost", null, false));
        Assert.Equal(
            OriginVerdict.Allowed,
            OriginGuard.Evaluate("http://LOCALHOST:3000", "localhost:3000", "localhost", null, false));
        Assert.Equal(
            OriginVerdict.Allowed,
            OriginGuard.Evaluate("http://127.0.0.1:8080", "127.0.0.1:8080", "127.0.0.1", null, false));
    }

    [Fact]
    public void SameHostDifferentPort_IsAllowed_MatchingHistoricalHostOnlyRule()
    {
        // The guard matches on host (without port) as well as full authority —
        // preserved from the original middleware behavior.
        Assert.Equal(
            OriginVerdict.Allowed,
            OriginGuard.Evaluate("http://127.0.0.1:9999", "127.0.0.1:3000", "127.0.0.1", null, false));
    }

    [Fact]
    public void TrustedForwardedHost_IsAllowed()
    {
        Assert.Equal(
            OriginVerdict.Allowed,
            OriginGuard.Evaluate(
                "https://office.example", "internal:80", "internal", "office.example", false));
        Assert.Equal(
            OriginVerdict.Allowed,
            OriginGuard.Evaluate(
                "https://office.example:8443", "internal:80", "internal", "proxy.internal, office.example:8443", false));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("LOCALHOST")]
    public void LoopbackDevelopmentOrigin_IsAllowedOnlyInDevelopment(string originHost)
    {
        Assert.Equal(
            OriginVerdict.Allowed,
            OriginGuard.Evaluate($"http://{originHost}:5173", "app.internal:80", "app.internal", null, true));
        Assert.Equal(
            OriginVerdict.Rejected,
            OriginGuard.Evaluate($"http://{originHost}:5173", "app.internal:80", "app.internal", null, false));
    }

    [Fact]
    public void CrossSiteOrigin_IsRejected()
    {
        Assert.Equal(
            OriginVerdict.Rejected,
            OriginGuard.Evaluate("https://evil.example", "localhost:3000", "localhost", null, true));
        Assert.Equal(
            OriginVerdict.Rejected,
            OriginGuard.Evaluate("https://evil.example", "localhost:3000", "localhost", null, false));
    }

    [Fact]
    public void OpaqueNullOrigin_IsNeverTrusted_ForMutations()
    {
        // Sandboxed/opaque contexts send Origin: null — rejected outright (SEC-02 hardening).
        Assert.Equal(
            OriginVerdict.Rejected,
            OriginGuard.Evaluate("null", "localhost:3000", "localhost", null, true));
        Assert.Equal(
            OriginVerdict.Rejected,
            OriginGuard.Evaluate("NULL", "localhost:3000", "localhost", null, false));
    }

    [Fact]
    public void MalformedOrigin_IsReportedSeparatelyFromCrossSite()
    {
        Assert.Equal(
            OriginVerdict.Malformed,
            OriginGuard.Evaluate("not-a-uri", "localhost:3000", "localhost", null, false));
        Assert.Equal(
            OriginVerdict.Malformed,
            OriginGuard.Evaluate("javascript:alert(1)", "localhost:3000", "localhost", null, false));
    }
}
