using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NotaryPro.Web.Hosting;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// Exercises real Kestrel request-body enforcement on loopback. Content-Length
/// values below and above route-specific limits validate the override and early
/// rejection behavior without requiring a large synthetic upload.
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
            start.Environment["Logging__LogLevel__Default"] = "Information";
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

            var cases = new[]
            {
                // A request above the ordinary 40 MiB limit but below the
                // restore-specific 90 MiB limit must receive 100 Continue.
                (Path: "/api/backup/restore", Length: RequestBodySizeLimitMiddleware.RestoreRequestBodyLimitBytes - 1,
                    ExpectedStatus: " 100 "),
                (Path: "/api/backup/restore", Length: RequestBodySizeLimitMiddleware.RestoreRequestBodyLimitBytes + 1,
                    ExpectedStatus: " 413 "),
                (Path: "/api/attachments", Length: RequestBodySizeLimitMiddleware.AttachmentRequestBodyLimitBytes + 1,
                    ExpectedStatus: " 413 "),
                (Path: "/api/ledger/entries", Length: RequestBodySizeLimitMiddleware.DefaultRequestBodyLimitBytes + 1,
                    ExpectedStatus: " 413 ")
            };

            foreach (var testCase in cases)
            {
                using var socket = new TcpClient();
                await socket.ConnectAsync(address.Host, address.Port, Ct);
                await using var stream = socket.GetStream();
                var request = $"POST {testCase.Path} HTTP/1.1\r\n"
                    + $"Host: {address.Host}:{address.Port}\r\n"
                    + "Content-Type: application/json\r\n"
                    + $"Content-Length: {testCase.Length}\r\n"
                    + "Expect: 100-continue\r\n"
                    + "Connection: close\r\n\r\n";
                var bytes = Encoding.ASCII.GetBytes(request);
                await stream.WriteAsync(bytes, Ct);
                await stream.FlushAsync(Ct);

                // Kestrel validates Content-Length when the endpoint begins
                // reading the body. A 100 response proves the restore-specific
                // limit is larger than the application-wide default; oversized
                // requests must receive 413 without sending body bytes.
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                var statusLine = await reader.ReadLineAsync(timeout.Token);
                Assert.NotNull(statusLine);
                Assert.Contains(testCase.ExpectedStatus, statusLine, StringComparison.Ordinal);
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
