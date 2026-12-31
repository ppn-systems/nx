// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Nx.Connector.Messenger.Graph;
using Xunit;

namespace Nx.Connector.Messenger.Tests.Graph;

public sealed class MessengerGraphClientTests : IDisposable
{
    private readonly FakeGraphHandler _handler = new();
    private readonly ListLogger _log = new();
    private readonly HttpClient _http;
    private readonly MessengerGraphClient _client;

    public MessengerGraphClientTests()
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
    public async Task SendText_PostsToPageMessagesWithBearerHeader()
    {
        _handler.EnqueueSuccess();

        _ = await _client.SendTextAsync("123", TestData.Token, TestData.Psid, "hi", Guid.CreateVersion7(), default).ConfigureAwait(true);

        RecordedRequest request = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/v21.0/123/messages", request.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer SECRET-TOKEN-VALUE", request.Authorization);
        Assert.Equal(string.Empty, request.RequestUri.Query);
    }

    [Fact]
    public async Task SendText_BodyIsResponseTypeWithJobIdMetadata()
    {
        _handler.EnqueueSuccess();
        Guid jobId = Guid.CreateVersion7();

        _ = await _client.SendTextAsync("123", TestData.Token, TestData.Psid, "xin chào", jobId, default).ConfigureAwait(true);

        using JsonDocument doc = JsonDocument.Parse(Assert.Single(_handler.Requests).Body);
        JsonElement root = doc.RootElement;
        Assert.Equal("RESPONSE", root.GetProperty("messaging_type").GetString());
        Assert.Equal(TestData.Psid, root.GetProperty("recipient").GetProperty("id").GetString());
        Assert.Equal("xin chào", root.GetProperty("message").GetProperty("text").GetString());
        Assert.Equal("nx:" + jobId.ToString("D"), root.GetProperty("message").GetProperty("metadata").GetString());
        Assert.False(root.TryGetProperty("reply_to", out _));
    }

    [Fact]
    public async Task SendReply_NamesTheQuotedMessageBesideTheText()
    {
        _handler.EnqueueSuccess();

        _ = await _client.SendReplyAsync("123", TestData.Token, TestData.Psid, "xin chào", "m_quoted", Guid.CreateVersion7(), default).ConfigureAwait(true);

        using JsonDocument doc = JsonDocument.Parse(Assert.Single(_handler.Requests).Body);
        Assert.Equal("m_quoted", doc.RootElement.GetProperty("reply_to").GetProperty("mid").GetString());
        Assert.Equal("xin chào", doc.RootElement.GetProperty("message").GetProperty("text").GetString());
    }

    [Fact]
    public async Task SendText_ParsesMessageIdOnSuccess()
    {
        _handler.EnqueueSuccess("m_abc");

        GraphSendResult result = await _client.SendTextAsync("123", TestData.Token, TestData.Psid, "hi", Guid.CreateVersion7(), default).ConfigureAwait(true);

        Assert.True(result.Delivered);
        Assert.Equal("m_abc", result.MessageId);
        Assert.Equal(200, result.HttpStatus);
    }

    [Fact]
    public async Task SendText_ParsesGraphErrorCodeAndSubcode()
    {
        _handler.EnqueueError(HttpStatusCode.BadRequest, 10, 2018278);

        GraphSendResult result = await _client.SendTextAsync("123", TestData.Token, TestData.Psid, "hi", Guid.CreateVersion7(), default).ConfigureAwait(true);

        Assert.False(result.Delivered);
        Assert.Equal(400, result.HttpStatus);
        Assert.Equal(10, result.ErrorCode);
        Assert.Equal(2018278, result.ErrorSubcode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>bad gateway</html>")]
    public async Task SendText_NonJsonErrorBody_YieldsCodeZeroAndHttpStatus(string body)
    {
        _handler.Enqueue(HttpStatusCode.BadGateway, body);

        GraphSendResult result = await _client.SendTextAsync("123", TestData.Token, TestData.Psid, "hi", Guid.CreateVersion7(), default).ConfigureAwait(true);

        Assert.False(result.Delivered);
        Assert.Equal(502, result.HttpStatus);
        Assert.Equal(0, result.ErrorCode);
    }

    [Fact]
    public async Task SendText_ExceptionMessageNeverContainsTokenOrText()
    {
        _handler.EnqueueThrow(new HttpRequestException("connection refused"));

        HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => _client.SendTextAsync("123", TestData.Token, TestData.Psid, "SECRET-BODY-TEXT", Guid.CreateVersion7(), default)).ConfigureAwait(true);

        Assert.DoesNotContain(TestData.Token, ex.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET-BODY-TEXT", ex.ToString(), StringComparison.Ordinal);
        Assert.All(_log.Lines, line =>
        {
            Assert.DoesNotContain(TestData.Token, line, StringComparison.Ordinal);
            Assert.DoesNotContain("SECRET-BODY-TEXT", line, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task SendText_RejectedCall_LogsOnlyStatusAndCodes()
    {
        _handler.EnqueueError(HttpStatusCode.BadRequest, 190);

        _ = await _client.SendTextAsync("123", TestData.Token, TestData.Psid, "SECRET-BODY-TEXT", Guid.CreateVersion7(), default).ConfigureAwait(true);

        string line = Assert.Single(_log.Lines);
        Assert.Contains("190", line, StringComparison.Ordinal);
        Assert.DoesNotContain(TestData.Token, line, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET-BODY-TEXT", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("12a")]
    [InlineData("1/../2")]
    [InlineData("")]
    public async Task SendText_NonDigitPageId_Throws(string pageId)
    {
        _ = await Assert.ThrowsAsync<ArgumentException>(
            () => _client.SendTextAsync(pageId, TestData.Token, TestData.Psid, "hi", Guid.CreateVersion7(), default)).ConfigureAwait(true);
        Assert.Empty(_handler.Requests);
    }
}
