// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Workspace.Composer.Dialogs;
using Xunit;

namespace Nx.UI.Tests.Composer;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class SendContactDialogViewModelTests
{
    private static readonly Guid s_a = Guid.Parse("01930000-0000-7000-8000-00000000d2a1");
    private static readonly Guid s_b = Guid.Parse("01930000-0000-7000-8000-00000000d2a2");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public LocalizationService Loc { get; } = new();

        public List<string> Log { get; } = [];

        public bool ComposerVisible { get; set; } = true;

        public SendContactDialogViewModel Vm { get; }

        public Harness(params ConversationMemberItem[] directory)
        {
            DirectoryStub.Answers(this.Session, directory);
            this.Vm = new SendContactDialogViewModel(
                this.Session.MemberDirectory,
                this.Loc,
                () => this.ComposerVisible,
                () => this.Log.Add("tools"),
                () => body =>
                {
                    this.Log.Add("post:" + body + (this.Vm!.IsOpen ? ":open" : ":closed"));
                    return Task.CompletedTask;
                });
        }
    }

    private static ConversationMemberItem Member(Guid id, string name, string email)
        => new() { MemberId = id, DisplayName = name, Email = email };

    [Fact]
    public async Task Open_WhenComposerNotVisible_DoesNothing()
    {
        Harness h = new(Member(s_a, "An", "Agent")) { ComposerVisible = false };

        await h.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(h.Vm.IsOpen);
        _ = await h.Session.MemberDirectory.DidNotReceiveWithAnyArgs().SearchOrganizationMembersAsync(default!, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Open_ClosesMobileToolsLoadsDirectoryAndOpens()
    {
        Harness h = new(Member(s_a, "An", "Agent"), Member(s_b, "Bình", string.Empty));

        await h.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(["tools"], h.Log);
        Assert.True(h.Vm.IsOpen);
        Assert.Equal(2, h.Vm.Candidates.Count);
        Assert.Equal("An", h.Vm.Candidates[0].DisplayName);
    }

    [Fact]
    public async Task Open_Twice_ReplacesTheCandidates()
    {
        Harness h = new(Member(s_a, "An", "Agent"));

        await h.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
        await h.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = Assert.Single(h.Vm.Candidates);
    }

    [Fact]
    public async Task Close_HidesTheDialog()
    {
        Harness h = new(Member(s_a, "An", "Agent"));
        await h.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

        h.Vm.CloseCommand.Execute(null);

        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task Candidate_Start_ClosesDialogAndPostsCardWithSubtitle()
    {
        Harness h = new(Member(s_a, "An", "Agent"));
        await h.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

        await h.Vm.Candidates[0].StartChatCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(h.Vm.IsOpen);
        Assert.Equal(["tools", $"post:{h.Loc.ContactCardPrefix} An · Agent:closed"], h.Log);
    }

    [Fact]
    public async Task Candidate_WithoutSubtitle_PostsCardWithoutParentheses()
    {
        Harness h = new(Member(s_b, "Bình", " "));
        await h.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

        await h.Vm.Candidates[0].StartChatCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(["tools", $"post:{h.Loc.ContactCardPrefix} Bình:closed"], h.Log);
    }
}
