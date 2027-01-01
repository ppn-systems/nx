// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Composer.Suggestions;
using Xunit;

namespace Nx.UI.Tests.Composer.Suggestions;

public sealed class ChannelMentionPickerViewModelTests
{
    private static readonly Guid s_conversation = Guid.Parse("01930000-0000-7000-8000-0000000b0001");
    private static readonly DateTimeOffset s_now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private sealed class FakeClient : IGroupParticipantClient
    {
        public List<(Guid Id, CancellationToken Token, TaskCompletionSource<GroupParticipantList> Result)> Calls { get; } = [];

        public GroupParticipantList? Immediate { get; set; }

        public Exception? Throw { get; set; }

        public int CallCount => this.Calls.Count;

        public Task<GroupParticipantList> GetAsync(Guid conversationId, CancellationToken ct = default)
        {
            if (this.Throw is not null)
            {
                this.Calls.Add((conversationId, ct, new TaskCompletionSource<GroupParticipantList>()));
                throw this.Throw;
            }

            TaskCompletionSource<GroupParticipantList> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            this.Calls.Add((conversationId, ct, tcs));
            if (this.Immediate is not null)
            {
                tcs.SetResult(this.Immediate);
            }

            return tcs.Task;
        }
    }

    private sealed class Rig
    {
        public Rig(FakeClient client, ChannelKind kind = ChannelKind.ZaloPersonal, bool group = true)
        {
            this.Client = client;
            this.Room = new ConversationRoomItem
            {
                RoomId = s_conversation,
                Section = WorkspaceSection.Omnichannel,
                Kind = group ? ConversationKind.ExternalCustomer : ConversationKind.Direct,
                Title = "Nhóm",
                ExternalChannel = kind,
                IsGroup = group,
            };
            this.Picker = new ChannelMentionPickerViewModel(client, new LocalizationService(), () => this.Room, () => this.Allowed);
            this.Picker.SetConversation(s_conversation);
        }

        public FakeClient Client { get; }

        public ConversationRoomItem Room { get; set; }

        public bool Allowed { get; set; } = true;

        public ComposerMentionDraft Draft { get; } = new();

        public ChannelMentionPickerViewModel Picker { get; }

        public void Type(string text) => this.Picker.Update(text, text.Length, this.Draft);
    }

    private static GroupParticipantList List(bool truncated, int total, params (string Id, string Name, int Age)[] people)
    {
        List<GroupParticipantItem> items = [];
        foreach ((string id, string name, int age) in people)
        {
            items.Add(new GroupParticipantItem(id, name, s_now.AddMinutes(-age)));
        }

        return new GroupParticipantList(OpStatus.Ok, total, truncated, items);
    }

    private static Rig Loaded(params (string Id, string Name, int Age)[] people)
    {
        FakeClient client = new() { Immediate = List(false, people.Length, people) };
        return new Rig(client);
    }

    [Fact]
    public void Update_OnAtAtStartOrAfterWhitespace_Opens_AndMidWordAtDoesNot()
    {
        Rig rig = Loaded(("u1", "Lan", 1));

        rig.Type("@");
        Assert.True(rig.Picker.IsOpen);
        Assert.Equal(0, rig.Picker.AtIndex);

        rig.Type("xin @L");
        Assert.True(rig.Picker.IsOpen);
        Assert.Equal(4, rig.Picker.AtIndex);
        Assert.Equal("L", rig.Picker.Query);

        rig.Type("mail@L");
        Assert.False(rig.Picker.IsOpen);

        rig.Type("a\n@b c");
        Assert.True(rig.Picker.IsOpen);
        rig.Type("@b\nc");
        Assert.False(rig.Picker.IsOpen);
        rig.Type("@" + new string('x', 31));
        Assert.False(rig.Picker.IsOpen);
    }

    [Fact]
    public void Query_IsUnaccented_NguyenMatchesNguyễn_DinhMatchesĐinh()
    {
        Rig rig = Loaded(("uid-1", "Nguyễn Lan", 1), ("uid-2", "Đinh Hoa", 2), ("uid-3", "Trần Bình", 3));

        rig.Type("@nguyen");
        Assert.True(rig.Picker.IsOpen);
        Assert.Equal("Nguyễn Lan", Assert.Single(rig.Picker.Candidates).DisplayName);

        rig.Type("@dinh");
        Assert.Equal("Đinh Hoa", Assert.Single(rig.Picker.Candidates).DisplayName);
    }

    [Fact]
    public void Ranking_PrefixBeforeWordStart_ThenMostRecent()
    {
        Rig rig = Loaded(("u1", "Bình An", 1), ("u2", "An Khang", 9), ("u3", "An Bảo", 3), ("u4", "Hoa", 0));

        rig.Type("@an");

        Assert.Equal(["An Bảo", "An Khang", "Bình An"], [.. rig.Picker.Candidates.Select(c => c.DisplayName)]);
        Assert.Equal(0, rig.Picker.SelectedIndex);

        rig.Type("@");
        Assert.Equal("Hoa", rig.Picker.Candidates[0].DisplayName);
    }

    [Fact]
    public void NoAllRowIsEverOffered()
    {
        Rig rig = Loaded(("u1", "Lan", 1), ("u2", "Hoa", 2));

        rig.Type("@all");
        Assert.True(rig.Picker.IsOpen);
        Assert.Empty(rig.Picker.Candidates);
        Assert.True(rig.Picker.IsEmpty);

        rig.Type("@");
        Assert.DoesNotContain(rig.Picker.Candidates, c => string.Equals(c.DisplayName, "all", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, rig.Picker.Candidates.Count);
    }

    [Fact]
    public void LoadsOnceLazily_AndNotWhenTheDetailsAreClosed()
    {
        Rig rig = Loaded(("u1", "Lan", 1));
        Assert.Equal(0, rig.Client.CallCount);

        rig.Type("hello");
        Assert.Equal(0, rig.Client.CallCount);

        rig.Type("@");
        rig.Type("@L");
        rig.Picker.Close();
        rig.Type("x @");
        Assert.Equal(1, rig.Client.CallCount);
        Assert.Equal(s_conversation, rig.Client.Calls[0].Id);
    }

    [Fact]
    public void TruncatedList_ShowsTheRowsItHas_AndFlagsPartial()
    {
        FakeClient client = new() { Immediate = List(true, 300, ("u1", "Lan", 1), ("u2", "Hoa", 2)) };
        Rig rig = new(client);

        rig.Type("@");

        Assert.Equal(2, rig.Picker.Candidates.Count);
        Assert.True(rig.Picker.IsPartial);
        Assert.False(rig.Picker.HasError);
    }

    [Fact]
    public void FaultOrException_SetsHasError_AndRetriesOnNextOpen()
    {
        FakeClient client = new() { Immediate = new GroupParticipantList(OpStatus.Fault, 0, false, []) };
        Rig rig = new(client);

        rig.Type("@");
        Assert.True(rig.Picker.HasError);
        Assert.Equal(1, client.CallCount);

        rig.Type("@a");
        Assert.Equal(1, client.CallCount);

        rig.Type("hi");
        Assert.False(rig.Picker.IsOpen);
        client.Immediate = List(false, 1, ("u1", "An", 1));
        rig.Type("hi @");
        Assert.Equal(2, client.CallCount);
        Assert.False(rig.Picker.HasError);
        _ = Assert.Single(rig.Picker.Candidates);

        FakeClient throwing = new() { Throw = new InvalidOperationException("boom") };
        Rig second = new(throwing);
        second.Type("@");
        Assert.True(second.Picker.HasError);
        Assert.False(second.Picker.IsLoading);
    }

    [Fact]
    public void SwitchingConversation_CancelsTheLoadAndDropsTheNames()
    {
        FakeClient client = new();
        Rig rig = new(client);

        rig.Type("@");
        Assert.True(rig.Picker.IsLoading);
        CancellationToken token = client.Calls[0].Token;

        rig.Picker.SetConversation(Guid.Empty);

        Assert.True(token.IsCancellationRequested);
        Assert.False(rig.Picker.IsOpen);
        Assert.False(rig.Picker.IsLoading);
        client.Calls[0].Result.SetResult(List(false, 1, ("u1", "Lan", 1)));
        Assert.Empty(rig.Picker.Candidates);

        rig.Picker.SetConversation(s_conversation);
        rig.Type("@");
        Assert.Empty(rig.Picker.Candidates);
        Assert.Equal(2, client.CallCount);
    }

    [Fact]
    public void UnavailableForAFacebookGroup_ForNote_ForQuote()
    {
        foreach (ChannelKind kind in Enum.GetValues<ChannelKind>())
        {
            if (ChannelCapabilitiesTable.For(kind).Mentions)
            {
                continue;
            }

            Rig lacking = new(new FakeClient { Immediate = List(false, 1, ("u1", "Lan", 1)) }, kind);
            lacking.Type("@");
            Assert.False(lacking.Picker.IsOpen);
        }

        Rig direct = new(new FakeClient { Immediate = List(false, 1, ("u1", "Lan", 1)) }, group: false);
        direct.Type("@");
        Assert.False(direct.Picker.IsOpen);

        Rig state = Loaded(("u1", "Lan", 1));
        state.Allowed = false;
        state.Type("@");
        Assert.False(state.Picker.IsOpen);
        state.Allowed = true;
        state.Type("@");
        Assert.True(state.Picker.IsOpen);
        state.Allowed = false;
        state.Type("@L");
        Assert.False(state.Picker.IsOpen);
    }

    [Fact]
    public void MoveNextAndPrevious_Wrap()
    {
        Rig rig = Loaded(("u1", "Lan", 1), ("u2", "Hoa", 2), ("u3", "Mai", 3));
        rig.Type("@");

        Assert.Equal(0, rig.Picker.SelectedIndex);
        rig.Picker.MovePrevious();
        Assert.Equal(2, rig.Picker.SelectedIndex);
        rig.Picker.MoveNext();
        Assert.Equal(0, rig.Picker.SelectedIndex);
        rig.Picker.MoveNext();
        Assert.Equal(1, rig.Picker.SelectedIndex);
    }

    [Fact]
    public void Escape_ClosesAndDoesNotReopenForTheSameAt()
    {
        Rig rig = Loaded(("u1", "Lan", 1));
        rig.Type("@L");
        Assert.True(rig.Picker.IsOpen);

        rig.Picker.Close();
        Assert.False(rig.Picker.IsOpen);

        rig.Type("@L");
        Assert.False(rig.Picker.IsOpen);

        rig.Type("@La");
        Assert.True(rig.Picker.IsOpen);

        rig.Picker.Close();
        rig.Type("@La @");
        Assert.True(rig.Picker.IsOpen);
        Assert.Equal(4, rig.Picker.AtIndex);
    }

    [Fact]
    public void TryAccept_ReturnsTheNewTextAndCaret_AndRecordsTheSpan()
    {
        Rig rig = Loaded(("uid-1", "Nguyễn Lan", 1));
        rig.Type("@nguyen");

        Assert.True(rig.Picker.TryAccept("@nguyen", rig.Draft, out string text, out int caret));

        Assert.Equal("@Nguyễn Lan ", text);
        Assert.Equal(text.Length, caret);
        Assert.False(rig.Picker.IsOpen);
        Assert.Equal(1, rig.Draft.Count);
        ChannelMentionWire wire = Assert.Single(rig.Draft.Resolve(text));
        Assert.Equal("uid-1", wire.ProviderUserId);
        Assert.Equal(0, wire.Offset);
        Assert.Equal(11, wire.Length);

        rig.Picker.Update(text, caret, rig.Draft);
        Assert.False(rig.Picker.IsOpen);
        Assert.False(rig.Picker.TryAccept(text, rig.Draft, out _, out _));
    }

    [Fact]
    public void Composition_SuspendsUpdate_AndRefusesAccept()
    {
        Rig rig = Loaded(("u1", "Lan", 1), ("u2", "Hoa", 2));
        rig.Type("@");
        Assert.True(rig.Picker.IsOpen);
        string query = rig.Picker.Query;

        rig.Picker.IsComposing = true;
        rig.Picker.Update("@H", 2, rig.Draft);
        Assert.True(rig.Picker.IsOpen);
        Assert.Equal(query, rig.Picker.Query);
        Assert.Equal(2, rig.Picker.Candidates.Count);
        Assert.False(rig.Picker.TryAccept("@", rig.Draft, out string text, out _));
        Assert.Equal("@", text);
        Assert.Equal(0, rig.Draft.Count);

        rig.Picker.Update("hello", 5, rig.Draft);
        Assert.True(rig.Picker.IsOpen);

        rig.Picker.IsComposing = false;
        rig.Picker.Update("@H", 2, rig.Draft);
        Assert.Equal("H", rig.Picker.Query);
        _ = Assert.Single(rig.Picker.Candidates);
    }

    [Fact]
    public void LimitReached_ClosesThePickerAndShowsTheLimitText()
    {
        Rig rig = Loaded(("u1", "Lan", 1));
        string body = string.Empty;
        for (int i = 0; i < ComposerLimits.MaxChannelMentions; i++)
        {
            string typed = body + "@";
            rig.Draft.OnTextChanged(typed);
            Assert.True(rig.Draft.TryPick(typed, body.Length, typed.Length, "p" + i, "N" + i, out body, out _));
        }

        rig.Type(body + "@");

        Assert.False(rig.Picker.IsOpen);
        Assert.True(rig.Picker.LimitReached);
        Assert.Contains(ComposerLimits.MaxChannelMentions.ToString(System.Globalization.CultureInfo.InvariantCulture), rig.Picker.LimitText, StringComparison.Ordinal);
    }
}
