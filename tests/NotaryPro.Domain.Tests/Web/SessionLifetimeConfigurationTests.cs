using NotaryPro.Web.Hosting;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// SEC-02: COMPTA_SESSION_TTL parsing keeps the reviewed 8-hour default and
/// fails startup loudly on invalid or non-positive values instead of silently
/// changing session policy.
/// </summary>
public sealed class SessionLifetimeConfigurationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingConfiguration_FallsBackToTheReviewedEightHourDefault(string? configured)
    {
        Assert.Equal(TimeSpan.FromHours(8), SessionLifetimeConfiguration.Resolve(configured));
        Assert.Equal(TimeSpan.FromHours(8), SessionLifetimeConfiguration.Default);
    }

    [Theory]
    [InlineData("00:04:00", 4)]
    [InlineData("00:15:00", 15)]
    [InlineData("00:08:00", 8)]
    public void PositiveTimeSpans_AreParsed(string configured, int expectedMinutes)
    {
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), SessionLifetimeConfiguration.Resolve(configured));
    }

    [Fact]
    public void DayGranularityTimeSpan_IsParsed()
    {
        Assert.Equal(TimeSpan.FromDays(2), SessionLifetimeConfiguration.Resolve("2.00:00:00"));
    }

    [Theory]
    [InlineData("not-a-timespan")]
    [InlineData("8 hours")]
    [InlineData("tomorrow")]
    public void InvalidValues_FailFastNamingTheEnvironmentVariable(string configured)
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => SessionLifetimeConfiguration.Resolve(configured));
        Assert.Contains(SessionLifetimeConfiguration.VariableName, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("-00:01:00")]
    public void NonPositiveValues_FailFastInsteadOfBreakingSessions(string configured)
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => SessionLifetimeConfiguration.Resolve(configured));
        Assert.Contains(SessionLifetimeConfiguration.VariableName, error.Message, StringComparison.Ordinal);
    }
}
