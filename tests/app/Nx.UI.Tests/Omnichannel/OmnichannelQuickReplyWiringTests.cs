// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class OmnichannelQuickReplyWiringTests
{
    private static readonly Guid s_personalId = Guid.Parse("01930000-0000-7000-8000-00000000f501");
    private static readonly Guid s_organizationId = Guid.Parse("01930000-0000-7000-8000-00000000f502");

    private static readonly QuickReplyTemplate s_personal = new(s_personalId, QuickReplyScope.Personal, "/chao", "Chào", "Xin chào", true);
    private static readonly QuickReplyTemplate s_organization = new(s_organizationId, QuickReplyScope.Organization, "/gia", "Giá", "Bảng giá", false);

    private static OmnichannelPermissionSet Perms(params string[] nodes) => OmnichannelPermissionSet.Create(nodes);

    [Fact]
    public async Task Load_ReturnsServerRepliesAndNotLocalState()
    {
        Guid id = Guid.CreateVersion7();
        ChannelSessionFixture first = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (first.ConfigureAwait(true))
        {
            _ = first.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(
                OpStatus.Ok,
                [new QuickReplySnapshot(id, QuickReplyScope.Organization, Guid.Empty, "/gia", "Giá", "Bảng giá", false, 0, 0, [])]));

            IReadOnlyList<QuickReplyTemplate> loaded = (await first.Session.LoadQuickRepliesAsync().ConfigureAwait(true)).Templates;

            QuickReplyTemplate template = Assert.Single(loaded);
            Assert.Equal(id, template.Id);
            Assert.Equal(QuickReplyScope.Organization, template.Scope);
            Assert.Equal("/gia", template.Shortcut);
            Assert.Equal("Bảng giá", template.Content);
            _ = await first.Socket.QuickReplies.Received(1).ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }

        // A second session only sees what its own (fake) socket returns: nothing is kept locally.
        ChannelSessionFixture second = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (second.ConfigureAwait(true))
        {
            _ = second.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, []));
            Assert.Empty((await second.Session.LoadQuickRepliesAsync().ConfigureAwait(true)).Templates);
        }
    }

    [Fact]
    public async Task Load_WithoutRead_NeverCallsServer()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create();
        await using (f.ConfigureAwait(true))
        {
            Assert.Empty((await f.Session.LoadQuickRepliesAsync().ConfigureAwait(true)).Templates);
            _ = await f.Socket.QuickReplies.DidNotReceive().ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Load_ServerFails_ReturnsStatusAndWorkspaceShowsLoadFailedLine()
    {
        LocalizationService loc = new();
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Fault, []));
            LoadQuickRepliesResult result = await f.Session.LoadQuickRepliesAsync().ConfigureAwait(true);
            Assert.Equal(OpStatus.Fault, result.Status);
            Assert.Empty(result.Templates);
        }

        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Fault, [])));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Empty(vm.MessageComposer.DrawerQuickReplies);
            Assert.Equal(loc.OmnichannelLoadFailed, vm.CustomerInfo.OmnichannelErrorText);
        }
    }

    [Fact]
    public async Task Upsert_Edit_EchoesTopicAttachmentsAndRelists()
    {
        Guid attachment = Guid.CreateVersion7();
        QuickReplySnapshot loaded = new(s_personalId, QuickReplyScope.Personal, ChannelSessionFixture.Me, "/chao", "Chào", "Xin chào", true, 4, 9, [attachment]);
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, [loaded]));
            _ = f.Socket.QuickReplies.UpsertQuickReplyTemplateAsync(Arg.Any<QuickReplySnapshot>(), Arg.Any<CancellationToken>())
                .Returns(new UpsertQuickReplyTemplateOutcome(OpStatus.Ok, s_personalId));
            _ = await f.Session.LoadQuickRepliesAsync().ConfigureAwait(true);

            (OpStatus status, IReadOnlyList<QuickReplyTemplate> templates) = await f.Session
                .UpsertQuickReplyAsync(s_personalId, QuickReplyScope.Personal, "Chao", " Chào mới ", " Nội dung ")
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            _ = Assert.Single(templates);
            _ = await f.Socket.QuickReplies.Received(1).UpsertQuickReplyTemplateAsync(
                Arg.Is<QuickReplySnapshot>(d =>
                    d.Id == s_personalId
                    && d.Scope == QuickReplyScope.Personal
                    && d.Shortcut == "/chao"
                    && d.Title == "Chào mới"
                    && d.Body == "Nội dung"
                    && d.SendImmediately
                    && d.SortOrder == 4
                    && d.AttachmentObjectIds.SequenceEqual(new[] { attachment })),
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await f.Socket.QuickReplies.Received(2).ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task UpsertAndDelete_RelistFails_KeepMutationInsteadOfStaleList()
    {
        QuickReplySnapshot existing = new(s_personalId, QuickReplyScope.Personal, ChannelSessionFixture.Me, "/chao", "Chào", "x", false, 0, 0, []);
        Guid created = Guid.CreateVersion7();
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(
                new ListQuickRepliesOutcome(OpStatus.Ok, [existing]),
                new ListQuickRepliesOutcome(OpStatus.Fault, []),
                new ListQuickRepliesOutcome(OpStatus.Fault, []));
            _ = f.Socket.QuickReplies.UpsertQuickReplyTemplateAsync(Arg.Any<QuickReplySnapshot>(), Arg.Any<CancellationToken>())
                .Returns(new UpsertQuickReplyTemplateOutcome(OpStatus.Ok, created));
            _ = f.Socket.QuickReplies.DeleteQuickReplyTemplateAsync(s_personalId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            _ = await f.Session.LoadQuickRepliesAsync().ConfigureAwait(true);

            (OpStatus status, IReadOnlyList<QuickReplyTemplate> after) = await f.Session
                .UpsertQuickReplyAsync(Guid.Empty, QuickReplyScope.Personal, "/moi", "Mới", "n").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Contains(after, q => q.Id == created && q.Shortcut == "/moi");
            Assert.Contains(after, q => q.Id == s_personalId);

            (_, IReadOnlyList<QuickReplyTemplate> afterDelete) = await f.Session.DeleteQuickReplyAsync(s_personalId).ConfigureAwait(true);

            Assert.DoesNotContain(afterDelete, q => q.Id == s_personalId);
            Assert.Contains(afterDelete, q => q.Id == created);
        }
    }

    [Theory]
    [InlineData(OpStatus.Conflict)]
    [InlineData(OpStatus.Invalid)]
    [InlineData(OpStatus.Forbidden)]
    public async Task Upsert_ServerRefuses_PassesStatusThroughWithoutRelist(OpStatus refusal)
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.QuickReplies.UpsertQuickReplyTemplateAsync(Arg.Any<QuickReplySnapshot>(), Arg.Any<CancellationToken>())
                .Returns(new UpsertQuickReplyTemplateOutcome(refusal, Guid.Empty));

            (OpStatus status, _) = await f.Session
                .UpsertQuickReplyAsync(Guid.Empty, QuickReplyScope.Personal, "/a", "A", "a")
                .ConfigureAwait(true);

            Assert.Equal(refusal, status);
            _ = await f.Socket.QuickReplies.DidNotReceive().ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Upsert_OrganizationScopeWithoutManage_NeverCallsServer()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            (OpStatus status, _) = await f.Session
                .UpsertQuickReplyAsync(Guid.Empty, QuickReplyScope.Organization, "/a", "A", "a")
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, status);
            _ = await f.Socket.QuickReplies.DidNotReceive().UpsertQuickReplyTemplateAsync(Arg.Any<QuickReplySnapshot>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Delete_SendsIdAndRelists()
    {
        QuickReplySnapshot loaded = new(s_personalId, QuickReplyScope.Personal, ChannelSessionFixture.Me, "/chao", "Chào", "x", false, 0, 0, []);
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, [loaded]));
            _ = f.Socket.QuickReplies.DeleteQuickReplyTemplateAsync(s_personalId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            _ = await f.Session.LoadQuickRepliesAsync().ConfigureAwait(true);

            (OpStatus status, _) = await f.Session.DeleteQuickReplyAsync(s_personalId).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            _ = await f.Socket.QuickReplies.Received(1).DeleteQuickReplyTemplateAsync(s_personalId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task QuickRepliesChangedEvent_RelistsOnceAndRaisesEvent()
    {
        ChannelSessionFixture f = ChannelSessionFixture.Create(OmnichannelPermissions.Read);
        await using (f.ConfigureAwait(true))
        {
            _ = f.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(
                OpStatus.Ok,
                [new QuickReplySnapshot(s_organizationId, QuickReplyScope.Organization, Guid.Empty, "/gia", "Giá", "x", false, 0, 0, [])]));
            TaskCompletionSource<IReadOnlyList<QuickReplyTemplate>> raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Session.QuickRepliesChanged += list => raised.TrySetResult(list);

            f.PushQuickReplies(QuickReplyScope.Organization);

            IReadOnlyList<QuickReplyTemplate> list = await raised.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(s_organizationId, Assert.Single(list).Id);
            _ = await f.Socket.QuickReplies.Received(1).ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Load_OpensWorkspace_FillsDrawerOnce()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All, replies: [s_personal, s_organization]);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Equal(2, vm.MessageComposer.DrawerQuickReplies.Count);
            Assert.Equal(2, vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.Count);
            _ = await session.Received(1).LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Save_Success_ShowsOptimisticallyThenMatchesServerList()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All, replies: [s_personal]);
        TaskCompletionSource<(OpStatus, IReadOnlyList<QuickReplyTemplate>)> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = session.UpsertQuickReplyAsync(
                Arg.Any<Guid>(), Arg.Any<QuickReplyScope>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(gate.Task);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.QuickReplyLibrary.OpenNewQuickReplyEditorCommand.Execute(null);
            vm.MessageComposer.QuickReplyLibrary.QuickReplyShortcutInput = "tam";
            vm.MessageComposer.QuickReplyLibrary.QuickReplyTitleInput = "Tạm";
            vm.MessageComposer.QuickReplyLibrary.QuickReplyContentInput = "Tạm biệt";

            Task save = vm.MessageComposer.QuickReplyLibrary.SaveQuickReplyCommand.ExecuteAsync(null);

            Assert.False(save.IsCompleted);
            Assert.Contains(vm.MessageComposer.DrawerQuickReplies, q => q.Shortcut == "/tam");
            Assert.Contains(vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries, e => e.Shortcut == "/tam");

            QuickReplyTemplate server = new(Guid.CreateVersion7(), QuickReplyScope.Personal, "/tam", "Tạm", "Tạm biệt", true);
            gate.SetResult((OpStatus.Ok, [s_personal, server]));
            await save.ConfigureAwait(true);

            Assert.Equal([s_personal, server], (IReadOnlyList<QuickReplyTemplate>)[.. vm.MessageComposer.DrawerQuickReplies]);
            Assert.False(vm.MessageComposer.QuickReplyLibrary.IsQuickReplyEditorOpen);
            Assert.False(vm.CustomerInfo.HasOmnichannelError);
        }
    }

    [Theory]
    [InlineData(OpStatus.Fault, "OmnichannelErrorGeneric")]
    [InlineData(OpStatus.Conflict, "OmnichannelErrorQuickReplyDuplicate")]
    [InlineData(OpStatus.Invalid, "OmnichannelErrorQuickReplyInvalid")]
    [InlineData(OpStatus.Forbidden, "OmnichannelErrorNoPermission")]
    public async Task Save_ServerFails_RollsBackListAndShowsMappedError(OpStatus failure, string expectedKey)
    {
        LocalizationService loc = new();
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All, replies: [s_personal]);
        _ = session.UpsertQuickReplyAsync(
                Arg.Any<Guid>(), Arg.Any<QuickReplyScope>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((failure, [s_personal])));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            QuickReplyTemplate[] before = [.. vm.MessageComposer.DrawerQuickReplies];
            vm.MessageComposer.QuickReplyLibrary.OpenNewQuickReplyEditorCommand.Execute(null);
            vm.MessageComposer.QuickReplyLibrary.QuickReplyShortcutInput = "/moi";
            vm.MessageComposer.QuickReplyLibrary.QuickReplyTitleInput = "Mới";
            vm.MessageComposer.QuickReplyLibrary.QuickReplyContentInput = "Nội dung";

            await vm.MessageComposer.QuickReplyLibrary.SaveQuickReplyCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(before, (IReadOnlyList<QuickReplyTemplate>)[.. vm.MessageComposer.DrawerQuickReplies]);
            Assert.Equal(before.Length, vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.Count);
            Assert.Equal(loc.Get(expectedKey), vm.CustomerInfo.OmnichannelErrorText);
            Assert.True(vm.MessageComposer.QuickReplyLibrary.IsQuickReplyEditorOpen);
        }
    }

    [Fact]
    public async Task Delete_ServerFails_RestoresList()
    {
        LocalizationService loc = new();
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All, replies: [s_personal, s_organization]);
        _ = session.DeleteQuickReplyAsync(s_personalId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Fault, [s_personal, s_organization])));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            QuickReplyEntryViewModel entry = vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.Single(e => e.Template.Id == s_personalId);

            await entry.DeleteCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal([s_personal, s_organization], (IReadOnlyList<QuickReplyTemplate>)[.. vm.MessageComposer.DrawerQuickReplies]);
            Assert.Equal(loc.OmnichannelErrorQuickReplyDelete, vm.CustomerInfo.OmnichannelErrorText);
        }
    }

    [Fact]
    public async Task NoHandlePermission_HidesEditActionsAndNeverCallsServer()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(Perms(OmnichannelPermissions.Read), replies: [s_personal, s_organization]);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            // Read still loads the list for the "/" suggestions.
            Assert.Equal(2, vm.MessageComposer.DrawerQuickReplies.Count);
            Assert.False(vm.CustomerInfo.CanHandleOmnichannel);
            Assert.All(vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries, e =>
            {
                Assert.False(e.CanModify);
                Assert.False(e.EditCommand.CanExecute(null));
                Assert.False(e.DeleteCommand.CanExecute(null));
            });

            vm.MessageComposer.QuickReplyLibrary.OpenNewQuickReplyEditorCommand.Execute(null);
            Assert.False(vm.MessageComposer.QuickReplyLibrary.IsQuickReplyEditorOpen);
            vm.MessageComposer.QuickReplyLibrary.QuickReplyShortcutInput = "/a";
            vm.MessageComposer.QuickReplyLibrary.QuickReplyTitleInput = "A";
            vm.MessageComposer.QuickReplyLibrary.QuickReplyContentInput = "a";
            Assert.False(vm.MessageComposer.QuickReplyLibrary.CanSaveQuickReply);
            Assert.False(vm.MessageComposer.QuickReplyLibrary.SaveQuickReplyCommand.CanExecute(null));
            await vm.MessageComposer.QuickReplyLibrary.SaveQuickReplyCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.DidNotReceive().UpsertQuickReplyAsync(
                Arg.Any<Guid>(), Arg.Any<QuickReplyScope>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await session.DidNotReceive().DeleteQuickReplyAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task NoQuickReplyManage_HidesSharedScopeToggleAndOrganizationReplyEdit()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(
            Perms(OmnichannelPermissions.Read, OmnichannelPermissions.Handle), replies: [s_personal, s_organization]);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.CustomerInfo.CanManageSharedQuickReplies);
            vm.MessageComposer.QuickReplyLibrary.OpenNewQuickReplyEditorCommand.Execute(null);
            Assert.True(vm.MessageComposer.QuickReplyLibrary.IsQuickReplyEditorOpen);
            Assert.False(vm.MessageComposer.QuickReplyLibrary.ShowQuickReplyScopeToggle);

            QuickReplyEntryViewModel organization = vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.Single(e => e.Template.Id == s_organizationId);
            QuickReplyEntryViewModel mine = vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.Single(e => e.Template.Id == s_personalId);
            Assert.False(organization.CanModify);
            Assert.False(organization.EditCommand.CanExecute(null));
            Assert.True(mine.CanModify);
            Assert.True(mine.EditCommand.CanExecute(null));
        }
    }

    [Fact]
    public async Task WithQuickReplyManage_ScopeToggleOffersOrganizationAndSendsScope()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All, replies: []);
        _ = session.UpsertQuickReplyAsync(
                Arg.Any<Guid>(), Arg.Any<QuickReplyScope>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Ok, [s_organization])));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.MessageComposer.QuickReplyLibrary.OpenNewQuickReplyEditorCommand.Execute(null);
            Assert.True(vm.MessageComposer.QuickReplyLibrary.ShowQuickReplyScopeToggle);
            vm.MessageComposer.QuickReplyLibrary.IsQuickReplyShared = true;
            vm.MessageComposer.QuickReplyLibrary.QuickReplyShortcutInput = "/gia";
            vm.MessageComposer.QuickReplyLibrary.QuickReplyTitleInput = "Giá";
            vm.MessageComposer.QuickReplyLibrary.QuickReplyContentInput = "Bảng giá";

            await vm.MessageComposer.QuickReplyLibrary.SaveQuickReplyCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.Received(1).UpsertQuickReplyAsync(
                Guid.Empty, QuickReplyScope.Organization, "/gia", "Giá", "Bảng giá", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task QuickRepliesChangedEvent_UpdatesAllCollections()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All, replies: [s_personal]);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            IReadOnlyList<QuickReplyTemplate> pushed = [s_personal, s_organization];
            session.QuickRepliesChanged += Raise.Event<Action<IReadOnlyList<QuickReplyTemplate>>>(pushed);

            Assert.Equal(2, vm.MessageComposer.DrawerQuickReplies.Count);
            Assert.Equal(2, vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.Count);
        }
    }

    [Fact]
    public async Task PermissionsChangedEvent_UpdatesCanFlagsAndEntries()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All, replies: [s_personal]);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.True(vm.CustomerInfo.CanHandleOmnichannel);

            session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(Perms(OmnichannelPermissions.Read));

            Assert.False(vm.CustomerInfo.CanHandleOmnichannel);
            Assert.False(vm.ConversationList.OmnichannelLabels.CanManage);
            Assert.False(Assert.Single(vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries).CanModify);
        }
    }
}
