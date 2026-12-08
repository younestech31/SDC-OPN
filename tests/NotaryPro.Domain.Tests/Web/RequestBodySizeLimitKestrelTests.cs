using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using NotaryPro.Web.Hosting;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// Exercises real Kestrel request-body enforcement on loopback. The content
/// length advertises one byte above the route limit; Kestrel should reject
/// from request framing without requiring a large synthetic upload.
/// </summary>
public sealed class RequestBodySizeLimitKestrelTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RestoreAttachmentAndOrdinaryApi_RejectContentLengthAboveTheirKestrelLimits()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-http-size-limit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Process? server = null;
        Task? stdout = null;
        Task<string>? stderr = null;

        try
        {
            var repositoryRoot = FindRepositoryRoot();
            var configuration = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))!.Name;
            var appDll = Path.Combine(repositoryRoot, "src", "NotaryPro.Web", "bin", configuration, "net10.0", "NotaryPro.Web.dll");
            Assert.True(File.Exists(appDll), "The Web project must be built before its Kestrel integration test.");

            var start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                WorkingDirectory = repositoryRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            start.ArgumentList.Add(appDll);
            start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            start.Environment["Logging__LogLevel__Default"] = "Warning";
            start.Environment["COMPTA_DB_PATH"] = Path.Combine(root, "office.db");
            start.Environment["COMPTA_BACKUP_DIR"] = Path.Combine(root, "backups");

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
            stderr = server.StandardError.ReadToEndAsync();
            var address = await listening.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            Assert.True(IPAddress.TryParse(address.Host, out var ip) && IPAddress.IsLoopback(ip));

            using var handler = new HttpClientHandler { UseProxy = false };
            using var client = new HttpClient(handler)
            {
                BaseAddress = address,
                Timeout = TimeSpan.FromSeconds(30)
            };

            var cases = new[]
            {
                (Path: "/api/backup/restore", Limit: RequestBodySizeLimitMiddleware.RestoreRequestBodyLimitBytes),
                (Path: "/api/attachments", Limit: RequestBodySizeLimitMiddleware.AttachmentRequestBodyLimitBytes),
                (Path: "/api/ledger/entries", Limit: RequestBodySizeLimitMiddleware.DefaultRequestBodyLimitBytes)
            };

            foreach (var testCase in cases)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, testCase.Path);
                using var content = new ByteArrayContent([0x7B]); // A deliberately incomplete JSON object.
                content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                content.Headers.ContentLength = checked(testCase.Limit + 1);
                request.Content = content;
                request.Version = HttpVersion.Version11;
                request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;

                using var response = await client.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    Ct);

                Assert.Equal(
                    HttpStatusCode.RequestEntityTooLarge,
                    response.StatusCode);
            }
        }
        finally
        {
            if (server is not null)
            {
                if (!server.HasExited)
                    server.Kill(entireProcessTree: true);
                await server.WaitForExitAsync(CancellationToken.None);
                if (stdout is not null)
                    await stdout;
                if (stderr is not null)
                    _ = await stderr;
                server.Dispose();
            }

            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ComptaOPN.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Synthetic Kestrel test could not find the repository root.");
    }
}
