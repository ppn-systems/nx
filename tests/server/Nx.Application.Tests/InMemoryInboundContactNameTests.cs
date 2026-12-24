// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>The in-memory double names contacts and identities by the same rules as PostgreSQL.</summary>
public sealed class InMemoryInboundContactNameTests
{
    private const string MessengerThread = "24000000000000001";
    private const string ZaloThread = "71000000000000002";
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryInboxQueryStore _query;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _messenger = Guid.CreateVersion7();
    private readonly Guid _zalo = Guid.CreateVersion7();
    private int _sent;

    public InMemoryInboundContactNameTests()
        => _query = new InMemoryInboxQueryStore(_store);

    [Fact]
    public async Task MergedContact_KeepsItsName_AndEachIdentityFollowsItsProvider()
    {
        ApplyInboundResult zalo = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo").ConfigureAwait(true);
        ApplyInboundResult messenger = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        await this.MergeAsync(target: zalo, source: messenger).ConfigureAwait(true);

        _ = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        Assert.Equal("Lan Zalo", await this.NameAsync(messenger).ConfigureAwait(true));
        Assert.Equal(MessengerThread, this.IdentityName(_messenger, MessengerThread));

        _ = await this.ReceiveAsync(_messenger, MessengerThread, "Lan Facebook").ConfigureAwait(true);

        Assert.Equal("Lan Zalo", await this.NameAsync(messenger).ConfigureAwait(true));
        Assert.Equal("Lan Facebook", this.IdentityName(_messenger, MessengerThread));
        Assert.Equal("Lan Zalo", this.IdentityName(_zalo, ZaloThread));
    }

    [Fact]
    public async Task MergedIntoAContactNamedByItsThreadId_TheNextRealNameNamesIt()
    {
        ApplyInboundResult messenger = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        ApplyInboundResult zalo = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo").ConfigureAwait(true);
        await this.MergeAsync(target: messenger, source: zalo).ConfigureAwait(true);
        Assert.Equal(MessengerThread, await this.NameAsync(zalo).ConfigureAwait(true));

        _ = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo").ConfigureAwait(true);

        Assert.Equal("Lan Zalo", await this.NameAsync(messenger).ConfigureAwait(true));
    }

    [Fact]
    public async Task MergedContactWithoutAnyName_TakesTheCustomersName()
    {
        ApplyInboundResult zalo = await this.ReceiveAsync(_zalo, ZaloThread, "Lan Zalo").ConfigureAwait(true);
        ApplyInboundResult messenger = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        await this.MergeAsync(target: zalo, source: messenger).ConfigureAwait(true);
        _store.SeedConversation((await _store.GetConversationAsync(_organization, zalo.ConversationId).ConfigureAwait(true))!, string.Empty);
        Assert.Equal(string.Empty, await this.NameAsync(messenger).ConfigureAwait(true));

        _ = await this.ReceiveAsync(_messenger, MessengerThread, "Lan").ConfigureAwait(true);

        Assert.Equal("Lan", await this.NameAsync(messenger).ConfigureAwait(true));
    }

    [Fact]
    public async Task ContactWithOneIdentity_IsNamedByTheThreadIdOnce_ThenFollowsItsProvider()
    {
        ApplyInboundResult first = await this.ReceiveAsync(_messenger, MessengerThread, name: "  ").ConfigureAwait(true);
        Assert.Equal(MessengerThread, await this.NameAsync(first).ConfigureAwait(true));
        Assert.Equal(MessengerThread, this.IdentityName(_messenger, MessengerThread));

        _ = await this.ReceiveAsync(_messenger, MessengerThread, "Lan").ConfigureAwait(true);
        _ = await this.ReceiveAsync(_messenger, MessengerThread, "Lan Trần").ConfigureAwait(true);
        _ = await this.ReceiveAsync(_messenger, MessengerThread, name: "  ").ConfigureAwait(true);
        _ = await this.ReceiveAsync(_messenger, MessengerThread, "Cửa hàng", isSelf: true).ConfigureAwait(true);

        Assert.Equal("Lan Trần", await this.NameAsync(first).ConfigureAwait(true));
        Assert.Equal("Lan Trần", this.IdentityName(_messenger, MessengerThread));
    }

    [Fact]
    public async Task NameTypedByAnAgent_Wins()
    {
        ApplyInboundResult first = await this.ReceiveAsync(_messenger, MessengerThread, name: "").ConfigureAwait(true);
        _ = await _query.UpdateContactAsync(_organization, await this.ContactOfAsync(first).ConfigureAwait(true), "Chị Lan", null, s_now).ConfigureAwait(true);

        _ = await this.ReceiveAsync(_messenger, MessengerThread, "Lan").ConfigureAwait(true);

        Assert.Equal("Chị Lan", await this.NameAsync(first).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClearedTypedName_WithoutAProviderName_StaysOnShow_UntilTheProviderNamesIt()
    {
        ApplyInboundResult first = await this.ReceiveAsync(_zalo, "g-1", name: "", kind: ChannelConversationKind.Group).ConfigureAwait(true);
        Guid contact = await this.ContactOfAsync(first).ConfigureAwait(true);
        _ = await _query.UpdateContactAsync(_organization, contact, "Chị Lan", null, s_now).ConfigureAwait(true);
        _ = await _query.UpdateContactAsync(_organization, contact, null, null, s_now).ConfigureAwait(true);

        Assert.Equal("Chị Lan", await this.NameAsync(first).ConfigureAwait(true));

        _ = await this.ReceiveAsync(_zalo, "g-1", "Nhóm bán hàng", kind: ChannelConversationKind.Group).ConfigureAwait(true);

        Assert.Equal("Nhóm bán hàng", await this.NameAsync(first).ConfigureAwait(true));
    }

    [Fact]
    public async Task Group_FollowsItsTitle_AndStaysUnnamedOrUnchangedWithoutOne()
    {
        ApplyInboundResult first = await this.ReceiveAsync(_zalo, "g-1", name: "", kind: ChannelConversationKind.Group).ConfigureAwait(true);
        Assert.Equal(string.Empty, await this.NameAsync(first).ConfigureAwait(true));

        _ = await this.ReceiveAsync(_zalo, "g-1", "Nhóm bán hàng", kind: ChannelConversationKind.Group).ConfigureAwait(true);
        _ = await this.ReceiveAsync(_zalo, "g-1", name: "", kind: ChannelConversationKind.Group).ConfigureAwait(true);

        Assert.Equal("Nhóm bán hàng", await this.NameAsync(first).ConfigureAwait(true));
    }

    private Task<ApplyInboundResult> ReceiveAsync(
        Guid account,
        string thread,
        string name,
        bool isSelf = false,
        ChannelConversationKind kind = ChannelConversationKind.Direct)
    {
        string messageId = $"m{++_sent}";
        return _store.ApplyInboundMessageAsync(_organization, new InboundMessageInput
        {
            ChannelAccountId = account,
            ProviderThreadId = thread,
            ProviderUserId = kind == ChannelConversationKind.Group ? GroupIdentityKey.For(thread) : thread,
            DisplayName = name,
            ProviderMessageId = messageId,
            SentAt = s_now.AddMinutes(_sent),
            IsSelf = isSelf,
            Kind = kind,
        });
    }

    private async Task MergeAsync(ApplyInboundResult target, ApplyInboundResult source)
    {
        MergeContactsOutcome outcome = await _query.MergeContactsAsync(
            _organization,
            MemberId.NewVersion7(),
            await this.ContactOfAsync(target).ConfigureAwait(false),
            [await this.ContactOfAsync(source).ConfigureAwait(false)],
            s_now).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, outcome.Status);
    }

    private async Task<Guid> ContactOfAsync(ApplyInboundResult applied)
        => (await _store.GetConversationAsync(_organization, applied.ConversationId).ConfigureAwait(false))!.ContactId;

    private async Task<string> NameAsync(ApplyInboundResult applied)
        => (await _store.GetConversationSummaryAsync(_organization, MemberId.NewVersion7(), applied.ConversationId).ConfigureAwait(false))!.ContactDisplayName;

    private string? IdentityName(Guid account, string providerUserId)
        => _store.IdentityNameOf(_organization, account, providerUserId);
}
