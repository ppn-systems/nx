// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Composer.Panels;
using Xunit;

namespace Nx.UI.Tests.Composer.QuickReplies;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class QuickReplyLibraryViewModelTests
{
    private static readonly QuickReplyTemplate s_personal = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"), QuickReplyScope.Personal, "/chao", "Chào", "Xin chào");
    private static readonly QuickReplyTemplate s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000a002"), QuickReplyScope.Organization, "/gia", "Giá", "Bảng giá");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public List<QuickReplyTemplate> Cache { get; } = [];

        public List<IReadOnlyList<QuickReplyTemplate>> Applied { get; } = [];

        public List<OpStatus> Failures { get; } = [];

        public int ClearErrorCalls { get; set; }

        public bool CanHandle { get; set; } = true;

        public bool CanManageShared { get; set; }

        public QuickReplyLibraryViewModel Vm { get; }

        public Harness()
        {
            this.Vm = new QuickReplyLibraryViewModel(
                this.Session.QuickReplies,
                () => this.Cache,
                list =>
                {
                    this.Applied.Add(list);
                    this.Cache.Clear();
                    this.Cache.AddRange(list);
                },
                _ => { },
                () => this.CanHandle,
                () => this.CanManageShared,
                () => this.ClearErrorCalls++,
                this.Failures.Add,
                () => this.ClearErrorCalls++,
                this.Failures.Add);
        }

        public void Seed(params QuickReplyTemplate[] items)
        {
            this.Cache.Clear();
            this.Cache.AddRange(items);
            this.Vm.Rebuild(items);
        }

        public void Fill(string shortcut, string title, string content)
        {
            this.Vm.QuickReplyShortcutInput = shortcut;
            this.Vm.QuickReplyTitleInput = title;
            this.Vm.QuickReplyContentInput = content;
        }
    }

    [Fact]
    public void Rebuild_FoldsDiacriticsWhenFiltering()
    {
        Harness h = new();
        h.Seed(s_personal, s_organization);
        h.Vm.QuickReplySearchQuery = "gia";

        Assert.Equal(2, h.Vm.QuickReplyEntries.Count);
        _ = Assert.Single(h.Vm.FilteredQuickReplyEntries);
        Assert.Equal("Giá", h.Vm.FilteredQuickReplyEntries[0].Title);
        Assert.True(h.Vm.HasFilteredQuickReplies);
    }

    [Fact]
    public void Rebuild_SetsCanModifyFromPermissionsAndScope()
    {
        Harness h = new() { CanManageShared = false };
        h.Seed(s_personal, s_organization);

        Assert.True(h.Vm.QuickReplyEntries.Single(e => e.Template.Id == s_personal.Id).CanModify);
        Assert.False(h.Vm.QuickReplyEntries.Single(e => e.Template.Id == s_organization.Id).CanModify);

        h.CanManageShared = true;
        h.Vm.Rebuild(h.Cache);
        Assert.True(h.Vm.QuickReplyEntries.Single(e => e.Template.Id == s_organization.Id).CanModify);
    }

    [Fact]
    public void OpenNewEditor_WithoutHandlePermission_StaysClosed()
    {
        Harness h = new() { CanHandle = false };
        h.Vm.OpenNewQuickReplyEditorCommand.Execute(null);

        Assert.False(h.Vm.IsQuickReplyEditorOpen);
        Assert.Equal(0, h.ClearErrorCalls);
    }

    [Fact]
    public void OpenNewEditor_ResetsFormAndCallsClearError()
    {
        Harness h = new();
        h.Fill("/old", "Old", "Old body");
        h.Vm.IsQuickReplyShared = true;

        h.Vm.OpenNewQuickReplyEditorCommand.Execute(null);

        Assert.True(h.Vm.IsQuickReplyEditorOpen);
        Assert.Equal(string.Empty, h.Vm.QuickReplyShortcutInput);
        Assert.Equal(string.Empty, h.Vm.QuickReplyTitleInput);
        Assert.Equal(string.Empty, h.Vm.QuickReplyContentInput);
        Assert.False(h.Vm.IsQuickReplyShared);
        Assert.False(h.Vm.IsEditingExistingQuickReply);
        Assert.Equal(1, h.ClearErrorCalls);
    }

    [Fact]
    public void CanSave_RequiresShortcutTitleContentAndScopePermission()
    {
        Harness h = new();
        Assert.False(h.Vm.CanSaveQuickReply);

        h.Fill("/a", "A", string.Empty);
        Assert.False(h.Vm.CanSaveQuickReply);

        h.Vm.QuickReplyContentInput = "body";
        Assert.True(h.Vm.CanSaveQuickReply);

        h.CanManageShared = true;
        h.Seed(s_organization);
        h.Vm.QuickReplyEntries[0].EditCommand.Execute(null);
        Assert.True(h.Vm.IsEditingExistingQuickReply);
        Assert.True(h.Vm.CanSaveQuickReply);

        h.CanManageShared = false;
        Assert.False(h.Vm.CanSaveQuickReply);

        h.CanManageShared = true;
        Assert.True(h.Vm.CanSaveQuickReply);

        h.CanHandle = false;
        Assert.False(h.Vm.CanSaveQuickReply);
    }

    [Fact]
    public async Task Save_Success_AppliesOptimisticListThenServerListAndClosesEditor()
    {
        Harness h = new();
        h.Seed(s_personal);
        h.Applied.Clear();
        h.Vm.OpenNewQuickReplyEditorCommand.Execute(null);
        h.Fill(" Gia ", "  Giá  ", " Bảng giá ");
        IReadOnlyList<QuickReplyTemplate> server = [s_personal, s_organization];
        _ = h.Session
            .QuickReplies.UpsertQuickReplyAsync(Guid.Empty, QuickReplyScope.Personal, " Gia ", "  Giá  ", " Bảng giá ", Arg.Any<System.Threading.CancellationToken>())
            .Returns((OpStatus.Ok, server));

        await h.Vm.SaveQuickReplyCommand.ExecuteAsync(null);

        Assert.Equal(2, h.Applied.Count);
        Assert.Equal(2, h.Applied[0].Count);
        QuickReplyTemplate draft = h.Applied[0][1];
        Assert.Equal("/gia", draft.Shortcut);
        Assert.Equal("Giá", draft.Title);
        Assert.Equal("Bảng giá", draft.Content);
        Assert.Same(server, h.Applied[1]);
        Assert.False(h.Vm.IsQuickReplyEditorOpen);
        Assert.Empty(h.Failures);
    }

    [Fact]
    public async Task Save_Failure_RestoresPreviousListAndReportsStatus()
    {
        Harness h = new();
        h.Seed(s_personal);
        h.Applied.Clear();
        List<QuickReplyTemplate> snapshot = [.. h.Cache];
        h.Vm.OpenNewQuickReplyEditorCommand.Execute(null);
        h.Fill("/x", "X", "body");
        _ = h.Session
            .QuickReplies.UpsertQuickReplyAsync(Arg.Any<Guid>(), Arg.Any<QuickReplyScope>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<System.Threading.CancellationToken>())
            .Returns((OpStatus.Conflict, (IReadOnlyList<QuickReplyTemplate>)snapshot));

        await h.Vm.SaveQuickReplyCommand.ExecuteAsync(null);

        Assert.Equal(2, h.Applied.Count);
        Assert.Equal(snapshot, [.. h.Applied[^1]]);
        Assert.Equal([OpStatus.Conflict], h.Failures);
        Assert.True(h.Vm.IsQuickReplyEditorOpen);
    }

    [Fact]
    public void Edit_OrganizationReplyWithoutSharedPermission_IsIgnored()
    {
        Harness h = new() { CanManageShared = false };
        h.Seed(s_organization);

        h.Vm.QuickReplyEntries[0].EditCommand.Execute(null);

        Assert.False(h.Vm.IsQuickReplyEditorOpen);
        Assert.False(h.Vm.IsEditingExistingQuickReply);
    }

    [Fact]
    public async Task Delete_Success_ApplyOptimisticThenServerList()
    {
        Harness h = new();
        h.Seed(s_personal, s_organization);
        h.Applied.Clear();
        IReadOnlyList<QuickReplyTemplate> server = [s_organization];
        _ = h.Session.QuickReplies.DeleteQuickReplyAsync(s_personal.Id, Arg.Any<System.Threading.CancellationToken>()).Returns((OpStatus.Ok, server));

        await h.Vm.QuickReplyEntries.Single(e => e.Template.Id == s_personal.Id).DeleteCommand.ExecuteAsync(null);

        Assert.Equal(2, h.Applied.Count);
        Assert.Equal([s_organization], [.. h.Applied[0]]);
        Assert.Same(server, h.Applied[1]);
        Assert.Empty(h.Failures);
    }

    [Fact]
    public async Task Delete_Failure_RestoresPreviousList()
    {
        Harness h = new();
        h.Seed(s_personal, s_organization);
        h.Applied.Clear();
        List<QuickReplyTemplate> snapshot = [.. h.Cache];
        _ = h.Session.QuickReplies.DeleteQuickReplyAsync(s_personal.Id, Arg.Any<System.Threading.CancellationToken>())
            .Returns((OpStatus.Forbidden, (IReadOnlyList<QuickReplyTemplate>)snapshot));

        await h.Vm.QuickReplyEntries.Single(e => e.Template.Id == s_personal.Id).DeleteCommand.ExecuteAsync(null);

        Assert.Equal(2, h.Applied.Count);
        Assert.Equal(snapshot, [.. h.Applied[^1]]);
        Assert.Equal([OpStatus.Forbidden], h.Failures);
    }

    [Fact]
    public void NotifyPermissionsChanged_RaisesCanSaveAndScopeToggleChanged()
    {
        Harness h = new();
        List<string?> raised = [];
        h.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        h.Vm.NotifyPermissionsChanged();

        Assert.Contains(nameof(QuickReplyLibraryViewModel.ShowQuickReplyScopeToggle), raised);
        Assert.Contains(nameof(QuickReplyLibraryViewModel.CanSaveQuickReply), raised);
    }
}
