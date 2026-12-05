using NotaryPro.Web.Hosting;
using Xunit;

namespace NotaryPro.Domain.Tests.Infrastructure;

/// <summary>
/// SEC-01: the server must default to loopback-only; network binding is an
/// explicit opt-in. These tests pin the resolve rules that Program.cs applies.
/// </summary>
public class ListenConfigurationTests
{
    [Fact]
    public void Default_IsLoopbackOnly_OnPort3000()
    {
        Assert.Equal("http://127.0.0.1:3000", ListenConfiguration.ResolveUrl(null, null));
        Assert.Equal("http://127.0.0.1:3000", ListenConfiguration.ResolveUrl(string.Empty, string.Empty));
    }

    [Fact]
    public void PortEnvironmentVariable_IsRespected()
    {
        Assert.Equal("http://127.0.0.1:8080", ListenConfiguration.ResolveUrl("8080", null));
    }

    [Theory]
    [InlineData("0")] // out of range
    [InlineData("65536")] // out of range
    [InlineData("-5")] // out of range
    [InlineData("not-a-number")] // unparsable
    [InlineData("70000")] // out of range
    public void InvalidPort_FallsBackToDefault3000(string portText)
    {
        Assert.Equal(ListenConfiguration.DefaultPort, ListenConfiguration.ResolvePort(portText));
        Assert.Equal("http://127.0.0.1:3000", ListenConfiguration.ResolveUrl(portText, null));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("TRUE")]
    [InlineData("yes")]
    public void NetworkOptIn_BindsAllInterfaces(string flag)
    {
        Assert.True(ListenConfiguration.IsNetworkListenEnabled(flag));
        Assert.Equal("http://0.0.0.0:3000", ListenConfiguration.ResolveUrl(null, flag));
        Assert.Equal("http://0.0.0.0:9000", ListenConfiguration.ResolveUrl("9000", flag));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("no")]
    [InlineData("maybe")] // unknown values never silently open the network
    public void WithoutOptIn_NetworkBindingIsNeverEnabled(string? flag)
    {
        Assert.False(ListenConfiguration.IsNetworkListenEnabled(flag));
        Assert.StartsWith("http://127.0.0.1:", ListenConfiguration.ResolveUrl(null, flag));
    }

    [Fact]
    public void PortBoundaries_AcceptValidRangeOnly()
    {
        Assert.Equal(1, ListenConfiguration.ResolvePort("1"));
        Assert.Equal(65535, ListenConfiguration.ResolvePort("65535"));
    }
}
