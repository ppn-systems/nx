// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Host.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Handler lookup by channel kind and the Open/Closed dispatch of <see cref="InboundEventProcessor"/> (no database).</summary>
public sealed class InboundChannelHandlerRegistryTests
{
    private static readonly ChannelKind s_extraKind = (ChannelKind)200;

    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly IInboundMessageFanOut _fanOut = Substitute.For<IInboundMessageFanOut>();

    [Fact]
    public void CreateDefault_RegistersAHandlerForEveryChannelKind()
    {
        InboundChannelHandlerRegistry registry = Default();

        foreach (ChannelKind kind in Enum.GetValues<ChannelKind>())
        {
            Assert.True(registry.TryGet(kind, out InboundChannelHandler? handler), $"{kind} has no inbound handler.");
            Assert.Equal(kind, handler.Kind);
        }
    }

    [Fact]
    public void CreateDefault_ResolvesTheZaloAndMessengerHandlerClasses()
    {
        InboundChannelHandlerRegistry registry = Default();

        Assert.True(registry.TryGet(ChannelKind.ZaloPersonal, out InboundChannelHandler? zalo));
        _ = Assert.IsType<ZaloInboundHandler>(zalo);
        Assert.True(registry.TryGet(ChannelKind.FacebookPage, out InboundChannelHandler? messenger));
        _ = Assert.IsType<MessengerInboundHandler>(messenger);
    }

    [Fact]
    public void Constructor_TwoHandlersForOneKind_Throws()
        => _ = Assert.Throws<InvalidOperationException>(() => new InboundChannelHandlerRegistry([new RecordingHandler(), new RecordingHandler()]));

    [Fact]
    public void TryGet_UndefinedKind_ReturnsFalse()
        => Assert.False(Default().TryGet((ChannelKind)255, out _));

    [Fact]
    public async Task Processor_DispatchesToAnyRegisteredHandler_WithoutProcessorChanges()
    {
        RecordingHandler handler = new();
        InboundEventProcessor processor = new(this._events, new InboundChannelHandlerRegistry([handler]), NullLogger.Instance, this._fanOut);

        InboundEventOutcome outcome = await processor.ProcessAsync(OrganizationId.NewVersion7(), Event(s_extraKind), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Processor_UnregisteredKind_DeadLettersWithUnsupportedChannelKind()
    {
        InboundEventProcessor processor = new(this._events, new InboundChannelHandlerRegistry([]), NullLogger.Instance, this._fanOut);
        InboundEventRecord inbound = Event(s_extraKind);
        OrganizationId organization = OrganizationId.NewVersion7();

        InboundEventOutcome outcome = await processor.ProcessAsync(organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(organization, inbound.Id, "unsupported_channel_kind", Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private static InboundChannelHandlerRegistry Default()
        => InboundChannelHandlerRegistry.CreateDefault(
            Substitute.For<IInboundMessageStore>(),
            Substitute.For<IMediaObjectStore>(),
            Substitute.For<IMessageStateStore>(),
            TimeProvider.System,
            NullLogger.Instance);

    private static InboundEventRecord Event(ChannelKind kind)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
            ChannelKind = kind,
            ProviderEventKey = "msg:x",
            PayloadJson = "{}",
            Attempts = 1,
        };

    private sealed class RecordingHandler : InboundChannelHandler
    {
        public int Calls { get; private set; }

        public override ChannelKind Kind => s_extraKind;

        public override Task<InboundHandling> HandleAsync(OrganizationId organizationId, InboundEventRecord inbound, CancellationToken ct)
        {
            this.Calls++;
            return Task.FromResult(InboundHandling.ActionApplied(true));
        }
    }
}
