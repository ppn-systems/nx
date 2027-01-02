// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Messages;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Omnichannel;

public sealed class QuickRepliesScreenTests
{
    private static readonly Guid s_file = Guid.CreateVersion7();
    private static readonly QuickReplySnapshot s_fees = new(
        Guid.CreateVersion7(), QuickReplyScope.Organization, Guid.Empty, "hocphi", "Học phí", "Dòng một\nDòng hai", false, 2, 100, [s_file]);

    private static readonly QuickReplySnapshot s_mine = new(
        Guid.CreateVersion7(), QuickReplyScope.Personal, Guid.CreateVersion7(), "rieng", "Riêng của tôi", "bí mật", false, 0, 100, []);

    private sealed class Fake
    {
        public IQuickReplySocketClient Client { get; } = Substitute.For<IQuickReplySocketClient>();

        public Action<QuickReplyScope>? Push { get; private set; }

        public IDisposable Subscription { get; } = Substitute.For<IDisposable>();

        public QuickReplySnapshot? Sent { get; private set; }

        public Fake(params QuickReplySnapshot[] replies)
        {
            this.Returns(replies);
            _ = this.Client.SubscribeQuickRepliesChanged(Arg.Do<Action<QuickReplyScope>>(cb => this.Push = cb)).Returns(this.Subscription);
            this.Answers(OpStatus.Ok);
            _ = this.Client.DeleteQuickReplyTemplateAsync(default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        }

        public void Returns(params QuickReplySnapshot[] replies)
            => _ = this.Client.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListQuickRepliesOutcome(OpStatus.Ok, replies)));

        public void Answers(OpStatus status)
            => _ = this.Client.UpsertQuickReplyTemplateAsync(Arg.Do<QuickReplySnapshot>(s => this.Sent = s), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new UpsertQuickReplyTemplateOutcome(status, Guid.Empty)));
    }

    private static async Task<(QuickRepliesScreen Screen, Fake Fake)> LoadAsync(params string[] permissions)
    {
        Fake fake = new(s_fees, s_mine);
        using QuickRepliesScreen screen = new(() => fake.Client, new PermissionSet(permissions.Length == 0 ? ["*"] : permissions).Has);
        await screen.LoadAsync().ConfigureAwait(true);
        return (screen, fake);
    }

    [Fact]
    public void Draft_ShortCode_FollowsTheTitle_UntilItIsEdited()
    {
        QuickReplyDraft draft = new() { Title = "Học phí tháng 9" };
        Assert.Equal("hoc-phi-thang-9", draft.Shortcut);
        draft.Title = "Lịch khai giảng";
        Assert.Equal("lich-khai-giang", draft.Shortcut);

        draft.Shortcut = "lich";
        draft.Title = "Lịch nghỉ";

        Assert.Equal("lich", draft.Shortcut);
    }

    [Fact]
    public async Task Load_DropsPersonalReplies_FromListSearchAndCount()
    {
        (QuickRepliesScreen screen, _) = await LoadAsync();

        Assert.Equal([s_fees], screen.All);
        screen.Query = "rieng";
        Assert.Empty(screen.Visible);
    }

    [Theory]
    [InlineData("hoc phi")]
    [InlineData("/HOCPHI")]
    [InlineData("dong hai")]
    public async Task Search_IgnoresAccentsAndCase(string query)
    {
        (QuickRepliesScreen screen, _) = await LoadAsync();

        screen.Query = query;

        Assert.Equal([s_fees], screen.Visible);
    }

    [Theory]
    [InlineData(AdminPermissions.ConversationRead, false)]
    [InlineData(AdminPermissions.QuickReplyManage, true)]
    public async Task CanManage_FollowsTheManageRight(string permission, bool expected)
    {
        (QuickRepliesScreen screen, _) = await LoadAsync(permission);

        Assert.Equal(expected, screen.CanManage);
    }

    [Fact]
    public async Task Load_RefusedOrFailed_IsExplained()
    {
        Fake fake = new();
        _ = fake.Client.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(
            static _ => Task.FromResult(new ListQuickRepliesOutcome(OpStatus.Forbidden, [])),
            static _ => throw new IOException("gone"));
        using QuickRepliesScreen screen = new(() => fake.Client, static _ => true);

        await screen.LoadAsync();
        Assert.Equal("Error_Forbidden", screen.ListErrorKey);
        await screen.LoadAsync();
        Assert.Equal("Error_Network", screen.ListErrorKey);
    }

    [Fact]
    public async Task Save_EditKeepsAttachmentsAndSendsSharedScope()
    {
        (QuickRepliesScreen screen, Fake fake) = await LoadAsync();
        screen.OpenEdit(s_fees);
        screen.Draft!.Shortcut = " /HocPhi2 ";
        screen.Draft.Body = "a\n\nb";
        screen.Draft.SortOrder = 7;

        Assert.True(await screen.SaveAsync());

        Assert.NotNull(fake.Sent);
        Assert.Equal(s_fees.Id, fake.Sent.Id);
        Assert.Equal(QuickReplyScope.Organization, fake.Sent.Scope);
        Assert.Equal("hocphi2", fake.Sent.Shortcut);
        Assert.Equal("a\n\nb", fake.Sent.Body);
        Assert.Equal(7, fake.Sent.SortOrder);
        Assert.Equal([s_file], fake.Sent.AttachmentObjectIds);
        Assert.Null(screen.Draft);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Save_Edit_SendsBackTheStoredSendAtOnceMark(bool stored)
    {
        (QuickRepliesScreen screen, Fake fake) = await LoadAsync();
        screen.OpenEdit(s_fees with { SendImmediately = stored });

        Assert.True(await screen.SaveAsync());

        Assert.Equal(stored, fake.Sent?.SendImmediately);
    }

    [Fact]
    public async Task Save_NewReply_NeverAsksToBeSentAtOnce()
    {
        (QuickRepliesScreen screen, Fake fake) = await LoadAsync();
        screen.OpenCreate();
        (screen.Draft!.Shortcut, screen.Draft.Title, screen.Draft.Body) = ("a", "b", "c");

        Assert.True(await screen.SaveAsync());

        Assert.False(fake.Sent?.SendImmediately);
    }

    [Theory]
    [InlineData("học phí", "T", "x", "QuickReplies_Error_Shortcut")]
    [InlineData("", "T", "x", "QuickReplies_Error_Shortcut")]
    [InlineData("ok", " ", "x", "QuickReplies_Error_Title")]
    [InlineData("ok", "123456789012345678901234567890123456789012345678901234567890123456789012345678901", "x", "QuickReplies_Error_Title")]
    [InlineData("ok", "T", "  ", "QuickReplies_Error_Body")]
    [InlineData("ok", "T", "Chào {{ten}}", "QuickReplies_Error_Placeholder")]
    public async Task Save_InvalidInput_IsExplainedWithoutARequest(string shortcut, string title, string body, string key)
    {
        (QuickRepliesScreen screen, Fake fake) = await LoadAsync();
        screen.OpenCreate();
        (screen.Draft!.Shortcut, screen.Draft.Title, screen.Draft.Body) = (shortcut, title, body);

        Assert.False(await screen.SaveAsync());

        Assert.Equal(key, screen.EditorErrorKey);
        Assert.Equal(body, screen.Draft.Body);
        Assert.Null(fake.Sent);
    }

    [Fact]
    public async Task Save_EveryServerPlaceholder_IsAccepted()
    {
        (QuickRepliesScreen screen, Fake fake) = await LoadAsync();
        screen.OpenCreate();
        (screen.Draft!.Shortcut, screen.Draft.Title, screen.Draft.Body) = ("chao", "Chào", string.Join(' ', QuickRepliesScreen.PlaceholderTexts.Select(static p => p.Token)));

        Assert.True(await screen.SaveAsync());

        Assert.Equal(string.Join(' ', QuickRepliesScreen.PlaceholderTexts.Select(static p => p.Token)), fake.Sent?.Body);
    }

    [Fact]
    public async Task Save_AgreesWithTheServerAboutBraces()
    {
        // Every text of up to seven pieces, "{{{contact.name}}}" among them.
        string[] pieces = ["{", "}", "contact.name", "x"];
        List<string> bodies = [];
        List<string> level = [string.Empty];
        for (int length = 1; length <= 7; length++)
        {
            level = [.. level.SelectMany(prefix => pieces.Select(piece => prefix + piece))];
            bodies.AddRange(level);
        }

        (QuickRepliesScreen screen, _) = await LoadAsync();
        List<string> disagreements = [];
        foreach (string body in bodies)
        {
            screen.OpenCreate();
            (screen.Draft!.Shortcut, screen.Draft.Title, screen.Draft.Body) = ("a", "b", body);
            if (await screen.SaveAsync() != QuickReplyRules.TryValidate(body, out _))
            {
                disagreements.Add(body);
            }
        }

        Assert.Contains("{{{contact.name}}}", bodies);
        Assert.Empty(disagreements);
    }

    [Fact]
    public async Task Save_NewReplyAtTheLimit_IsExplainedWithoutARequest()
    {
        Fake fake = new([.. Enumerable.Range(0, QuickRepliesScreen.MaxShared).Select(i => s_fees with { Id = Guid.CreateVersion7() })]);
        using QuickRepliesScreen screen = new(() => fake.Client, static _ => true);
        await screen.LoadAsync();
        screen.OpenCreate();
        (screen.Draft!.Shortcut, screen.Draft.Title, screen.Draft.Body) = ("a", "b", "c");

        Assert.False(await screen.SaveAsync());

        Assert.Equal("QuickReplies_Error_Limit", screen.EditorErrorKey);
        Assert.Null(fake.Sent);
    }

    [Theory]
    [InlineData(OpStatus.Conflict, "QuickReplies_Error_Duplicate")]
    [InlineData(OpStatus.Invalid, "QuickReplies_Error_Invalid")]
    [InlineData(OpStatus.Forbidden, "Error_Forbidden")]
    public async Task Save_Refused_ExplainsAndKeepsTheText(OpStatus status, string key)
    {
        (QuickRepliesScreen screen, Fake fake) = await LoadAsync();
        fake.Answers(status);
        screen.OpenEdit(s_fees);
        screen.Draft!.Body = "vừa gõ";

        Assert.False(await screen.SaveAsync());

        Assert.Equal(key, screen.EditorErrorKey);
        Assert.Equal(status == OpStatus.Conflict ? FormField.Shortcut : FormField.None, screen.FieldInError);
        Assert.Equal("vừa gõ", screen.Draft?.Body);
    }

    [Fact]
    public async Task RemoteChange_IsAnnouncedAndNotOverwrittenUntilChosen()
    {
        (QuickRepliesScreen screen, Fake fake) = await LoadAsync();
        screen.OpenEdit(s_fees);
        screen.Draft!.Body = "của tôi";
        fake.Returns(s_fees with { Body = "của người khác", UpdatedAtUnixMs = 200 });

        fake.Push!(QuickReplyScope.Organization);

        Assert.True(screen.ChangedElsewhere);
        Assert.Equal("của tôi", screen.Draft.Body);
        Assert.False(await screen.SaveAsync());
        Assert.Null(fake.Sent);
        screen.KeepMine();
        Assert.True(await screen.SaveAsync());
        Assert.Equal("của tôi", fake.Sent?.Body);
    }

    [Fact]
    public async Task RemoteDelete_KeepsTheTextAndCanSaveItAsNewWithoutFiles()
    {
        (QuickRepliesScreen screen, Fake fake) = await LoadAsync();
        screen.OpenEdit(s_fees);
        fake.Returns();

        fake.Push!(QuickReplyScope.Organization);

        Assert.True(screen.DeletedElsewhere);
        Assert.False(await screen.SaveAsync());
        screen.KeepMine();
        Assert.True(await screen.SaveAsync());
        Assert.Equal(Guid.Empty, fake.Sent?.Id);
        Assert.Empty(fake.Sent!.AttachmentObjectIds);
        Assert.Equal(s_fees.Body, fake.Sent.Body);
    }

    [Fact]
    public async Task Hints_PersonalOnesAreIgnored_AndABurstBecomesOneMoreList()
    {
        (QuickRepliesScreen screen, Fake fake) = await LoadAsync();
        fake.Push!(QuickReplyScope.Personal);
        _ = await fake.Client.Received(1).ListQuickRepliesAsync(Arg.Any<CancellationToken>());
        TaskCompletionSource<ListQuickRepliesOutcome> pending = new();
        _ = fake.Client.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(pending.Task);
        TaskCompletionSource done = new();
        int changes = 0;
        screen.Changed += () =>
        {
            if (++changes == 2)
            {
                done.SetResult();
            }
        };

        for (int i = 0; i < 5; i++)
        {
            fake.Push(QuickReplyScope.Organization);
        }

        pending.SetResult(new ListQuickRepliesOutcome(OpStatus.Ok, [s_fees]));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));

        _ = await fake.Client.Received(3).ListQuickRepliesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reconnect_ListsOnTheNewClientAndDropsTheOldSubscription()
    {
        Fake first = new(s_fees);
        Fake second = new(s_fees with { UpdatedAtUnixMs = 200 });
        Fake current = first;
        using QuickRepliesScreen screen = new(() => current.Client, static _ => true);
        await screen.LoadAsync();
        screen.OpenEdit(s_fees);

        current = second;
        await screen.LoadAsync();

        first.Subscription.Received(1).Dispose();
        _ = await second.Client.Received(1).ListQuickRepliesAsync(Arg.Any<CancellationToken>());
        Assert.True(screen.ChangedElsewhere);
    }

    [Fact]
    public async Task Delete_AsksFirst_AnnouncesAChange_AndRemovesTheRow()
    {
        (QuickRepliesScreen screen, Fake fake) = await LoadAsync();
        screen.RequestDelete(s_fees);
        _ = await fake.Client.DidNotReceiveWithAnyArgs().DeleteQuickReplyTemplateAsync(default, default);
        fake.Returns(s_fees with { UpdatedAtUnixMs = 200 });
        fake.Push!(QuickReplyScope.Organization);
        Assert.True(screen.PendingDeleteChanged);
        _ = fake.Client.DeleteQuickReplyTemplateAsync(default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Forbidden), Task.FromResult(OpStatus.Ok));

        Assert.False(await screen.ConfirmDeleteAsync());
        Assert.Equal("Error_Forbidden", screen.DeleteErrorKey);
        Assert.True(await screen.ConfirmDeleteAsync());

        Assert.Empty(screen.All);
        _ = await fake.Client.Received(2).DeleteQuickReplyTemplateAsync(s_fees.Id, Arg.Any<CancellationToken>());
    }
}
