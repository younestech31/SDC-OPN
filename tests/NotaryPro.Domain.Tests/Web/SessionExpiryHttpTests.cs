using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using NotaryPro.Web.Hosting;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// SEC-02 / YOU-104: expired sessions over real Kestrel. A server started
/// with a short COMPTA_SESSION_TTL proves the endpoint filter rejects a
/// server-issued token once its idle window passes, that auth/status reports
/// the expired session, and that a passphrase unlock replaces it.
/// </summary>
public sealed class SessionExpiryHttpTests
{
    private const string Passphrase = "SYN-expiry-http-passphrase-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ServerIssuedToken_IsRejectedAfterItsIdleWindow_AndUnlockIssuesAFreshOne()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-expiry-http-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Process? server = null;
        Task? stdout = null;
        Task<string>? stderr = null;
        try
        {
            var repo = FindRepositoryRoot();
            var configuration = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))!.Name;
            var appDll = Path.Combine(repo, "src", "NotaryPro.Web", "bin", configuration, "net10.0", "NotaryPro.Web.dll");
            Assert.True(File.Exists(appDll), "The Web project must be built before its HTTP integration test.");
            var start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                WorkingDirectory = repo,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add(appDll);
            start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            start.Environment["Logging__LogLevel__Default"] = "Information";
            start.Environment["COMPTA_DB_PATH"] = Path.Combine(root, "office.db");
            start.Environment["COMPTA_BACKUP_DIR"] = Path.Combine(root, "backups");
            // A ten-second idle window makes expiry observable without waiting
            // for the production 8-hour default; it must absorb the init
            // response's own snapshot work (expiry starts at token issue, but
            // the response is built afterwards) on slower CI runners. Every
            // request slides the window.
            start.Environment[SessionLifetimeConfiguration.VariableName] = "00:00:10";
            server = Process.Start(start) ?? throw new InvalidOperationException("Synthetic HTTP server did not start.");
            var listening = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            stdout = Task.Run(async () =>
            {
                while (await server.StandardOutput.ReadLineAsync() is { } line)
                {
                    const string marker = "Now listening on: ";
                    var index = line.IndexOf(marker, StringComparison.Ordinal);
                    if (index >= 0 && Uri.TryCreate(line[(index + marker.Length)..].Trim(), UriKind.Absolute, out var address))
                        listening.TrySetResult(address);
                }
            });
            stderr = server.StandardError.ReadToEndAsync(); // drain; never log input or process output
            var address = await listening.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            Assert.True(IPAddress.TryParse(address.Host, out var ip) && IPAddress.IsLoopback(ip));
            using var handler = new HttpClientHandler { UseProxy = false };
            using var client = new HttpClient(handler) { BaseAddress = address, Timeout = TimeSpan.FromSeconds(60) };

            using var init = await client.PostAsJsonAsync("/api/auth/init", new { passphrase = Passphrase }, Ct);
            Assert.Equal(HttpStatusCode.OK, init.StatusCode);
            using var initialized = JsonDocument.Parse(await init.Content.ReadAsStringAsync(Ct));
            var token = initialized.RootElement.GetProperty("token").GetString()!;

            using var freshStatus = await client.GetAsync("/api/auth/status", Ct);
            Assert.Equal(HttpStatusCode.OK, freshStatus.StatusCode);
            using var freshStatusJson = JsonDocument.Parse(await freshStatus.Content.ReadAsStringAsync(Ct));
            Assert.True(freshStatusJson.RootElement.GetProperty("isUnlocked").GetBoolean());

            // Fresh requests pass the filter on both verbs (each slides the window).
            using var freshWorkspace = await SendAsync(client, HttpMethod.Get, "/api/workspace", token);
            Assert.Equal(HttpStatusCode.OK, freshWorkspace.StatusCode);
            var profile = new { officeName = "SYN-EXPIRY", notaryName = "SYN-EXPIRY", address = "SYN", wilaya = "SYN", taxId = "SYN" };
            using var freshProfile = await SendAsync(client, HttpMethod.Post, "/api/settings/office-profile", token, profile);
            Assert.Equal(HttpStatusCode.OK, freshProfile.StatusCode);

            // Idle past the renewed ten-second window: the very same
            // server-issued token now stops at the endpoint filter.
            await Task.Delay(TimeSpan.FromSeconds(14), Ct);
            using var expiredWorkspace = await SendAsync(client, HttpMethod.Get, "/api/workspace", token);
            Assert.Equal(HttpStatusCode.Unauthorized, expiredWorkspace.StatusCode);
            using var expiredProfile = await SendAsync(client, HttpMethod.Post, "/api/settings/office-profile", token, profile);
            Assert.Equal(HttpStatusCode.Unauthorized, expiredProfile.StatusCode);

            using var expiredStatus = await client.GetAsync("/api/auth/status", Ct);
            Assert.Equal(HttpStatusCode.OK, expiredStatus.StatusCode);
            using var expiredStatusJson = JsonDocument.Parse(await expiredStatus.Content.ReadAsStringAsync(Ct));
            Assert.True(expiredStatusJson.RootElement.GetProperty("databaseExists").GetBoolean());
            Assert.False(expiredStatusJson.RootElement.GetProperty("isUnlocked").GetBoolean());

            // The rejection is indistinguishable from missing/forged tokens.
            using var missing = await client.GetAsync("/api/workspace", Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
            using var forged = await SendAsync(client, HttpMethod.Get, "/api/workspace", new string('f', 64));
            Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);

            // A passphrase unlock replaces the session: fresh token passes,
            // the expired one never revives.
            using var unlock = await client.PostAsJsonAsync("/api/auth/unlock", new { passphrase = Passphrase }, Ct);
            Assert.Equal(HttpStatusCode.OK, unlock.StatusCode);
            using var unlocked = JsonDocument.Parse(await unlock.Content.ReadAsStringAsync(Ct));
            var freshToken = unlocked.RootElement.GetProperty("token").GetString()!;
            Assert.NotEqual(token, freshToken);

            using var relockedWorkspace = await SendAsync(client, HttpMethod.Get, "/api/workspace", freshToken);
            Assert.Equal(HttpStatusCode.OK, relockedWorkspace.StatusCode);
            using var staleWorkspace = await SendAsync(client, HttpMethod.Get, "/api/workspace", token);
            Assert.Equal(HttpStatusCode.Unauthorized, staleWorkspace.StatusCode);
        }
        finally
        {
            if (server is not null)
            {
                if (!server.HasExited) server.Kill(entireProcessTree: true);
                await server.WaitForExitAsync(CancellationToken.None);
                if (stdout is not null) await stdout;
                if (stderr is not null) _ = await stderr;
                server.Dispose();
            }
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request, Ct);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ComptaOPN.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Synthetic test could not find the repository root.");
    }
}
