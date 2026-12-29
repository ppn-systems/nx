// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.Core;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel.Inbound;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Stage order, isolation and logging of <see cref="InboundMessageFanOut"/> (no database).</summary>
public sealed class InboundMessageFanOutTests
{
    private const string SecretText = "secret customer text";
    private const string ContactName = "Khách Hàng";
    private const string ContactPhone = "+84 900 000 123";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _conversationId = Guid.CreateVersion7();
    private readonly IConversationStore _conversations = Substitute.For<IConversationStore>();
    private readonly IMessageStore _messages = Substitute.For<IMessageStore>();
    // One substitute for both notifiers, so that "no call" assertions cover both.
    private readonly IConversationRealtimeNotifier _realtime = Substitute.For<IConversationRealtimeNotifier, IContactRealtimeNotifier>();

    private IContactRealtimeNotifier Contacts => (IContactRealtimeNotifier)this._realtime;
    private readonly IRoutingService _routing = Substitute.For<IRoutingService>();
    private readonly IInboxQueryStore _inbox = Substitute.For<IInboxQueryStore>();
    private readonly CapturingLogger _logger = new();
    private ContactProfile _contact = null!;

    [Fact]
    public async Task PublishCommitted_RunsRouteThenReadsThenPublishes_InOrder_AndSkipsContactWhenUnchanged()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false);

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        Received.InOrder(() =>
        {
            _ = this._routing.RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>());
            _ = this._messages.GetMessageBySeqAsync(this._organization, this._conversationId, 7, Arg.Any<CancellationToken>());
            _ = this._conversations.GetConversationSummaryAsync(this._organization, MemberId.Empty, this._conversationId, Arg.Any<CancellationToken>());
            _ = this._realtime.PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>());
        });
        Assert.Empty(this._inbox.ReceivedCalls());
        await this.Contacts.DidNotReceiveWithAnyArgs().PublishChannelContactChangedAsync(default, default!, default!, default).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(ChannelConversationKind.Direct)]
    [InlineData(ChannelConversationKind.Group)]
    public async Task Prepended_DoesNotRoute_NorPublishSummary_NorContact_ButPublishesTheMessage(ChannelConversationKind kind)
    {
        ApplyInboundResult result = this.Arrange(contactChanged: true, kind) with { Placement = InboundPlacement.Prepended };

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        _ = await this._routing.DidNotReceiveWithAnyArgs().RouteConversationAsync(default, default, default).ConfigureAwait(true);
        await this._realtime.Received(1).PublishChannelMessageAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._realtime.DidNotReceiveWithAnyArgs().PublishConversationChangedAsync(default, default!, default).ConfigureAwait(true);
        await this.Contacts.DidNotReceiveWithAnyArgs().PublishChannelContactChangedAsync(default, default!, default!, default).ConfigureAwait(true);
        Assert.Empty(this._inbox.ReceivedCalls());
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public async Task Prepended_PublishesTheSummaryOnlyWhenTheMessageMovedTheReplyWindow(bool movedTheWindow, bool fromAccount, bool summaryExpected)
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false) with { Placement = InboundPlacement.Prepended, FromAccount = fromAccount };
        DateTimeOffset sentAt = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
        ChannelMessageRecord message = new() { OrganizationId = this._organization, ConversationId = this._conversationId, Seq = 7, Id = Guid.CreateVersion7(), Direction = MessageDirection.Inbound, CreatedAt = sentAt };
        ConversationRecord conversation = new()
        {
            OrganizationId = this._organization,
            Id = this._conversationId,
            ChannelAccountId = Guid.CreateVersion7(),
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-1",
            State = ConversationState.Open,
            LastInboundAt = movedTheWindow ? sentAt : sentAt.AddHours(1),
        };
        ConversationSummary summary = new() { Conversation = conversation };
        _ = this._messages.GetMessageBySeqAsync(this._organization, this._conversationId, 7, Arg.Any<CancellationToken>()).Returns(message);
        _ = this._conversations.GetConversationSummaryAsync(this._organization, MemberId.Empty, this._conversationId, Arg.Any<CancellationToken>()).Returns(summary);

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        await this._realtime.Received(summaryExpected ? 1 : 0).PublishMessageAndConversationAsync(this._organization, message, summary, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._realtime.Received(summaryExpected ? 0 : 1).PublishChannelMessageAsync(this._organization, message, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this._routing.DidNotReceiveWithAnyArgs().RouteConversationAsync(default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Appended_StillRoutesAndPublishesSummary()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false);

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        _ = await this._routing.Received(1).RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._realtime.Received(1).PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task PublishCommitted_ForAGroup_SkipsRoutingButStillPublishes()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false, ChannelConversationKind.Group);

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        _ = await this._routing.DidNotReceiveWithAnyArgs().RouteConversationAsync(default, default, default).ConfigureAwait(true);
        await this._realtime.Received(1).PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task PublishCommitted_ForAnAccountMessage_SkipsRoutingButStillPublishes()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false) with { FromAccount = true };

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        _ = await this._routing.DidNotReceiveWithAnyArgs().RouteConversationAsync(default, default, default).ConfigureAwait(true);
        await this._realtime.Received(1).PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task PublishCommitted_ContactChanged_PublishesTheContactLast()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: true);

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        Received.InOrder(() =>
        {
            _ = this._realtime.PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>());
            _ = this._conversations.GetConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>());
            _ = this._inbox.GetContactAsync(this._organization, this._contact.Id, Arg.Any<CancellationToken>());
            _ = this._inbox.GetRowsAsync(this._organization, MemberId.Empty, this._contact.ConversationIds, Arg.Any<CancellationToken>());
            _ = this.Contacts.PublishChannelContactChangedAsync(this._organization, this._contact, Arg.Any<IReadOnlyList<ConversationSummary>>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task PublishCommitted_RoutingThrows_StillPublishesMessageAndSummary()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false);
        _ = this._routing.RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException(SecretText));

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        await this._realtime.Received(1).PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal("Stage=route", this.StageOf(Assert.Single(this._logger.Entries)));
    }

    [Fact]
    public async Task PublishCommitted_PublishThrows_StillPublishesTheContact()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: true);
        _ = this._realtime.PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException(SecretText));

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        await this.Contacts.Received(1).PublishChannelContactChangedAsync(this._organization, Arg.Any<ContactProfile>(), Arg.Any<IReadOnlyList<ConversationSummary>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task PublishCommitted_ContactPublishThrows_DoesNotThrow_AndEverythingElseWasPublished()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: true);
        _ = this.Contacts
            .PublishChannelContactChangedAsync(this._organization, Arg.Any<ContactProfile>(), Arg.Any<IReadOnlyList<ConversationSummary>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        _ = await this._routing.Received(1).RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._realtime.Received(1).PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal("Stage=contact_publish", this.StageOf(Assert.Single(this._logger.Entries)));
    }

    [Fact]
    public async Task PublishCommitted_SummaryReadThrows_StillPublishesTheMessage()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false);
        _ = this._conversations
            .GetConversationSummaryAsync(this._organization, MemberId.Empty, this._conversationId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        await this._realtime.Received(1).PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal("Stage=publish", this.StageOf(Assert.Single(this._logger.Entries)));
    }

    [Fact]
    public async Task PublishCommitted_Cancellation_Propagates()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false);
        _ = this._realtime.PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ThrowsAsync(new OperationCanceledException());

        _ = await Assert.ThrowsAsync<OperationCanceledException>(
            () => this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("route")]
    [InlineData("publish")]
    [InlineData("contact_publish")]
    public async Task PublishCommitted_FailureLog_CarriesOrganizationConversationStageAndNoText(string stage)
    {
        ApplyInboundResult result = this.Arrange(contactChanged: true);
        InvalidOperationException boom = new("boom");
        _ = stage switch
        {
            "route" => this._routing.RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>()).ThrowsAsync(boom),
            "publish" => this._realtime.PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ThrowsAsync(boom),
            _ => this.Contacts.PublishChannelContactChangedAsync(this._organization, Arg.Any<ContactProfile>(), Arg.Any<IReadOnlyList<ConversationSummary>>(), Arg.Any<CancellationToken>()).ThrowsAsync(boom),
        };

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        LogRecord entry = Assert.Single(this._logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(2241, entry.EventId.Id);
        Assert.Same(boom, entry.Exception);
        Assert.Contains(this._organization.Value.ToString(), entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(this._conversationId.ToString(), entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Stage=" + stage, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretText, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ContactName, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ContactPhone, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("900 000 123", entry.Message, StringComparison.Ordinal);
        Assert.False(LogPrivacy.ContainsDigitRun(entry.Message, 9), "Log message holds a phone-like digit run: " + LogPrivacy.StripIdentifiers(entry.Message));
    }

    [Fact]
    public async Task PublishCommitted_EveryPortCallCarriesTheCallersOrganization()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: true);

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        int calls = 0;
        foreach (object substitute in new object[] { this._routing, this._messages, this._conversations, this._inbox, this._realtime })
        {
            foreach (ICall call in substitute.ReceivedCalls())
            {
                calls++;
                Assert.Equal(this._organization, call.GetArguments()[0]);
            }
        }

        Assert.True(calls >= 8, $"expected the full fan-out to run, saw {calls} port calls.");
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task ClearedAssignees_TellsThoseWhoLostIt_AndPublishesAgainWhenTheAssigneesMovedMeanwhile(bool moved, int summaries)
    {
        Guid replaced = Guid.CreateVersion7();
        ApplyInboundResult result = this.Arrange(contactChanged: false) with { ClearedAssignees = [replaced] };
        _ = this._realtime.PublishConversationRemovedAsync(default, default, default!, default).ReturnsForAnyArgs(moved);

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        _ = await this._realtime.Received(1)
            .PublishConversationRemovedAsync(this._organization, this._conversationId, Arg.Is<IReadOnlyList<Guid>>(x => x.Count == 1 && x[0] == replaced), Arg.Any<CancellationToken>())
            .ConfigureAwait(true);
        await this._realtime.Received(summaries - 1).PublishConversationChangedAsync(this._organization, Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._realtime.Received(1).PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(7, 1)]
    [InlineData(1, 0)]
    public async Task RoutingTakesIt_TheOtherReadersAreToldAfterTheMessage_UnlessThisMessageCreatedIt(long seq, int removals)
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false) with { Seq = seq };
        _ = this._routing.RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>()).Returns(MemberId.NewVersion7());
        List<string> published = [];
        this._realtime
            .When(x => x.PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()))
            .Do(_ => published.Add("message"));
        this._realtime
            .When(x => x.PublishConversationRemovedAsync(this._organization, this._conversationId, Arg.Is<IReadOnlyList<Guid>>(static r => r.Count == 0), Arg.Any<CancellationToken>()))
            .Do(_ => published.Add("removal"));

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(removals == 1 ? ["message", "removal"] : ["message"], published);
    }

    [Fact]
    public async Task NothingCleared_TellsNobodyThatItLeft()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false);

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        _ = await this._realtime.DidNotReceiveWithAnyArgs().PublishConversationRemovedAsync(default, default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task ClearedAssignees_TheRemovalFails_TheContactIsStillPublished()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: true) with { ClearedAssignees = [Guid.CreateVersion7()] };
        _ = this._realtime.PublishConversationRemovedAsync(default, default, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException(SecretText));

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        await this.Contacts.Received(1).PublishChannelContactChangedAsync(this._organization, Arg.Any<ContactProfile>(), Arg.Any<IReadOnlyList<ConversationSummary>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal("Stage=removal", this.StageOf(Assert.Single(this._logger.Entries)));
    }

    [Fact]
    public async Task AnOpenedDeal_IsPublishedWithTheRows_AfterTheMessage()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false);
        Guid contact = Guid.CreateVersion7();
        DealRecord deal = new()
        {
            Id = Guid.CreateVersion7(),
            ContactId = contact,
            StageId = Guid.CreateVersion7(),
            Need = string.Empty,
            ChannelAccountId = Guid.CreateVersion7(),
            OpenedAt = DateTimeOffset.UnixEpoch,
            ChangedAt = DateTimeOffset.UnixEpoch,
            Version = 1,
        };

        await this.Create().PublishCommittedAsync(this._organization, result with { OpenedDeal = deal }, CancellationToken.None).ConfigureAwait(true);

        await this.Deals.Received(1)
            .PublishDealsChangedAsync(
                this._organization,
                Arg.Is<IReadOnlyList<DealRecord>>(d => d.Count == 1 && d[0].Id == deal.Id),
                Arg.Any<IReadOnlyList<ConversationSummary>>(),
                true,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .ConfigureAwait(true);
        Assert.Empty(this._logger.Entries);
    }

    [Fact]
    public async Task ADealThatWasNotOpened_IsLogged_AndNothingIsPublishedForIt()
    {
        ApplyInboundResult result = this.Arrange(contactChanged: false) with { DealFailure = "40P01" };

        await this.Create().PublishCommittedAsync(this._organization, result, CancellationToken.None).ConfigureAwait(true);

        Assert.Contains("40P01", Assert.Single(this._logger.Entries).Message, StringComparison.Ordinal);
        Assert.Empty(this.Deals.ReceivedCalls());
    }

    [Fact]
    public void Constructor_NullRequiredPort_Throws()
    {
        _ = Assert.Throws<ArgumentNullException>(() => new InboundMessageFanOut(this._conversations, this._messages, this._realtime, this.Contacts, null!, NullLogger.Instance, this._routing, this._inbox));
        _ = Assert.Throws<ArgumentNullException>(() => new InboundMessageFanOut(null!, this._messages, this._realtime, this.Contacts, this.Deals, NullLogger.Instance, this._routing, this._inbox));
        _ = Assert.Throws<ArgumentNullException>(() => new InboundMessageFanOut(this._conversations, this._messages, this._realtime, null!, this.Deals, NullLogger.Instance, this._routing, this._inbox));
        _ = Assert.Throws<ArgumentNullException>(() => new InboundMessageFanOut(this._conversations, null!, this._realtime, this.Contacts, this.Deals, NullLogger.Instance, this._routing, this._inbox));
        _ = Assert.Throws<ArgumentNullException>(() => new InboundMessageFanOut(this._conversations, this._messages, null!, this.Contacts, this.Deals, NullLogger.Instance, this._routing, this._inbox));
        _ = Assert.Throws<ArgumentNullException>(() => new InboundMessageFanOut(this._conversations, this._messages, this._realtime, this.Contacts, this.Deals, null!, this._routing, this._inbox));
        _ = Assert.Throws<ArgumentNullException>(() => new InboundMessageFanOut(this._conversations, this._messages, this._realtime, this.Contacts, this.Deals, NullLogger.Instance, null!, this._inbox));
        _ = Assert.Throws<ArgumentNullException>(() => new InboundMessageFanOut(this._conversations, this._messages, this._realtime, this.Contacts, this.Deals, NullLogger.Instance, this._routing, null!));
    }

    private IDealRealtimeNotifier Deals { get; } = Substitute.For<IDealRealtimeNotifier>();

    private InboundMessageFanOut Create()
        => new(this._conversations, this._messages, this._realtime, this.Contacts, this.Deals, this._logger, this._routing, this._inbox);

    private string StageOf(LogRecord entry)
        => entry.Message[entry.Message.IndexOf("Stage=", StringComparison.Ordinal)..].TrimEnd('.');

    private ApplyInboundResult Arrange(bool contactChanged, ChannelConversationKind kind = ChannelConversationKind.Direct)
    {
        Guid messageId = Guid.CreateVersion7();
        Guid contactId = Guid.CreateVersion7();
        ConversationRecord conversation = new()
        {
            OrganizationId = this._organization,
            Id = this._conversationId,
            ChannelAccountId = Guid.CreateVersion7(),
            ContactId = contactId,
            ProviderThreadId = "thread-1",
            State = ConversationState.Open,
        };
        this._contact = new ContactProfile { Id = contactId, DisplayName = ContactName, Phone = ContactPhone, ConversationIds = [this._conversationId] };
        _ = this._messages
            .GetMessageBySeqAsync(this._organization, this._conversationId, 7, Arg.Any<CancellationToken>())
            .Returns(new ChannelMessageRecord
            {
                OrganizationId = this._organization,
                ConversationId = this._conversationId,
                Id = messageId,
                Direction = MessageDirection.Inbound,
                Body = SecretText,
            });
        _ = this._conversations
            .GetConversationSummaryAsync(this._organization, MemberId.Empty, this._conversationId, Arg.Any<CancellationToken>())
            .Returns(new ConversationSummary { Conversation = conversation, ContactDisplayName = ContactName, LastMessagePreview = SecretText });
        _ = this._conversations.GetConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>()).Returns(conversation);
        _ = this._inbox.GetContactAsync(this._organization, contactId, Arg.Any<CancellationToken>()).Returns(this._contact);
        _ = this._inbox
            .GetRowsAsync(this._organization, MemberId.Empty, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([new ConversationSummary { Conversation = conversation }]);
        return new ApplyInboundResult(true, this._conversationId, 7, messageId, InboundPlacement.Appended, contactChanged, kind);
    }

    private sealed record LogRecord(EventId EventId, LogLevel Level, string Message, Exception? Exception);

    private sealed class CapturingLogger : ILogger
    {
        private readonly List<LogRecord> _entries = [];

        public IReadOnlyList<LogRecord> Entries => [.. this._entries];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this._entries.Add(new LogRecord(eventId, logLevel, formatter(state, exception), exception));
    }
}
