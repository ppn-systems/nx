// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.DataSubjects.C2S;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Socket.Abstractions;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionIdentityTests
{
    [Fact]
    public void DeleteOrganizationRoleAsync_SendsSlugAndReturnsStatus()
    {
        // The request carries the slug on the DeleteOrganizationRole opcode ...
        using DeleteOrganizationRole request = new();
        SocketSession.PopulateDeleteOrganizationRole(request, "team-lead");
        using DeleteOrganizationRole copy = DeleteOrganizationRole.Deserialize(request.Serialize());

        Assert.Equal(IdentityOpCode.DeleteOrganizationRole, DeleteOrganizationRole.StaticOpCode);
        Assert.Equal("team-lead", copy.Slug);

        // ... a null slug is sent as empty (the server rejects it as Invalid) ...
        using DeleteOrganizationRole empty = new();
        SocketSession.PopulateDeleteOrganizationRole(empty, null);
        Assert.Equal(string.Empty, empty.Slug);

        // ... and the status of the shared mutation reply is what the caller receives.
        Type method = typeof(IIdentitySocketClient);
        Assert.Equal(typeof(Task<OpStatus>), method.GetMethod(nameof(IIdentitySocketClient.DeleteOrganizationRoleAsync))!.ReturnType);
    }

    [Fact]
    public void ReadPrincipal_CopiesAllSevenFields_AndNullYieldsEmpty()
    {
        Guid organization = Guid.NewGuid();
        Guid member = Guid.NewGuid();
        Guid device = Guid.NewGuid();
        SessionPrincipalWire wire = new()
        {
            OrganizationId = organization,
            MemberId = member,
            DeviceSessionId = device,
            DisplayName = "An",
            RoleSlugs = ["owner"],
            EffectivePermissions = ["a.b"],
            IsOrganizationAdmin = true,
        };

        (Guid o, Guid m, Guid d, string name, string[] roles, string[] perms, bool isAdmin) = SocketSession.ReadPrincipal(wire);
        Assert.True(isAdmin);
        Assert.Equal(organization, o);
        Assert.Equal(member, m);
        Assert.Equal(device, d);
        Assert.Equal("An", name);
        Assert.Equal(["owner"], roles);
        Assert.Equal(["a.b"], perms);

        wire.RoleSlugs[0] = "changed";
        wire.EffectivePermissions[0] = "changed";
        Assert.Equal(["owner"], roles);
        Assert.Equal(["a.b"], perms);

        (Guid o2, Guid m2, Guid d2, string name2, string[] roles2, string[] perms2, bool isAdmin2) = SocketSession.ReadPrincipal(null);
        Assert.False(isAdmin2);
        Assert.Equal(Guid.Empty, o2);
        Assert.Equal(Guid.Empty, m2);
        Assert.Equal(Guid.Empty, d2);
        Assert.Equal(string.Empty, name2);
        Assert.Empty(roles2);
        Assert.Empty(perms2);
    }

    [Fact]
    public async Task DeleteOrganizationRoleAsync_DisposedSession_Throws()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = new Uri("wss://nx.example.com/ws/"),
            ServerPublicKeyHex = new string('a', 64),
        });
        await session.DisposeAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => session.DeleteOrganizationRoleAsync("team-lead")).ConfigureAwait(true);
    }

    [Fact]
    public void SignOutSessionAsync_SendsAllDevicesFlagOnSignOutOpcode()
    {
        Assert.Equal(IdentityOpCode.SignOutSession, SignOutSession.StaticOpCode);

        foreach (bool allDevices in new[] { true, false })
        {
            using SignOutSession request = new();
            SocketSession.PopulateSignOutSession(request, allDevices);
            using SignOutSession copy = SignOutSession.Deserialize(request.Serialize());

            Assert.Equal(allDevices, copy.AllDevices);
        }

        Type method = typeof(IIdentitySocketClient);
        Assert.Equal(typeof(Task<OpStatus>), method.GetMethod(nameof(IIdentitySocketClient.SignOutSessionAsync))!.ReturnType);
    }

    [Fact]
    public async Task SignOutSessionAsync_DisposedSession_Throws()
    {
        SocketSession session = new(new SocketSessionOptions
        {
            WebSocketUri = new Uri("wss://nx.example.com/ws/"),
            ServerPublicKeyHex = new string('a', 64),
        });
        await session.DisposeAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => session.SignOutSessionAsync()).ConfigureAwait(true);
    }

    [Fact]
    public void SignInWithPassword_TrimsSlugAndEmailButNotPassword_SoWhitespaceCannotExceedExactBounds()
    {
        string slug = new('s', SignInWithPassword.MaxOrganizationSlug);
        string email = new('e', SignInWithPassword.MaxEmail);

        using SignInWithPassword request = new();
        SocketSession.PopulateSignInWithPassword(request, "  " + slug + "  ", "\t" + email + " ", " pw ", Guid.NewGuid(), "dev");

        Assert.Equal(slug, request.OrganizationSlug);
        Assert.Equal(email, request.Email);
        Assert.Equal(" pw ", request.Password);
        Assert.True(request.Validate(out string? reason), reason);
    }

    [Fact]
    public void AuthenticateSession_TrimsToken_AndNullBecomesEmpty()
    {
        string token = new('t', AuthenticateSession.MaxSessionToken);

        using AuthenticateSession request = new();
        SocketSession.PopulateAuthenticateSession(request, " " + token + "\n", Guid.NewGuid());
        Assert.Equal(token, request.SessionToken);
        Assert.True(request.Validate(out string? reason), reason);

        SocketSession.PopulateAuthenticateSession(request, null, Guid.NewGuid());
        Assert.Equal(string.Empty, request.SessionToken);
    }

    [Fact]
    public void PopulateCreateGroupSenderRequest_SetsGroupFieldsAndClearsMemberAndContact()
    {
        Guid account = Guid.NewGuid();

        using CreateDataSubjectRequest packet = new() { TargetMemberId = Guid.NewGuid(), TargetContactId = Guid.NewGuid() };
        SocketSession.PopulateCreateGroupSenderRequest(packet, DataSubjectRequestKind.GroupSenderErasure, account, "  90123456789 ", " 90123456789 ");
        using CreateDataSubjectRequest copy = CreateDataSubjectRequest.Deserialize(packet.Serialize());

        Assert.Equal(DataSubjectRequestKind.GroupSenderErasure, copy.Kind);
        Assert.Equal(account, copy.TargetChannelAccountId);
        Assert.Equal("90123456789", copy.TargetProviderUserId);
        Assert.Equal(" 90123456789 ", copy.Confirmation);
        Assert.Equal(Guid.Empty, copy.TargetMemberId);
        Assert.Equal(Guid.Empty, copy.TargetContactId);

        SocketSession.PopulateCreateGroupSenderRequest(packet, DataSubjectRequestKind.GroupSenderExport, account, null, null);
        Assert.Equal(string.Empty, packet.TargetProviderUserId);
        Assert.Equal(string.Empty, packet.Confirmation);
    }
}
