// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Services.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Sessions;
using Xunit;

namespace Nx.UI.Tests.Connection;

/// <summary>The sign-in answer and the resume answer reach the session field by field.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class SessionAnswerTransportTests
{
    private static readonly Guid s_organization = Guid.CreateVersion7();
    private static readonly Guid s_member = Guid.CreateVersion7();
    private static readonly Guid s_device = Guid.CreateVersion7();
    private static readonly Guid s_logo = Guid.CreateVersion7();
    private static readonly string[] s_permissions = ["a.b"];

    private static readonly SessionAuthReply s_expected = new(
        OpStatus.Conflict,
        IdentityAuthFailure.AccountDisabled,
        "token",
        s_organization,
        s_member,
        s_device,
        "Mai",
        s_permissions,
        MustChangePassword: true,
        IsOrganizationAdmin: false)
    {
        OrganizationName = "Trường An",
        OrganizationLogoObjectId = s_logo,
    };

    [Fact]
    public async Task ASignIn_ReachesTheSession()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.DeviceSessions
            .SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SignInWithPasswordOutcome(
                OpStatus.Conflict,
                IdentityAuthFailure.AccountDisabled,
                "token",
                s_organization,
                s_member,
                s_device,
                "Mai",
                s_permissions,
                MustChangePassword: true,
                HomeNodeWebSocketUrl: "wss://node.example.test/ws/")
            {
                OrganizationName = "Trường An",
                OrganizationLogoObjectId = s_logo,
            }));

        SessionAuthReply reply = await new SocketSessionTransport(socket)
            .SignInWithPasswordAsync("school", "mai@example.test", "secret", s_device, "laptop")
            .ConfigureAwait(true);

        Assert.Equal(s_expected, reply);
    }

    [Fact]
    public async Task AResume_ReachesTheSession()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.DeviceSessions
            .AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Conflict,
                IdentityAuthFailure.AccountDisabled,
                "token",
                s_organization,
                s_member,
                s_device,
                "Mai",
                s_permissions)
            {
                OrganizationName = "Trường An",
                OrganizationLogoObjectId = s_logo,
                MustChangePassword = true,
            }));

        SessionAuthReply reply = await new SocketSessionTransport(socket).AuthenticateAsync("old", s_device).ConfigureAwait(true);

        Assert.Equal(s_expected, reply);
    }
}
