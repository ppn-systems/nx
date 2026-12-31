// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nx.UI.Core.Rooms;
using Nx.UI.ViewModels.Workspace.Pictures;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>A reload keeps a changed fact only if it is told apart, so a new room property has to be listed there.</summary>
public sealed class RoomReloadFactsTests
{
    // Combined with the loaded list by their own rules.
    private static readonly string[] s_counted =
    [
        nameof(ConversationRoomItem.RoomId),
        nameof(ConversationRoomItem.LastSeq),
        nameof(ConversationRoomItem.LastReadSeq),
        nameof(ConversationRoomItem.UnreadCount),
        nameof(ConversationRoomItem.MentionCount),
        nameof(ConversationRoomItem.LastMessageSeq),
        nameof(ConversationRoomItem.LastMessageExpiresAtUtc),
        nameof(ConversationRoomItem.LastMessageSenderId),
        nameof(ConversationRoomItem.IsLastMessageSenderErased),
        nameof(ConversationRoomItem.LastMessagePreview),
        nameof(ConversationRoomItem.IsLastMessageFileRemoved),
        nameof(ConversationRoomItem.LastMessageSenderPrefix),
        nameof(ConversationRoomItem.LastActivityAtUtc),
    ];

    [Fact]
    public void EveryOtherPropertyOfARoom_IsSeenWhenItChanges()
    {
        Type facts = typeof(AvatarBytesHydrator).Assembly.GetType("Nx.UI.ViewModels.Workspace.State.RoomFacts", throwOnError: true)!;
        MethodInfo changed = facts.GetMethod("Changed")!;
        List<string> missed = [];
        ulong all = 0;
        foreach (PropertyInfo property in typeof(ConversationRoomItem).GetProperties().Where(p => p.CanWrite && !s_counted.Contains(p.Name)))
        {
            ConversationRoomItem before = Blank();
            ConversationRoomItem after = Blank();
            property.SetValue(after, Different(property.PropertyType, property.GetValue(before)));
            ulong bits = (ulong)changed.Invoke(null, [before, after])!;
            if (bits == 0 || (all & bits) != 0)
            {
                missed.Add(property.Name);
            }

            all |= bits;
        }

        Assert.Empty(missed);
    }

    [Fact]
    public void EveryOtherPropertyOfARoom_IsTheOneTakenForItsBit()
    {
        Type facts = typeof(AvatarBytesHydrator).Assembly.GetType("Nx.UI.ViewModels.Workspace.State.RoomFacts", throwOnError: true)!;
        MethodInfo changed = facts.GetMethod("Changed")!;
        MethodInfo take = facts.GetMethod("Take")!;
        PropertyInfo[] properties = [.. typeof(ConversationRoomItem).GetProperties().Where(p => p.CanWrite && !s_counted.Contains(p.Name))];

        // A source that differs in every fact, so that taking a wrong one shows.
        ConversationRoomItem source = Blank();
        foreach (PropertyInfo property in properties)
        {
            property.SetValue(source, Different(property.PropertyType, property.GetValue(source)));
        }

        List<string> wrong = [];
        foreach (PropertyInfo property in properties)
        {
            ConversationRoomItem expected = Blank();
            property.SetValue(expected, property.GetValue(source));
            object bits = changed.Invoke(null, [Blank(), expected])!;
            if (!expected.Equals(take.Invoke(null, [Blank(), source, bits])))
            {
                wrong.Add(property.Name);
            }
        }

        Assert.Empty(wrong);
    }

    private static ConversationRoomItem Blank()
        => new() { RoomId = Guid.Empty, Section = default, Kind = default, Title = string.Empty };

    private static object Different(Type type, object? value)
    {
        Type kind = Nullable.GetUnderlyingType(type) ?? type;
        if (kind == typeof(string))
        {
            return value + "x";
        }

        if (kind == typeof(Guid))
        {
            return Guid.NewGuid();
        }

        if (kind == typeof(bool))
        {
            return !(bool)(value ?? false);
        }

        if (kind.IsEnum)
        {
            return Enum.ToObject(kind, Convert.ToInt64(value ?? 0, null) + 1);
        }

        if (kind == typeof(int))
        {
            return (int)(value ?? 0) + 1;
        }

        if (kind == typeof(DateTimeOffset))
        {
            return DateTimeOffset.UnixEpoch.AddDays(1);
        }

        return kind == typeof(byte[]) ? new byte[] { 1 } : new List<Guid> { Guid.NewGuid() };
    }
}
