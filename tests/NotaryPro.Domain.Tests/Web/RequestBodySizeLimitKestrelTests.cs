using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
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

            // Unlike the Content-Length checks above, this sends a real body using
            // HTTP/1.1 chunked framing. The JSON is valid and is streamed in small
            // pieces; it exceeds the attachment route's 36 MiB limit by one byte.
            // A valid synthetic session ensures the response tests the body limit,
            // not the authentication filter.
            using var httpClient = new HttpClient
            {
                BaseAddress = address,
                Timeout = TimeSpan.FromSeconds(60)
            };
            const string syntheticPassphrase = "SYN-chunked-kestrel-passphrase-2026";
            using var initResponse = await httpClient.PostAsJsonAsync(
                "/api/auth/init",
                new { passphrase = syntheticPassphrase },
                Ct);
            Assert.Equal(HttpStatusCode.OK, initResponse.StatusCode);
            using var authJson = JsonDocument.Parse(await initResponse.Content.ReadAsStringAsync(Ct));
            var token = authJson.RootElement.GetProperty("token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(token));
            Assert.NotNull(token);

            using var chunkedContent = new OversizedChunkedAttachmentContent(
                RequestBodySizeLimitMiddleware.AttachmentRequestBodyLimitBytes + 1,
                Ct);
            Assert.Null(chunkedContent.Headers.ContentLength);
            chunkedContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");

            using var chunkedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/attachments")
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                Content = chunkedContent
            };
            chunkedRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            chunkedRequest.Headers.TransferEncodingChunked = true;
            chunkedRequest.Headers.ConnectionClose = true;
            Assert.True(chunkedRequest.Headers.TransferEncodingChunked);

            using var chunkedResponse = await httpClient.SendAsync(
                chunkedRequest,
                HttpCompletionOption.ResponseHeadersRead,
                Ct);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, chunkedResponse.StatusCode);

            // Restore has a separate 90 MiB wire limit for a decoded 64 MiB
            // backup plus JSON/Base64 overhead. Use a raw HTTP/1.1 chunked
            // stream and read the response concurrently: Kestrel can close the
            // upload socket as soon as the limit is exceeded, before HttpClient
            // finishes serializing the oversized body (notably on Windows).
            var restoreStatus = await SendOversizedChunkedRestoreAndReadStatusAsync(
                address,
                RequestBodySizeLimitMiddleware.RestoreRequestBodyLimitBytes + 1,
                Ct);
            Assert.Contains(" 413 ", restoreStatus, StringComparison.Ordinal);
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

    private sealed class OversizedChunkedAttachmentContent(
        long totalBodyBytes,
        CancellationToken cancellationToken) : HttpContent
    {
        private static readonly byte[] Prefix = Encoding.ASCII.GetBytes(
            "{\"linkedType\":\"file\",\"linkedId\":\"SYN-CHUNKED\","
            + "\"fileName\":\"oversized.pdf\",\"contentType\":\"application/pdf\","
            + "\"contentBase64\":\"");

        private static readonly byte[] Suffix = Encoding.ASCII.GetBytes("\"}");

        protected override async Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context)
        {
            var remaining = totalBodyBytes - Prefix.Length - Suffix.Length;
            if (remaining < 0)
                throw new InvalidOperationException("The synthetic request body size is smaller than its JSON envelope.");

            await stream.WriteAsync(Prefix.AsMemory(), cancellationToken);

            var buffer = new byte[64 * 1024];
            Array.Fill(buffer, (byte)'A');
            while (remaining > 0)
            {
                var count = (int)Math.Min(buffer.Length, remaining);
                await stream.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                remaining -= count;
            }

            await stream.WriteAsync(Suffix.AsMemory(), cancellationToken);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static async Task<string> SendOversizedChunkedRestoreAndReadStatusAsync(
        Uri address,
        long totalBodyBytes,
        CancellationToken cancellationToken)
    {
        var prefix = Encoding.ASCII.GetBytes(
            "{\"passphrase\":\"SYN-restore-chunked-passphrase-2026\",\"fileBase64\":\"");
        var suffix = Encoding.ASCII.GetBytes("\"}");
        var remaining = totalBodyBytes - prefix.Length - suffix.Length;
        if (remaining < 0)
            throw new InvalidOperationException("The synthetic restore body is smaller than its JSON envelope.");

        using var client = new TcpClient();
        await client.ConnectAsync(address.Host, address.Port, cancellationToken);
        await using var stream = client.GetStream();

        var requestHeaders = Encoding.ASCII.GetBytes(
            $"POST /api/backup/restore HTTP/1.1\\r\\n"
            + $"Host: {address.Host}:{address.Port}\\r\\n"
            + "Content-Type: application/json\\r\\n"
            + "Transfer-Encoding: chunked\\r\\n"
            + "Connection: close\\r\\n\\r\\n");
        await stream.WriteAsync(requestHeaders.AsMemory(), cancellationToken);
        await stream.FlushAsync(cancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var responseTask = ReadHttpStatusAndHeadersAsync(stream, timeout.Token);

        try
        {
            await WriteChunkAsync(stream, prefix, timeout.Token);

            var buffer = new byte[64 * 1024];
            Array.Fill(buffer, (byte)'A');
            while (remaining > 0)
            {
                var count = (int)Math.Min(buffer.Length, remaining);
                await WriteChunkAsync(stream, buffer.AsMemory(0, count), timeout.Token);
                remaining -= count;
            }

            await WriteChunkAsync(stream, suffix, timeout.Token);
            await stream.WriteAsync("0\\r\\n\\r\\n"u8.ToArray(), timeout.Token);
            await stream.FlushAsync(timeout.Token);
        }
        catch (IOException)
        {
            // Kestrel may reset the upload side immediately after emitting 413.
            // The concurrently running reader below determines whether the
            // required HTTP rejection response actually arrived.
        }
        catch (SocketException)
        {
            // Some Windows socket stacks surface the early close directly.
        }

        return await responseTask.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
    }

    private static async Task WriteChunkAsync(
        Stream stream,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken)
    {
        var header = Encoding.ASCII.GetBytes($"{content.Length:X}\\r\\n");
        await stream.WriteAsync(header.AsMemory(), cancellationToken);
        await stream.WriteAsync(content, cancellationToken);
        await stream.WriteAsync("\\r\\n"u8.ToArray(), cancellationToken);
    }

    private static async Task<string> ReadHttpStatusAndHeadersAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var statusLine = await reader.ReadLineAsync(cancellationToken)
            ?? throw new IOException("Kestrel closed the chunked restore request without an HTTP status line.");

        while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 })
        {
            // Consume response headers while retaining the first status line.
        }

        return statusLine;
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
