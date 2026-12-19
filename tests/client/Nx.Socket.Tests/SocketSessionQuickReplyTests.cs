// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Socket.Omnichannel;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionQuickReplyTests
{
    [Fact]
    public void ListQuickReplies_MapsReply()
    {
        Assert.Equal(OmnichannelOpCode.ListQuickReplies, ListQuickReplies.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.ListQuickRepliesReply, ListQuickRepliesReply.StaticOpCode);

        Guid id = Guid.CreateVersion7();
        Guid owner = Guid.CreateVersion7();
        Guid topic = Guid.CreateVersion7();
        Guid att = Guid.CreateVersion7();
        using ListQuickRepliesReply reply = new()
        {
            Status = OpStatus.Ok,
            QuickReplies =
            [
                new QuickReplyWire
                {
                    QuickReplyId = id,
                    Scope = QuickReplyScope.Personal,
                    OwnerMemberId = owner,
                    TopicId = topic,
                    Shortcut = "/chao",
                    Title = "Chào",
                    Body = "Xin chào",
                    AttachmentObjectIds = [att],
                    SendImmediately = true,
                    SortOrder = 2,
                    UpdatedAtUnixMs = 99,
                },
            ],
        };
        using ListQuickRepliesReply rc = ListQuickRepliesReply.Deserialize(reply.Serialize());
        QuickReplySnapshot row = Assert.Single(SocketSession.CopyQuickReplies(rc.QuickReplies));
        Assert.Equal(id, row.Id);
        Assert.Equal(QuickReplyScope.Personal, row.Scope);
        Assert.Equal(owner, row.OwnerMemberId);
        Assert.Equal(topic, row.TopicId);
        Assert.Equal("/chao", row.Shortcut);
        Assert.Equal("Chào", row.Title);
        Assert.Equal("Xin chào", row.Body);
        Assert.True(row.SendImmediately);
        Assert.Equal(2, row.SortOrder);
        Assert.Equal(99, row.UpdatedAtUnixMs);
        Assert.Equal(att, Assert.Single(row.AttachmentObjectIds));
        Assert.Empty(SocketSession.CopyQuickReplies(null));
        Assert.Empty(SocketSession.CopyQuickReplies([]));
    }

    [Fact]
    public void UpsertQuickReply_PopulatesEveryFieldAndMapsReply()
    {
        Assert.Equal(OmnichannelOpCode.UpsertQuickReplyTemplate, UpsertQuickReplyTemplate.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.UpsertQuickReplyTemplateReply, UpsertQuickReplyTemplateReply.StaticOpCode);

        Guid id = Guid.CreateVersion7();
        Guid owner = Guid.CreateVersion7();
        Guid topic = Guid.CreateVersion7();
        Guid att = Guid.CreateVersion7();
        QuickReplySnapshot draft = new(id, QuickReplyScope.Organization, owner, topic, "/gia", "Giá", "Bảng giá", true, 5, 7, [att]);
        using UpsertQuickReplyTemplate req = new();
        SocketSession.PopulateUpsertQuickReplyTemplate(req, draft);
        using UpsertQuickReplyTemplate copy = UpsertQuickReplyTemplate.Deserialize(req.Serialize());
        QuickReplyWire w = copy.QuickReply;
        Assert.Equal(id, w.QuickReplyId);
        Assert.Equal(QuickReplyScope.Organization, w.Scope);
        Assert.Equal(owner, w.OwnerMemberId);
        Assert.Equal(topic, w.TopicId);
        Assert.Equal("/gia", w.Shortcut);
        Assert.Equal("Giá", w.Title);
        Assert.Equal("Bảng giá", w.Body);
        Assert.Equal(att, Assert.Single(w.AttachmentObjectIds));
        Assert.True(w.SendImmediately);
        Assert.Equal(5, w.SortOrder);
        Assert.Equal(7, w.UpdatedAtUnixMs);

        Guid newId = Guid.CreateVersion7();
        using UpsertQuickReplyTemplateReply reply = new() { Status = OpStatus.Conflict, QuickReplyId = newId };
        using UpsertQuickReplyTemplateReply rc = UpsertQuickReplyTemplateReply.Deserialize(reply.Serialize());
        Assert.Equal(OpStatus.Conflict, rc.Status);
        Assert.Equal(newId, rc.QuickReplyId);
    }

    [Fact]
    public void DeleteQuickReply_Populates()
    {
        Assert.Equal(OmnichannelOpCode.DeleteQuickReplyTemplate, DeleteQuickReplyTemplate.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using DeleteQuickReplyTemplate req = new();
        SocketSession.PopulateDeleteQuickReplyTemplate(req, id);
        using DeleteQuickReplyTemplate copy = DeleteQuickReplyTemplate.Deserialize(req.Serialize());
        Assert.Equal(id, copy.QuickReplyId);
    }

    [Theory]
    [InlineData(QuickReplyScope.Organization)]
    [InlineData(QuickReplyScope.Personal)]
    public void QuickRepliesChangedEvent_CarriesScope(QuickReplyScope scope)
    {
        using QuickRepliesChangedEvent ev = new() { Scope = scope };
        using QuickRepliesChangedEvent copy = QuickRepliesChangedEvent.Deserialize(ev.Serialize());
        Assert.Equal(scope, copy.Scope);
    }
}
