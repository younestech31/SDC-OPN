using System.Text.RegularExpressions;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// Keeps the reviewed SEC-02 route inventory synchronized with the actual
/// protected Minimal API mappings in Program.cs. This is a drift guard, not
/// a substitute for authenticated Kestrel tests or an independent security review.
/// </summary>
public sealed class ProtectedRouteInventoryTests
{
    [Fact]
    public void ProtectedApiRouteMappings_MatchTheReviewedInventory()
    {
        var repositoryRoot = FindRepositoryRoot();
        var programPath = Path.Combine(repositoryRoot, "src", "NotaryPro.Web", "Program.cs");
        var inventoryPath = Path.Combine(repositoryRoot, "docs", "SEC-02-ROUTE-INVENTORY.md");

        Assert.True(File.Exists(programPath), $"Program source was not found: {programPath}");
        Assert.True(File.Exists(inventoryPath), $"SEC-02 route inventory was not found: {inventoryPath}");

        var program = File.ReadAllText(programPath);
        var inventory = File.ReadAllText(inventoryPath);

        const string protectedGroupMarker = "var api = app.MapGroup(\"/api\")";
        var groupDeclarations = Regex.Matches(program, Regex.Escape(protectedGroupMarker));
        Assert.Equal(1, groupDeclarations.Count);
        const string endOfProtectedGroupMarker = "// --- Static SPA Hosting";
        var groupStart = program.IndexOf(protectedGroupMarker);
        Assert.True(groupStart >= 0, "The authenticated /api route group marker changed; review the test boundary.");

        var groupEnd = program.IndexOf(endOfProtectedGroupMarker, groupStart);
        Assert.True(groupEnd > groupStart, "The end of the authenticated API mapping section was not found.");

        var protectedMappings = program[groupStart..groupEnd];
        var allProtectedMapCalls = Regex.Matches(protectedMappings, @"\bapi\.Map[A-Za-z]+\s*\(");
        Assert.Contains(".AddEndpointFilter(", protectedMappings);
        Assert.Contains("ValidateSessionTokenAsync", protectedMappings);
        Assert.DoesNotContain("WorkspaceVaultManager", protectedMappings); // Protected handlers must use the per-request session-bound wrapper, never the raw singleton vault.

        var matches = Regex.Matches(
            protectedMappings,
            @"\bapi\.Map(?<method>Get|Post|Delete)\s*\(\s*""(?<path>[^""]+)""");

        Assert.Equal(60, matches.Count);
        Assert.Equal(matches.Count, allProtectedMapCalls.Count); // no unrecognized Map* method inside the protected group
        Assert.Equal(15, matches.Count(match => match.Groups["method"].Value == "Get"));
        Assert.Equal(43, matches.Count(match => match.Groups["method"].Value == "Post"));
        Assert.Equal(2, matches.Count(match => match.Groups["method"].Value == "Delete"));

        // Also inventory the deliberate public/lifecycle API surface. This catches
        // accidental app.Map*("/api/...") endpoints added outside the protected group,
        // including routes accidentally placed after the protected route declarations.
        var publicApiMappings = Regex.Matches(
            program,
            @"\bapp\.Map(?<method>Get|Post|Delete|Put|Patch|Head|Options|Methods)\s*\(\s*""(?<path>/api/[^""]+)""");
        Assert.Equal(7, publicApiMappings.Count);
        Assert.Equal(2, publicApiMappings.Count(match => match.Groups["method"].Value == "Get"));
        Assert.Equal(5, publicApiMappings.Count(match => match.Groups["method"].Value == "Post"));
        foreach (Match match in publicApiMappings)
        {
            Assert.Contains(match.Groups["path"].Value, inventory);
        }

        Assert.Contains("| 60 |", inventory);
        Assert.Contains("15 GET", inventory);
        Assert.Contains("43 POST", inventory);
        Assert.Contains("2 DELETE", inventory);

        foreach (Match match in matches)
        {
            var route = match.Groups["path"].Value;
            // ASP.NET route constraints such as {id:guid} are omitted in the
            // human-reviewed inventory, which records the public path shape.
            var documentedRoute = Regex.Replace(route, @":[^}/]+(?=})", string.Empty);
            Assert.Contains(documentedRoute, inventory);
        }
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ComptaOPN.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("SEC-02 route inventory test could not locate the repository root.");
    }
}
