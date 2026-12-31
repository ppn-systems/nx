// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Nx.Connector.Messenger.Graph;
using Xunit;

namespace Nx.Connector.Messenger.Tests.Graph;

public sealed class MessengerGraphClientAttachmentTests : IDisposable
{
    private static readonly byte[] s_png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private readonly FakeGraphHandler _handler = new();
    private readonly ListLogger _log = new();
    private readonly HttpClient _http;
    private readonly MessengerGraphClient _client;

    public MessengerGraphClientAttachmentTests()
    {
        _http = TestData.Http(_handler);
        _client = new MessengerGraphClient(_http, "v21.0", _log);
    }

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
    }

    [Fact]
    public async Task SendAttachment_PostsMultipartToPageMessagesWithBearerHeaderOnly()
    {
        _handler.EnqueueSuccess();

        GraphSendResult result = await this.SendAsync("shot.png", "image/png").ConfigureAwait(true);

        Assert.True(result.Delivered);
        RecordedRequest request = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/v21.0/123/messages", request.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer SECRET-TOKEN-VALUE", request.Authorization);
        Assert.Equal(string.Empty, request.RequestUri.Query);
        Assert.DoesNotContain(TestData.Token, request.RequestUri.AbsoluteUri, StringComparison.Ordinal);
        Assert.DoesNotContain(TestData.Token, request.Body, StringComparison.Ordinal);
        Assert.StartsWith("--", request.Body, StringComparison.Ordinal);
        Assert.Contains("Content-Disposition: form-data", request.Body, StringComparison.Ordinal);
        Assert.Contains("name=recipient", request.Body, StringComparison.Ordinal);
        Assert.Contains("name=messaging_type", request.Body, StringComparison.Ordinal);
        Assert.Contains("RESPONSE", request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAttachment_MessagePartIsReusableFalseWithJobMetadata()
    {
        _handler.EnqueueSuccess();
        Guid jobId = Guid.CreateVersion7();

        _ = await _client.SendAttachmentAsync("123", TestData.Token, TestData.Psid, true, s_png, "shot.png", "image/png", jobId, default).ConfigureAwait(true);

        string body = Assert.Single(_handler.Requests).Body;
        string expected = "{\"attachment\":{\"type\":\"image\",\"payload\":{\"is_reusable\":false}},\"metadata\":\"nx:" + jobId.ToString("D") + "\"}";
        Assert.Contains(expected, body, StringComparison.Ordinal);
        Assert.Contains("{\"id\":\"" + TestData.Psid + "\"}", body, StringComparison.Ordinal);

        _handler.EnqueueSuccess();
        _ = await _client.SendAttachmentAsync("123", TestData.Token, TestData.Psid, false, s_png, "doc.pdf", "application/pdf", jobId, default).ConfigureAwait(true);
        Assert.Contains("\"type\":\"file\"", _handler.Requests[1].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAttachment_FilePartCarriesSanitisedAsciiFileNameAndSniffedContentType()
    {
        _handler.EnqueueSuccess();

        _ = await this.SendAsync("B_ng_gi_.png", "image/png").ConfigureAwait(true);

        string body = Assert.Single(_handler.Requests).Body;
        Assert.Contains("name=filedata; filename=B_ng_gi_.png", body, StringComparison.Ordinal);
        Assert.Contains("Content-Type: image/png", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAttachment_2xxWithoutMessageId_ReportsNotDelivered()
    {
        _handler.Enqueue(HttpStatusCode.OK, "{}");

        GraphSendResult result = await this.SendAsync("a.png", "image/png").ConfigureAwait(true);

        Assert.False(result.Delivered);
        Assert.Equal(200, result.HttpStatus);
        Assert.Equal(0, result.ErrorCode);
    }

    [Fact]
    public async Task SendAttachment_ErrorBody_MapsCodeAndSubcode()
    {
        _handler.EnqueueError(HttpStatusCode.BadRequest, 100, 2018047);

        GraphSendResult result = await this.SendAsync("a.png", "image/png").ConfigureAwait(true);

        Assert.False(result.Delivered);
        Assert.Equal(400, result.HttpStatus);
        Assert.Equal(100, result.ErrorCode);
        Assert.Equal(2018047, result.ErrorSubcode);
        Assert.DoesNotContain(_log.Lines, static l => l.Contains(TestData.Token, StringComparison.Ordinal) || l.Contains("a.png", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SendAttachment_NonDigitPageId_Throws() =>
        _ = await Assert.ThrowsAsync<ArgumentException>(() => _client.SendAttachmentAsync("12/3", TestData.Token, TestData.Psid, true, s_png, "a.png", "image/png", Guid.CreateVersion7(), default)).ConfigureAwait(true);

    private Task<GraphSendResult> SendAsync(string fileName, string contentType)
        => _client.SendAttachmentAsync("123", TestData.Token, TestData.Psid, true, s_png, fileName, contentType, Guid.CreateVersion7(), default);
}
