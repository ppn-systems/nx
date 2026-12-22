// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Composer;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class SendContactModalViewModelTests
{
    private static readonly Guid s_a = Guid.Parse("01930000-0000-7000-8000-00000000d2a1");
    private static readonly Guid s_b = Guid.Parse("01930000-0000-7000-8000-00000000d2a2");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = Substitute.For<IWorkspaceSession>();

        public LocalizationService Loc { get; } = new();

        public List<string> Log { get; } = [];

        public bool ComposerVisible { get; set; } = true;

        public SendContactModalViewModel Vm { get; }

        public Harness(params ConversationMemberItem[] directory)
        {
            _ = this.Session.LoadOrganizationDirectoryAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(directory));
            this.Vm = new SendContactModalViewModel(
                this.Session,
                this.Loc,
                () => this.ComposerVisible,
                () => this.Log.Add("tools"),
                body =>
                {
                    this.Log.Add("post:" + body + (this.Vm!.IsOpen ? ":open" : ":closed"));
                    return Task.CompletedTask;
                });
        }
    }

    private static ConversationMemberItem Member(Guid id, string name, string role)
        => new() { MemberId = id, DisplayName = name, RoleLabel = role };

    [Fact]
    public async Task Open_WhenComposerNotVisible_DoesNothing()
    {
        Harness h = new(Member(s_a, "An", "Agent")) { ComposerVisible = false };

        await h.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(h.Vm.IsOpen);
        _ = await h.Session.DidNotReceiveWithAnyArgs().LoadOrganizationDirectoryAsync(default).ConfigureAwait(true);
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
    public async Task Close_HidesTheModal()
    {
        Harness h = new(Member(s_a, "An", "Agent"));
        await h.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

        h.Vm.CloseCommand.Execute(null);

        Assert.False(h.Vm.IsOpen);
    }

    [Fact]
    public async Task Candidate_Start_ClosesModalAndPostsCardWithSubtitle()
    {
        Harness h = new(Member(s_a, "An", "Agent"));
        await h.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);

        await h.Vm.Candidates[0].StartChatCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(h.Vm.IsOpen);
        Assert.Equal(["tools", $"post:{h.Loc.ContactCardPrefix} An (Agent):closed"], h.Log);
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
