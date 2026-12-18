// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomInChatSearchViewModelTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000d4a1");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = Substitute.For<IWorkspaceSession>();

        public FakeActiveRoomContext Context { get; } = new();

        public List<Guid> Jumped { get; } = [];

        public RoomInChatSearchViewModel Vm { get; }

        public Harness(bool withRoom = true)
        {
            if (withRoom)
            {
                this.Context.ActiveRoomId = s_roomId;
                this.Context.ActiveRoom = new ConversationRoomItem
                {
                    RoomId = s_roomId,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "Team",
                };
            }

            this.Vm = new RoomInChatSearchViewModel(this.Session, new LocalizationService(), new FakeTimeProvider(s_now), this.Context, this.Jumped.Add);
        }
    }

    private static ChatMessageItem Hit(string body)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = s_roomId,
            RoomSeq = 1,
            SenderId = Guid.CreateVersion7(),
            SenderName = "An",
            Body = body,
            CreatedAtUtc = s_now.AddSeconds(-5),
        };

    [Fact]
    public async Task Execute_WithoutActiveRoom_DoesNothing()
    {
        Harness h = new(withRoom: false);
        h.Vm.Query = "abc";

        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.DidNotReceiveWithAnyArgs().SearchRoomMessagesAsync(default, default!, default, default, default, default).ConfigureAwait(true);
        Assert.Empty(h.Vm.Results);
    }

    [Fact]
    public async Task Execute_SearchesTheActiveRoomAndMapsHits()
    {
        Harness h = new();
        ChatMessageItem hit = Hit("xin chào");
        _ = h.Session.SearchRoomMessagesAsync(s_roomId, "chào", null, null, null, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([hit]));
        h.Vm.Query = "chào";

        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        RoomSearchHitViewModel row = Assert.Single(h.Vm.Results);
        Assert.Equal(hit.MessageId, row.MessageId);
        Assert.Equal("An", row.SenderName);
        Assert.Equal("xin chào", row.Snippet);
        Assert.False(string.IsNullOrEmpty(row.TimestampText));
    }

    [Fact]
    public async Task Hit_Jump_InvokesJumpToMessageWithTheMessageId()
    {
        Harness h = new();
        ChatMessageItem hit = Hit("x");
        _ = h.Session.SearchRoomMessagesAsync(s_roomId, "x", null, null, null, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([hit]));
        h.Vm.Query = "x";
        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        h.Vm.Results[0].JumpCommand.Execute(null);

        Assert.Equal([hit.MessageId], h.Jumped);
    }

    [Fact]
    public async Task Reset_ClearsResultsAndQuery()
    {
        Harness h = new();
        _ = h.Session.SearchRoomMessagesAsync(s_roomId, "x", null, null, null, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Hit("x")]));
        h.Vm.Query = "x";
        await h.Vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        h.Vm.Reset();

        Assert.Empty(h.Vm.Results);
        Assert.Equal(string.Empty, h.Vm.Query);
    }
}
