// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.DataSubjects.C2S;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionIdentityTests
{
    [Fact]
    public void DeleteOrganizationRoleAsync_SendsSlugAndReturnsStatus()
    {
        // The request carries the slug on the DeleteOrganizationRole opcode ...
        using DeleteOrganizationRole request = new();
        RoleSocketClient.PopulateDeleteOrganizationRole(request, "team-lead", 41);
        using DeleteOrganizationRole copy = DeleteOrganizationRole.Deserialize(request.Serialize());

        Assert.Equal(IdentityOpCode.DeleteOrganizationRole, DeleteOrganizationRole.StaticOpCode);
        Assert.Equal("team-lead", copy.Slug);
        Assert.Equal(41, copy.BaseRevision);

        // ... a null slug is sent as empty (the server rejects it as Invalid) ...
        using DeleteOrganizationRole empty = new();
        RoleSocketClient.PopulateDeleteOrganizationRole(empty, null, 0);
        Assert.Equal(string.Empty, empty.Slug);
    }

    [Fact]
    public void ReadPrincipal_CopiesAllSevenFields_AndNullYieldsEmpty()
    {
        Guid organization = Guid.NewGuid();
        Guid member = Guid.NewGuid();
        Guid device = Guid.NewGuid();
        Guid logoObject = Guid.NewGuid();
        SessionPrincipalWire wire = new()
        {
            OrganizationId = organization,
            MemberId = member,
            DeviceSessionId = device,
            DisplayName = "An",
            EffectivePermissions = ["a.b"],
            IsOrganizationAdmin = true,
            OrganizationName = "Trường An",
            OrganizationLogoObjectId = logoObject,
        };

        (Guid o, Guid m, Guid d, string name, string[] perms, bool isAdmin, string organizationName, Guid logo) = DeviceSessionSocketClient.ReadPrincipal(wire);
        Assert.True(isAdmin);
        Assert.Equal("Trường An", organizationName);
        Assert.Equal(logoObject, logo);
        Assert.Equal(organization, o);
        Assert.Equal(member, m);
        Assert.Equal(device, d);
        Assert.Equal("An", name);
        Assert.Equal(["a.b"], perms);

        wire.EffectivePermissions[0] = "changed";
        Assert.Equal(["a.b"], perms);

        (Guid o2, Guid m2, Guid d2, string name2, string[] perms2, bool isAdmin2, string organizationName2, Guid logo2) = DeviceSessionSocketClient.ReadPrincipal(null);
        Assert.False(isAdmin2);
        Assert.Equal(string.Empty, organizationName2);
        Assert.Equal(Guid.Empty, logo2);
        Assert.Equal(Guid.Empty, o2);
        Assert.Equal(Guid.Empty, m2);
        Assert.Equal(Guid.Empty, d2);
        Assert.Equal(string.Empty, name2);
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

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => session.Roles.DeleteOrganizationRoleAsync("team-lead", 1)).ConfigureAwait(true);
    }

    [Fact]
    public void SignOutSessionAsync_SendsAllDevicesFlagOnSignOutOpcode()
    {
        Assert.Equal(IdentityOpCode.SignOutSession, SignOutSession.StaticOpCode);

        foreach (bool allDevices in new[] { true, false })
        {
            using SignOutSession request = new();
            DeviceSessionSocketClient.PopulateSignOutSession(request, allDevices);
            using SignOutSession copy = SignOutSession.Deserialize(request.Serialize());

            Assert.Equal(allDevices, copy.AllDevices);
        }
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

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => session.DeviceSessions.SignOutSessionAsync()).ConfigureAwait(true);
    }

    [Fact]
    public void SignInWithPassword_TrimsSlugAndEmailButNotPassword_SoWhitespaceCannotExceedExactBounds()
    {
        string slug = new('s', SignInWithPassword.MaxOrganizationSlug);
        string email = new('e', SignInWithPassword.MaxEmail);

        using SignInWithPassword request = new();
        DeviceSessionSocketClient.PopulateSignInWithPassword(request, "  " + slug + "  ", "\t" + email + " ", " pw ", Guid.NewGuid(), "dev");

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
        DeviceSessionSocketClient.PopulateAuthenticateSession(request, " " + token + "\n", Guid.NewGuid());
        Assert.Equal(token, request.SessionToken);
        Assert.True(request.Validate(out string? reason), reason);

        DeviceSessionSocketClient.PopulateAuthenticateSession(request, null, Guid.NewGuid());
        Assert.Equal(string.Empty, request.SessionToken);
    }

    [Fact]
    public void PopulateCreateDataSubjectRequest_CarriesAContactExport()
    {
        Guid contact = Guid.NewGuid();

        using CreateDataSubjectRequest packet = new();
        ComplianceSocketClient.PopulateCreateDataSubjectRequest(packet, DataSubjectRequestKind.ContactExport, Guid.Empty, contact, null);
        using CreateDataSubjectRequest copy = CreateDataSubjectRequest.Deserialize(packet.Serialize());

        Assert.Equal(DataSubjectRequestKind.ContactExport, copy.Kind);
        Assert.Equal(contact, copy.TargetContactId);
        Assert.Equal(Guid.Empty, copy.TargetMemberId);
        Assert.Equal(string.Empty, copy.Confirmation);
        Assert.True(copy.Validate(out string? reason), reason);
    }

    [Fact]
    public void PopulateCreateGroupSenderRequest_SetsGroupFieldsAndClearsMemberAndContact()
    {
        Guid account = Guid.NewGuid();

        using CreateDataSubjectRequest packet = new() { TargetMemberId = Guid.NewGuid(), TargetContactId = Guid.NewGuid() };
        ComplianceSocketClient.PopulateCreateGroupSenderRequest(packet, DataSubjectRequestKind.GroupSenderErasure, account, "  90123456789 ", " 90123456789 ");
        using CreateDataSubjectRequest copy = CreateDataSubjectRequest.Deserialize(packet.Serialize());

        Assert.Equal(DataSubjectRequestKind.GroupSenderErasure, copy.Kind);
        Assert.Equal(account, copy.TargetChannelAccountId);
        Assert.Equal("90123456789", copy.TargetProviderUserId);
        Assert.Equal(" 90123456789 ", copy.Confirmation);
        Assert.Equal(Guid.Empty, copy.TargetMemberId);
        Assert.Equal(Guid.Empty, copy.TargetContactId);

        ComplianceSocketClient.PopulateCreateGroupSenderRequest(packet, DataSubjectRequestKind.GroupSenderExport, account, null, null);
        Assert.Equal(string.Empty, packet.TargetProviderUserId);
        Assert.Equal(string.Empty, packet.Confirmation);
    }
}
