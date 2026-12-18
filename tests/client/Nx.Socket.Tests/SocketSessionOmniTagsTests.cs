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

public sealed class SocketSessionOmniTagsTests
{
    [Fact]
    public void ListTags_PopulatesAndMapsReply()
    {
        Assert.Equal(OmnichannelOpCode.ListTags, ListTags.StaticOpCode);
        using ListTags req = new();
        SocketSession.PopulateListTags(req, true);
        using ListTags copy = ListTags.Deserialize(req.Serialize());
        Assert.True(copy.IncludeArchived);

        Guid id = Guid.CreateVersion7();
        using ListTagsReply reply = new()
        {
            Status = OpStatus.Ok,
            Tags = [new TagWire { TagId = id, Name = "VIP", ColorArgb = 0xFFE53935, SortOrder = 3, IsArchived = true }],
        };
        using ListTagsReply rc = ListTagsReply.Deserialize(reply.Serialize());
        Assert.Equal(OmnichannelOpCode.ListTagsReply, ListTagsReply.StaticOpCode);
        Assert.Equal(OpStatus.Ok, rc.Status);
        OmniTagSnapshot row = Assert.Single(SocketSession.CopyOmniTags(rc.Tags));
        Assert.Equal(new OmniTagSnapshot(id, "VIP", 0xFFE53935, 3, true), row);
        Assert.Empty(SocketSession.CopyOmniTags(null));
        Assert.Empty(SocketSession.CopyOmniTags([]));
    }

    [Fact]
    public void UpsertTag_PopulatesAndMapsReply()
    {
        Assert.Equal(OmnichannelOpCode.UpsertTag, UpsertTag.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using UpsertTag req = new();
        SocketSession.PopulateUpsertTag(req, id, "Gấp", 0xFF1E88E5);
        using UpsertTag copy = UpsertTag.Deserialize(req.Serialize());
        Assert.Equal(id, copy.TagId);
        Assert.Equal("Gấp", copy.Name);
        Assert.Equal(0xFF1E88E5u, copy.ColorArgb);

        using UpsertTag empty = new();
        SocketSession.PopulateUpsertTag(empty, Guid.Empty, null, 0);
        Assert.Equal(string.Empty, empty.Name);

        Guid newId = Guid.CreateVersion7();
        using UpsertTagReply reply = new() { Status = OpStatus.Conflict, TagId = newId };
        using UpsertTagReply rc = UpsertTagReply.Deserialize(reply.Serialize());
        Assert.Equal(OmnichannelOpCode.UpsertTagReply, UpsertTagReply.StaticOpCode);
        Assert.Equal(OpStatus.Conflict, rc.Status);
        Assert.Equal(newId, rc.TagId);
    }

    [Fact]
    public void ArchiveTag_Populates()
    {
        Assert.Equal(OmnichannelOpCode.ArchiveTag, ArchiveTag.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using ArchiveTag req = new();
        SocketSession.PopulateArchiveTag(req, id, true);
        using ArchiveTag copy = ArchiveTag.Deserialize(req.Serialize());
        Assert.Equal(id, copy.TagId);
        Assert.True(copy.Archived);
    }

    [Fact]
    public void SetConversationTags_Populates()
    {
        Assert.Equal(OmnichannelOpCode.SetConversationTags, SetConversationTags.StaticOpCode);
        Guid conv = Guid.CreateVersion7();
        Guid[] tags = [Guid.CreateVersion7(), Guid.CreateVersion7()];
        using SetConversationTags req = new();
        SocketSession.PopulateSetConversationTags(req, conv, tags);
        using SetConversationTags copy = SetConversationTags.Deserialize(req.Serialize());
        Assert.Equal(conv, copy.ConversationId);
        Assert.Equal(tags, copy.TagIds);
    }

    [Fact]
    public void BulkTagConversations_PopulatesAndMapsReply()
    {
        Assert.Equal(OmnichannelOpCode.BulkTagConversations, BulkTagConversations.StaticOpCode);
        Guid[] convs = [Guid.CreateVersion7(), Guid.CreateVersion7()];
        Guid[] add = [Guid.CreateVersion7()];
        Guid[] remove = [Guid.CreateVersion7(), Guid.CreateVersion7()];
        using BulkTagConversations req = new();
        SocketSession.PopulateBulkTagConversations(req, convs, add, remove);
        using BulkTagConversations copy = BulkTagConversations.Deserialize(req.Serialize());
        Assert.Equal(convs, copy.ConversationIds);
        Assert.Equal(add, copy.AddTagIds);
        Assert.Equal(remove, copy.RemoveTagIds);

        using BulkTagConversationsReply reply = new() { Status = OpStatus.Invalid, Updated = 4 };
        using BulkTagConversationsReply rc = BulkTagConversationsReply.Deserialize(reply.Serialize());
        Assert.Equal(OmnichannelOpCode.BulkTagConversationsReply, BulkTagConversationsReply.StaticOpCode);
        Assert.Equal(OpStatus.Invalid, rc.Status);
    }

    [Fact]
    public void TagsChangedEvent_MapsTags()
    {
        Guid id = Guid.CreateVersion7();
        using TagsChangedEvent ev = new() { Tags = [new TagWire { TagId = id, Name = "A", ColorArgb = 5, SortOrder = 1 }] };
        using TagsChangedEvent copy = TagsChangedEvent.Deserialize(ev.Serialize());
        OmniTagSnapshot row = Assert.Single(SocketSession.CopyOmniTags(copy.Tags));
        Assert.Equal(new OmniTagSnapshot(id, "A", 5, 1, false), row);
    }
}
