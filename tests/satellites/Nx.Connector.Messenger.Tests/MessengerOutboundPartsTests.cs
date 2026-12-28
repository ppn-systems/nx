// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Outbound;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Security;
using Nx.Satellites.Media;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

/// <summary>A caption Messenger cannot carry with a file is two jobs: each part is its own provider call under its own job id.</summary>
public sealed class MessengerOutboundPartsTests : IDisposable
{
    private const string StoredKey = "organization/chat/obj-part-key";
    private const string Caption = "bảng giá tháng 12";

    private static readonly byte[] s_png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private static readonly byte[] s_pdf = "%PDF-1.7\n%%EOF"u8.ToArray();

    private readonly OrganizationId _organizationId = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IMediaBlobStore _blobs = Substitute.For<IMediaBlobStore>();
    private readonly FakeGraphHandler _handler = new();
    private readonly ListLogger _log = new();
    private readonly HttpClient _http;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly ChaChaPageTokenProtector _protector = TestData.Protector();
    private readonly MessengerOutboundSender _sender;

    public MessengerOutboundPartsTests()
    {
        _http = TestData.Http(_handler);
        MessengerGraphClient graph = new(_http, "v21.0", _log);
        _sender = new MessengerOutboundSender(_jobs, _accounts, graph, TestData.Options(), _time, _log, TestData.MediaGate, _protector, _media, _blobs);
        TestData.SeedToken(_accounts, _protector, _organizationId, _account);
        _ = _accounts.GetChannelAccountAsync(_organizationId, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organizationId, _account));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
        _protector.Dispose();
    }

    [Fact]
    public async Task AttachmentPart_SendsOnlyTheFile_IgnoresBody()
    {
        OutboundJobRecord job = this.Queue(OutboundPart.Attachment, s_png, "image/png");
        _handler.EnqueueSuccess("m_file");

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        RecordedRequest request = Assert.Single(_handler.Requests);
        Assert.Contains("\"type\":\"image\"", request.Body, StringComparison.Ordinal);
        Assert.Contains("\"metadata\":\"nx:" + job.Id.ToString("D") + "\"", request.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"text\"", request.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(Caption, request.Body, StringComparison.Ordinal);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organizationId, job.Id, "m_file", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TextPart_SendsOnlyText_NeverReadsTheBlob()
    {
        OutboundJobRecord job = this.Queue(OutboundPart.Text, s_png, "image/png");
        _handler.EnqueueSuccess("m_text");

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        RecordedRequest request = Assert.Single(_handler.Requests);
        using JsonDocument doc = JsonDocument.Parse(request.Body);
        Assert.Equal(Caption, doc.RootElement.GetProperty("message").GetProperty("text").GetString());
        Assert.False(doc.RootElement.GetProperty("message").TryGetProperty("attachment", out _));
        _ = _media.DidNotReceiveWithAnyArgs().GetOutboundAttachmentAsync(default, default, default);
        _ = _blobs.DidNotReceiveWithAnyArgs().GetAsync(default!, default, default);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organizationId, job.Id, "m_text", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AttachmentPartFails_NeverCallsGraphForText()
    {
        OutboundJobRecord job = this.Queue(OutboundPart.Attachment, s_pdf, "image/png");

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        // Only the attachment job was claimable: the text part waits behind it, so Graph is never called for either part.
        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "attachment_content_mismatch", null, Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().CompleteOutboundJobAsync(default, default, default!, default!, default);
    }

    [Fact]
    public async Task TextPartTooLong_FailsTextTooLong()
    {
        OutboundJobRecord job = this.Queue(OutboundPart.Text, s_png, "image/png", new string('a', ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).MaxTextChars!.Value + 1));

        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.Empty(_handler.Requests);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organizationId, job.Id, "text_too_long", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PartMetadata_UsesEachJobId()
    {
        OutboundJobRecord file = this.Queue(OutboundPart.Attachment, s_png, "image/png");
        _handler.EnqueueSuccess("m_file");
        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        OutboundJobRecord text = this.Queue(OutboundPart.Text, s_png, "image/png");
        _handler.EnqueueSuccess("m_text");
        await _sender.ProcessAccountAsync(_organizationId, _account, default).ConfigureAwait(true);

        Assert.Equal(2, _handler.Requests.Count);
        Assert.NotEqual(file.Id, text.Id);
        Assert.Contains("nx:" + file.Id.ToString("D"), _handler.Requests[0].Body, StringComparison.Ordinal);
        Assert.Contains("nx:" + text.Id.ToString("D"), _handler.Requests[1].Body, StringComparison.Ordinal);
        Assert.DoesNotContain("nx:" + text.Id.ToString("D"), _handler.Requests[0].Body, StringComparison.Ordinal);
    }

    private OutboundJobRecord Queue(OutboundPart part, byte[] bytes, string declaredContentType, string body = Caption)
    {
        OutboundJobRecord job = TestData.Job(_organizationId, _account, 1);
        Guid attachmentId = Guid.CreateVersion7();
        OutboundDispatch dispatch = new(job.Id, job.ChannelAccountId, job.ConversationId, job.MessageId, TestData.Psid, body, attachmentId, null, part);
        _ = _jobs.ClaimOutboundJobsAsync(_organizationId, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organizationId, job.Id, Arg.Any<CancellationToken>()).Returns(dispatch);
        _ = _media.GetOutboundAttachmentAsync(_organizationId, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundAttachment(StoredKey, "gia.png", declaredContentType, 1024));
        _ = _blobs.GetAsync(StoredKey, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(bytes);
        return job;
    }
}
