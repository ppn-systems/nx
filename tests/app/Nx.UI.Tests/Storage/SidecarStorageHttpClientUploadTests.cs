// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Services.Storage;
using Xunit;

namespace Nx.UI.Tests.Storage;

public sealed class SidecarStorageHttpClientUploadTests
{
    [Fact]
    public async Task Upload_UsesContentTypeReturnedBySidecar()
    {
        string? putContentType = await UploadAsync("Text/Plain; charset=utf-8", "text/plain").ConfigureAwait(true);

        Assert.Equal("text/plain", putContentType);
    }

    [Fact]
    public async Task Upload_FallsBackToPickedTypeWhenSidecarOmitsIt()
    {
        string? putContentType = await UploadAsync("image/png", null).ConfigureAwait(true);

        Assert.Equal("image/png", putContentType);
    }

    private static async Task<string?> UploadAsync(string pickedType, string? sidecarType)
    {
        string scope = Guid.NewGuid().ToString("N")[..16];
        using RecordingHandler handler = new(sidecarType);
        using HttpClient http = new(handler);
        using SidecarStorageHttpClient client = new(scope, http);
        Guid id = Guid.CreateVersion7();
        try
        {
            bool ok = await client.UploadAsync("https://sidecar.invalid", "ticket", id, pickedType, [1, 2, 3]).ConfigureAwait(true);
            Assert.True(ok);
            return handler.PutContentType;
        }
        finally
        {
            string dir = Path.GetDirectoryName(client.Cache.GetPath(id))!;
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    private sealed class RecordingHandler(string? sidecarType) : HttpMessageHandler
    {
        public string? PutContentType { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                string body = sidecarType is null
                    ? "{\"url\":\"https://files.invalid/obj\",\"method\":\"PUT\",\"expiresAtUnixMs\":1}"
                    : $"{{\"url\":\"https://files.invalid/obj\",\"method\":\"PUT\",\"expiresAtUnixMs\":1,\"contentType\":\"{sidecarType}\"}}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                });
            }

            this.PutContentType = request.Content?.Headers.ContentType?.MediaType;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
