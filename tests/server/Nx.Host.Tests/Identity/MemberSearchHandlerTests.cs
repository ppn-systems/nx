// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Identity;
using Nx.Host.Tests.Realtime;
using Xunit;

namespace Nx.Host.Tests.Identity;

/// <summary>What the member search handler passes to the service and copies into its reply.</summary>
public sealed class MemberSearchHandlerTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly MemberId s_caller = new(Guid.Parse("01930000-0000-7000-8000-00000000e101"));
    private static readonly Guid s_cursorMember = Guid.Parse("01930000-0000-7000-8000-00000000e102");
    private static readonly Guid s_nextMember = Guid.Parse("01930000-0000-7000-8000-00000000e103");

    private readonly RealtimeTestKit _kit = new();
    private readonly IMemberAccountService _service = Substitute.For<IMemberAccountService>();

    [Theory]
    [InlineData("", false, false)]
    [InlineData("tran b", true, true)]
    [InlineData("tran b", true, false)]
    [InlineData("", true, true)]
    public async Task Request_ReachesTheServiceWithQueryPageSizeAndCursor(string afterSortName, bool hasCursor, bool hasMemberId)
    {
        this.Answers(new MemberSearchOutcome(OpStatus.Ok, [], null));
        Guid after = hasMemberId ? s_cursorMember : Guid.Empty;

        _ = await this.SendAsync("tran", 7, afterSortName, after).ConfigureAwait(true);

        // A name without its member is still a cursor, so that the service refuses it.
        MemberSearchCursor? expected = hasCursor ? new MemberSearchCursor(afterSortName, new MemberId(after)) : null;
        _ = await _service.Received(1)
            .SearchOrganizationMembersAsync(
                Arg.Is<RequestContext>(static c => c.OrganizationId == s_organization && c.MemberId == s_caller),
                "tran",
                7,
                expected,
                Arg.Any<CancellationToken>())
            .ConfigureAwait(true);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden)]
    [InlineData(OpStatus.Invalid)]
    public async Task RefusedRequest_CopiesTheStatus(OpStatus status)
    {
        this.Answers(new MemberSearchOutcome(status, [], null));

        Seen reply = await this.SendAsync("tran", 7, string.Empty, Guid.Empty).ConfigureAwait(true);

        Assert.Equal(new Seen(status, 0, HasMore: false, string.Empty, Guid.Empty), reply);
    }

    [Fact]
    public async Task PageWithMore_CopiesMembersAndTheNextCursor()
    {
        MemberRecord member = new()
        {
            OrganizationId = s_organization,
            Id = new MemberId(s_nextMember),
            DisplayName = "Trần B",
            EmailNormalized = "b@x.vn",
            Role = OrganizationRole.Member,
            Status = MemberStatus.Active,
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UnixEpoch,
        };
        this.Answers(new MemberSearchOutcome(OpStatus.Ok, [member], new MemberSearchCursor("tran b", member.Id)));

        Seen reply = await this.SendAsync("tran", 1, string.Empty, Guid.Empty).ConfigureAwait(true);

        Assert.Equal(new Seen(OpStatus.Ok, 1, HasMore: true, "tran b", s_nextMember), reply);
    }

    private void Answers(MemberSearchOutcome outcome)
        => _ = _service
            .SearchOrganizationMembersAsync(Arg.Any<RequestContext>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<MemberSearchCursor?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(outcome));

    private async Task<Seen> SendAsync(string query, int pageSize, string afterSortName, Guid afterMemberId)
    {
        TestConnection connection = _kit.Connect(s_organization, s_caller, Permissions.OrganizationMemberRead);
        MemberAccountHandlers handlers = new(_service, _kit.Registry, _kit.Publisher);
        using SearchOrganizationMembers packet = new()
        {
            Query = query,
            PageSize = pageSize,
            AfterSortName = afterSortName,
            AfterMemberId = afterMemberId,
        };

        // The reply is pooled and reset after the send, so it is read while it is being sent.
        Seen? seen = null;
        IPacketSender sender = Substitute.For<IPacketSender>();
#pragma warning disable CA2012 // NSubstitute configuration, the ValueTask is never consumed.
        sender.When(x => x.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                SearchOrganizationMembersReply reply = (SearchOrganizationMembersReply)call.Arg<IPacket>();
                seen = new Seen(reply.Status, reply.Members.Length, reply.HasMore, reply.NextSortName, reply.NextMemberId);
            });
        _ = sender.ReplyAsync(Arg.Any<IPacket>(), Arg.Any<CancellationToken>()).ReturnsForAnyArgs(ValueTask.CompletedTask);
#pragma warning restore CA2012

        IPacketContext<SearchOrganizationMembers> context = Substitute.For<IPacketContext<SearchOrganizationMembers>>();
        _ = context.Sender.Returns(sender);
        _ = context.Connection.Returns(connection.Connection);
        _ = context.CancellationToken.Returns(CancellationToken.None);
        _ = context.Packet.Returns(packet);

        await handlers.HandleSearchOrganizationMembersAsync(context).ConfigureAwait(false);
        return Assert.IsType<Seen>(seen);
    }

    private sealed record Seen(OpStatus Status, int Members, bool HasMore, string NextSortName, Guid NextMemberId);
}
