// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Board.C2S;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Contacts.C2S;
using Nx.Contracts.Chat.Contacts.S2C;
using Nx.Contracts.Chat.Labels;
using Nx.Contracts.Chat.Labels.C2S;
using Nx.Contracts.Chat.Labels.S2C;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Common.Wire.C2S;
using Nx.Contracts.Common.Wire.S2C;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Contracts.Identity.Roles.S2C;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Contracts.Storage.C2S;
using Nx.Contracts.Storage.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>
/// Mechanical wire-protocol guards across all <c>Nx.Contracts.*</c> assemblies.
/// </summary>
public sealed class ProtocolContractGuardTests
{
    private const ushort NalixReservedMax = 0x00FF;
    private const ushort IdentityBandStart = 0x1000;
    private const ushort IdentityBandEnd = 0x13FF;
    private const ushort ChatBandStart = 0x2000;
    private const ushort ChatBandEnd = 0x2FFF;
    private const ushort OmnichannelBandStart = 0x4000;
    private const ushort OmnichannelBandEnd = 0x4FFF;
    private const ushort StorageBandStart = 0x6000;
    private const ushort StorageBandEnd = 0x63FF;
    private const ushort SharedBandStart = 0x7F00;
    private const ushort SharedBandEnd = 0x7FFF;

    [Fact]
    public void AllContractsProjects_AreReferencedByContractTests()
    {
        string contractsRoot = Path.Combine(FindRepoRoot(), "contracts");
        string[] projectNames =
        [
            .. Directory.GetDirectories(contractsRoot, "Nx.Contracts.*")
                .Select(static dir => Path.GetFileName(dir))
                .OrderBy(static name => name, StringComparer.Ordinal),
        ];

        Assert.NotEmpty(projectNames);

        foreach (string projectName in projectNames)
        {
            string dllPath = Path.Combine(AppContext.BaseDirectory, projectName + ".dll");
            Assert.True(File.Exists(dllPath), $"Contracts project '{projectName}' must be referenced by Nx.Contracts.Tests.");
        }
    }

    [Fact]
    public void AllOpCodeConstants_AreGloballyUniqueAndOutsideNalixReservedBand()
    {
        List<(string Name, ushort OpCode)> constants = [];

        foreach (Assembly assembly in LoadContractAssemblies())
        {
            IEnumerable<Type> opCodeTypes = assembly.GetTypes()
                .Where(static t => t.IsClass && t.IsAbstract && t.IsSealed && t.Name.EndsWith("OpCode", StringComparison.Ordinal));

            foreach (Type type in opCodeTypes)
            {
                foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (field.IsLiteral && field.FieldType == typeof(ushort))
                    {
                        ushort value = (ushort)field.GetValue(null)!;
                        constants.Add(($"{type.Name}.{field.Name}", value));
                    }
                }
            }
        }

        Assert.NotEmpty(constants);

        foreach ((string name, ushort opCode) in constants)
        {
            Assert.True(
                opCode > NalixReservedMax,
                $"{name} uses 0x{opCode:X4}, which is inside Nalix reserved band 0x0000-0x{NalixReservedMax:X4}.");
        }

        string[] duplicates =
        [
            .. constants
                .GroupBy(static c => c.OpCode)
                .Where(static g => g.Count() > 1)
                .Select(static g => $"0x{g.Key:X4}: {string.Join(", ", g.Select(static c => c.Name))}"),
        ];

        Assert.True(duplicates.Length == 0, $"Opcode collision(s): {string.Join("; ", duplicates)}");
    }

    [Fact]
    public void SharedOpCode_StaysWithinSharedBandAndBindsEveryConstant()
    {
        (Type Type, ushort OpCode)[] packets = [.. GetPacketOpCodes(typeof(SharedOpCode).Assembly)];
        Assert.NotEmpty(packets);

        foreach ((Type type, ushort opCode) in packets)
        {
            Assert.True(
                opCode >= SharedBandStart && opCode <= SharedBandEnd,
                $"{type.Name} uses 0x{opCode:X4}, outside 0x{SharedBandStart:X4}-0x{SharedBandEnd:X4}.");
        }

        HashSet<ushort> used = [.. packets.Select(static p => p.OpCode)];
        ushort[] declared =
        [
            .. typeof(SharedOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(ushort))
                .Select(static f => (ushort)f.GetValue(null)!),
        ];

        Assert.NotEmpty(declared);
        Assert.All(declared, op => Assert.Contains(op, used));
    }

    [Fact]
    public void IdentityOpCode_StaysWithinIdentityBandAndBindsEveryConstant()
    {
        (Type Type, ushort OpCode)[] packets = [.. GetPacketOpCodes(typeof(IdentityOpCode).Assembly)];
        Assert.NotEmpty(packets);

        foreach ((Type type, ushort opCode) in packets)
        {
            Assert.True(
                opCode >= IdentityBandStart && opCode <= IdentityBandEnd,
                $"{type.Name} uses 0x{opCode:X4}, outside 0x{IdentityBandStart:X4}-0x{IdentityBandEnd:X4}.");
        }

        HashSet<ushort> used = [.. packets.Select(static p => p.OpCode)];
        ushort[] declared =
        [
            .. typeof(IdentityOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(ushort))
                .Select(static f => (ushort)f.GetValue(null)!),
        ];

        Assert.NotEmpty(declared);
        Assert.All(declared, op => Assert.Contains(op, used));
    }

    [Fact]
    public void SignInWithPasswordReply_RoundTrip_PreservesPrincipalAndHomeNode()
    {
        Guid organizationId = Guid.Parse("01930000-0000-7000-8000-000000000001");
        Guid memberId = Guid.Parse("01930000-0000-7000-8000-000000000002");
        Guid sessionId = Guid.Parse("01930000-0000-7000-8000-000000000003");

        using SignInWithPasswordReply reply = new()
        {
            Status = OpStatus.Ok,
            Failure = IdentityAuthFailure.None,
            SessionToken = "nxs_x",
            Principal = new SessionPrincipalWire
            {
                OrganizationId = organizationId,
                MemberId = memberId,
                DeviceSessionId = sessionId,
                DisplayName = "Nguyen Van Dat",
                RoleSlugs = ["owner"],
                EffectivePermissions = ["a.b", "c.d"],
                IsOrganizationAdmin = true,
            },
            MustChangePassword = true,
            HomeNodeWebSocketUrl = "wss://h/ws/",
        };
        using SignInWithPasswordReply copy = SignInWithPasswordReply.Deserialize(reply.Serialize());
        Assert.Equal(OpStatus.Ok, copy.Status);
        Assert.True(copy.Principal.IsOrganizationAdmin);
        Assert.Equal(IdentityAuthFailure.None, copy.Failure);
        Assert.Equal("nxs_x", copy.SessionToken);
        Assert.Equal(organizationId, copy.Principal.OrganizationId);
        Assert.Equal(memberId, copy.Principal.MemberId);
        Assert.Equal(sessionId, copy.Principal.DeviceSessionId);
        Assert.Equal("Nguyen Van Dat", copy.Principal.DisplayName);
        Assert.Equal(["owner"], copy.Principal.RoleSlugs);
        Assert.Equal(["a.b", "c.d"], copy.Principal.EffectivePermissions);
        Assert.True(copy.MustChangePassword);
        Assert.Equal("wss://h/ws/", copy.HomeNodeWebSocketUrl);
    }

    [Fact]
    public void RoleGrants_RoundTrip_PreservesSlugAndExpiry()
    {
        Guid memberId = Guid.Parse("01930000-0000-7000-8000-000000000002");

        using SetMemberRoles setRoles = new()
        {
            TargetMemberId = memberId,
            RoleGrants = [RoleGrantWire.Permanent("auditor"), new RoleGrantWire { Slug = "support", ExpiresAtUnixMs = 1_798_000_000_000L }],
        };
        using SetMemberRoles setCopy = SetMemberRoles.Deserialize(setRoles.Serialize());
        Assert.Equal(2, setCopy.RoleGrants.Length);
        Assert.Equal("auditor", setCopy.RoleGrants[0].Slug);
        Assert.Equal(0L, setCopy.RoleGrants[0].ExpiresAtUnixMs);
        Assert.Equal("support", setCopy.RoleGrants[1].Slug);
        Assert.Equal(1_798_000_000_000L, setCopy.RoleGrants[1].ExpiresAtUnixMs);

        using ProvisionMember provision = new()
        {
            Email = "a@b.vn",
            RoleGrants = [RoleGrantWire.Permanent("auditor"), new RoleGrantWire { Slug = "support", ExpiresAtUnixMs = 1_798_000_000_000L }],
        };
        using ProvisionMember provisionCopy = ProvisionMember.Deserialize(provision.Serialize());
        Assert.Equal(2, provisionCopy.RoleGrants.Length);
        Assert.Equal("auditor", provisionCopy.RoleGrants[0].Slug);
        Assert.Equal(0L, provisionCopy.RoleGrants[0].ExpiresAtUnixMs);
        Assert.Equal("support", provisionCopy.RoleGrants[1].Slug);
        Assert.Equal(1_798_000_000_000L, provisionCopy.RoleGrants[1].ExpiresAtUnixMs);
    }

    [Fact]
    public void IdentityPackets_RoundTrip_PreservesPayloads()
    {
        Guid organizationId = Guid.Parse("01930000-0000-7000-8000-000000000001");
        Guid memberId = Guid.Parse("01930000-0000-7000-8000-000000000002");
        Guid sessionId = Guid.Parse("01930000-0000-7000-8000-000000000003");
        Guid deviceId = Guid.Parse("01930000-0000-7000-8000-000000000004");

        using AuthenticateSession auth = new() { SessionToken = "nxs_old", DeviceId = deviceId };
        using AuthenticateSession authCopy = AuthenticateSession.Deserialize(auth.Serialize());
        Assert.Equal("nxs_old", authCopy.SessionToken);
        Assert.Equal(deviceId, authCopy.DeviceId);

        using AuthenticateSessionReply authReply = new()
        {
            Status = OpStatus.Ok,
            Failure = IdentityAuthFailure.None,
            RotatedSessionToken = "nxs_new",
            Principal = new SessionPrincipalWire
            {
                OrganizationId = organizationId,
                MemberId = memberId,
                DeviceSessionId = sessionId,
                DisplayName = "Nguyen Van Dat",
                RoleSlugs = ["owner"],
                EffectivePermissions = ["a.b", "c.d"],
                IsOrganizationAdmin = true,
            },
        };
        using AuthenticateSessionReply authReplyCopy = AuthenticateSessionReply.Deserialize(authReply.Serialize());
        Assert.Equal("nxs_new", authReplyCopy.RotatedSessionToken);
        Assert.Equal(organizationId, authReplyCopy.Principal.OrganizationId);
        Assert.Equal(memberId, authReplyCopy.Principal.MemberId);
        Assert.Equal(sessionId, authReplyCopy.Principal.DeviceSessionId);
        Assert.Equal("Nguyen Van Dat", authReplyCopy.Principal.DisplayName);
        Assert.Equal(["owner"], authReplyCopy.Principal.RoleSlugs);
        Assert.Equal(["a.b", "c.d"], authReplyCopy.Principal.EffectivePermissions);
        Assert.True(authReplyCopy.Principal.IsOrganizationAdmin);

        using SignOutSession signOut = new() { AllDevices = true };
        using SignOutSession signOutCopy = SignOutSession.Deserialize(signOut.Serialize());
        Assert.True(signOutCopy.AllDevices);

        using RevokeDeviceSession revoke = new() { TargetMemberId = memberId, TargetDeviceSessionId = sessionId };
        using RevokeDeviceSession revokeCopy = RevokeDeviceSession.Deserialize(revoke.Serialize());
        Assert.Equal(memberId, revokeCopy.TargetMemberId);
        Assert.Equal(sessionId, revokeCopy.TargetDeviceSessionId);

        using SessionRevokedEvent revoked = new() { DeviceSessionId = sessionId, Reason = SessionRevokeReason.TokenReuseDetected };
        using SessionRevokedEvent revokedCopy = SessionRevokedEvent.Deserialize(revoked.Serialize());
        Assert.Equal(sessionId, revokedCopy.DeviceSessionId);
        Assert.Equal(SessionRevokeReason.TokenReuseDetected, revokedCopy.Reason);
        using MemberPermissionsChangedEvent permChanged = new()
        {
            RoleSlugs = ["admin", "auditor"],
            EffectivePermissions = ["chat.*", "compliance.oversee.read"],
            PermissionEpoch = 3,
            IsOrganizationAdmin = true,
        };
        using MemberPermissionsChangedEvent permCopy = MemberPermissionsChangedEvent.Deserialize(permChanged.Serialize());
        Assert.Equal(["admin", "auditor"], permCopy.RoleSlugs);
        Assert.Equal(["chat.*", "compliance.oversee.read"], permCopy.EffectivePermissions);
        Assert.Equal(3, permCopy.PermissionEpoch);
        Assert.True(permCopy.IsOrganizationAdmin);

        using SignInWithPassword pwdSignIn = new()
        {
            OrganizationSlug = "acme-vn",
            Email = "an@acme.vn",
            Password = "secret-password",
            DeviceId = deviceId,
            DeviceName = "WinDesktop",
        };
        using SignInWithPassword pwdSignInCopy = SignInWithPassword.Deserialize(pwdSignIn.Serialize());
        Assert.Equal("acme-vn", pwdSignInCopy.OrganizationSlug);
        Assert.Equal("an@acme.vn", pwdSignInCopy.Email);

        using UpsertOrganizationRole upsertRole = new()
        {
            Slug = "lead-agent",
            DisplayName = "Lead Agent",
            RolePriority = 150,
            Permissions = ["chat.message.pin"],
            Inherits = ["omni-agent", "member"],
        };
        using UpsertOrganizationRole upsertRoleCopy = UpsertOrganizationRole.Deserialize(upsertRole.Serialize());
        Assert.Equal(["omni-agent", "member"], upsertRoleCopy.Inherits);

        using ListOrganizationMembers listMembers = new();
        using ListOrganizationMembers listMembersCopy = ListOrganizationMembers.Deserialize(listMembers.Serialize());
        Assert.Equal(IdentityOpCode.ListOrganizationMembers, listMembersCopy.OpCode);

        using ListOrganizationMembersReply listMembersReply = new()
        {
            Status = OpStatus.Ok,
            Members =
            [
                new OrganizationMemberWire
                {
                    MemberId = memberId,
                    DisplayName = "Nguyễn Văn Đạt",
                    Email = "dat@ppnsystems.vn",
                },
            ],
        };
        using ListOrganizationMembersReply listMembersReplyCopy = ListOrganizationMembersReply.Deserialize(listMembersReply.Serialize());
        _ = Assert.Single(listMembersReplyCopy.Members);
        Assert.Equal("Nguyễn Văn Đạt", listMembersReplyCopy.Members[0].DisplayName);

        using SetMemberRoles setRoles = new()
        {
            TargetMemberId = memberId,
            RoleGrants = [new RoleGrantWire { Slug = "auditor", ExpiresAtUnixMs = 1_798_000_000_000L }],
        };
        using SetMemberRoles setRolesCopy = SetMemberRoles.Deserialize(setRoles.Serialize());
        RoleGrantWire setGrant = Assert.Single(setRolesCopy.RoleGrants);
        Assert.Equal("auditor", setGrant.Slug);
        Assert.Equal(1_798_000_000_000L, setGrant.ExpiresAtUnixMs);

        using GetMemberProfile getProfile = new() { TargetMemberId = memberId };
        using GetMemberProfile getProfileCopy = GetMemberProfile.Deserialize(getProfile.Serialize());
        Assert.Equal(memberId, getProfileCopy.TargetMemberId);

        using UpdateOwnProfile updateProfile = new()
        {
            DisplayName = "Nguyễn Văn Đạt",
            BioDescription = "https://ppnsystems.vn",
            Gender = MemberGender.Male,
            BirthDay = 5,
            BirthMonth = 7,
            BirthYear = 2006,
            PhoneNumber = "+84 900 000 000",
            AvatarObjectId = sessionId,
            CoverObjectId = deviceId,
        };
        using UpdateOwnProfile updateProfileCopy = UpdateOwnProfile.Deserialize(updateProfile.Serialize());
        Assert.Equal(MemberGender.Male, updateProfileCopy.Gender);
        Assert.Equal(sessionId, updateProfileCopy.AvatarObjectId);
        Assert.Equal(deviceId, updateProfileCopy.CoverObjectId);
    }

    [Fact]
    public void StorageOpCode_StaysWithinStorageBandAndBindsEveryConstant()
    {
        (Type Type, ushort OpCode)[] packets = [.. GetPacketOpCodes(typeof(StorageOpCode).Assembly)];
        Assert.NotEmpty(packets);

        foreach ((Type type, ushort opCode) in packets)
        {
            Assert.True(
                opCode >= StorageBandStart && opCode <= StorageBandEnd,
                $"{type.Name} uses 0x{opCode:X4}, outside 0x{StorageBandStart:X4}-0x{StorageBandEnd:X4}.");
        }

        HashSet<ushort> used = [.. packets.Select(static p => p.OpCode)];
        ushort[] declared =
        [
            .. typeof(StorageOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(ushort))
                .Select(static f => (ushort)f.GetValue(null)!),
        ];

        Assert.NotEmpty(declared);
        Assert.All(declared, op => Assert.Contains(op, used));
    }

    [Fact]
    public void StoragePackets_RoundTrip_PreservesPayloads()
    {
        Guid roomId = Guid.Parse("01930000-0000-7000-8000-000000000010");
        Guid objectId = Guid.Parse("01930000-0000-7000-8000-000000000020");

        using RequestObjectUpload uploadReq = new()
        {
            Purpose = StorageObjectPurpose.ChatAttachment,
            RoomId = roomId,
            OriginalFileName = "proposal.pdf",
            ContentType = "application/pdf",
            SizeBytes = 1024,
            ImageWidth = 0,
            ImageHeight = 0,
        };
        using RequestObjectUpload uploadReqCopy = RequestObjectUpload.Deserialize(uploadReq.Serialize());
        Assert.Equal(StorageObjectPurpose.ChatAttachment, uploadReqCopy.Purpose);
        Assert.Equal("proposal.pdf", uploadReqCopy.OriginalFileName);

        using RequestObjectUploadReply uploadReply = new()
        {
            Status = OpStatus.Ok,
            ObjectId = objectId,
            SidecarBaseUrl = "http://localhost:57301",
            PresignTicket = "ticket-abc",
            ExpiresAtUnixMs = 1_798_000_000_000L,
        };
        using RequestObjectUploadReply uploadReplyCopy = RequestObjectUploadReply.Deserialize(uploadReply.Serialize());
        Assert.Equal(objectId, uploadReplyCopy.ObjectId);
        Assert.Equal("ticket-abc", uploadReplyCopy.PresignTicket);

        using CompleteObjectUpload complete = new() { ObjectId = objectId };
        using CompleteObjectUpload completeCopy = CompleteObjectUpload.Deserialize(complete.Serialize());
        Assert.Equal(objectId, completeCopy.ObjectId);

        using RequestObjectDownload downloadReq = new() { ObjectId = objectId };
        using RequestObjectDownload downloadReqCopy = RequestObjectDownload.Deserialize(downloadReq.Serialize());
        Assert.Equal(objectId, downloadReqCopy.ObjectId);

        using RequestObjectDownloadReply downloadReply = new()
        {
            Status = OpStatus.Ok,
            ObjectId = objectId,
            SidecarBaseUrl = "http://localhost:57301",
            PresignTicket = "ticket-dl",
            OriginalFileName = "proposal.pdf",
            ContentType = "application/pdf",
            SizeBytes = 1024,
            ExpiresAtUnixMs = 1_798_000_000_000L,
        };
        using RequestObjectDownloadReply downloadReplyCopy = RequestObjectDownloadReply.Deserialize(downloadReply.Serialize());
        Assert.Equal("application/pdf", downloadReplyCopy.ContentType);
        Assert.Equal(1024, downloadReplyCopy.SizeBytes);
    }

    [Fact]
    public void ChatOpCode_StaysWithinChatBandAndBindsEveryConstant()
    {
        (Type Type, ushort OpCode)[] packets = [.. GetPacketOpCodes(typeof(ChatOpCode).Assembly)];
        Assert.NotEmpty(packets);

        foreach ((Type type, ushort opCode) in packets)
        {
            Assert.True(
                opCode >= ChatBandStart && opCode <= ChatBandEnd,
                $"{type.Name} uses 0x{opCode:X4}, outside 0x{ChatBandStart:X4}-0x{ChatBandEnd:X4}.");
        }

        HashSet<ushort> used = [.. packets.Select(static p => p.OpCode)];
        ushort[] declared =
        [
            .. typeof(ChatOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(ushort))
                .Select(static f => (ushort)f.GetValue(null)!),
        ];

        Assert.NotEmpty(declared);
        Assert.All(declared, op => Assert.Contains(op, used));
    }

    [Fact]
    public void OmnichannelOpCode_StaysWithinOmnichannelBandAndBindsEveryConstant()
    {
        (Type Type, ushort OpCode)[] packets = [.. GetPacketOpCodes(typeof(OmnichannelOpCode).Assembly)];
        Assert.NotEmpty(packets);

        foreach ((Type type, ushort opCode) in packets)
        {
            Assert.True(
                opCode >= OmnichannelBandStart && opCode <= OmnichannelBandEnd,
                $"{type.Name} uses 0x{opCode:X4}, outside 0x{OmnichannelBandStart:X4}-0x{OmnichannelBandEnd:X4}.");
        }

        HashSet<ushort> used = [.. packets.Select(static p => p.OpCode)];
        ushort[] declared =
        [
            .. typeof(OmnichannelOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(ushort))
                .Select(static f => (ushort)f.GetValue(null)!),
        ];

        Assert.NotEmpty(declared);
        Assert.All(declared, op => Assert.Contains(op, used));
    }

    [Fact]
    public void ChatPackets_RoundTrip_PreservesPayloads()
    {
        Guid roomId = Guid.Parse("01930000-0000-7000-8000-000000000010");
        Guid member1 = Guid.Parse("01930000-0000-7000-8000-000000000011");
        Guid member2 = Guid.Parse("01930000-0000-7000-8000-000000000012");
        Guid messageId = Guid.Parse("01930000-0000-7000-8000-000000000013");
        Guid replyToId = Guid.Parse("01930000-0000-7000-8000-000000000014");
        Guid clientMsgId = Guid.Parse("01930000-0000-7000-8000-000000000015");

        using OpenDirectRoom openDm = new() { PeerMemberId = member2 };
        using OpenDirectRoom openDmCopy = OpenDirectRoom.Deserialize(openDm.Serialize());
        Assert.Equal(member2, openDmCopy.PeerMemberId);

        using CreateChannel createChannel = new()
        {
            Kind = RoomKind.PrivateChannel,
            Name = "Kỹ thuật",
            Topic = "Trao đổi nội bộ",
            PostPolicy = RoomPostPolicy.ModeratorsOnly,
            InitialMemberIds = [member1, member2],
        };
        using CreateChannel createChannelCopy = CreateChannel.Deserialize(createChannel.Serialize());
        Assert.Equal(RoomKind.PrivateChannel, createChannelCopy.Kind);
        Assert.Equal("Kỹ thuật", createChannelCopy.Name);
        Assert.Equal(RoomPostPolicy.ModeratorsOnly, createChannelCopy.PostPolicy);
        Assert.Equal([member1, member2], createChannelCopy.InitialMemberIds);

        using OpenRoomReply openReply = new()
        {
            Status = OpStatus.Ok,
            RoomId = roomId,
            Kind = RoomKind.PublicChannel,
            LastSeq = 42,
        };
        using OpenRoomReply openReplyCopy = OpenRoomReply.Deserialize(openReply.Serialize());
        Assert.Equal(roomId, openReplyCopy.RoomId);
        Assert.Equal(42, openReplyCopy.LastSeq);

        using JoinPublicChannel join = new() { RoomId = roomId };
        using JoinPublicChannel joinCopy = JoinPublicChannel.Deserialize(join.Serialize());
        Assert.Equal(roomId, joinCopy.RoomId);

        using AddRoomMembers addMembers = new() { RoomId = roomId, MemberIds = [member2] };
        using AddRoomMembers addMembersCopy = AddRoomMembers.Deserialize(addMembers.Serialize());
        Assert.Equal([member2], addMembersCopy.MemberIds);

        using LeaveRoom leave = new() { RoomId = roomId };
        using LeaveRoom leaveCopy = LeaveRoom.Deserialize(leave.Serialize());
        Assert.Equal(roomId, leaveCopy.RoomId);

        using SendMessage send = new()
        {
            RoomId = roomId,
            ClientMessageId = clientMsgId,
            ReplyToMessageId = replyToId,
            Body = "Xin chào @all",
            MentionIds = [member2],
            MentionAll = true,
        };
        using SendMessage sendCopy = SendMessage.Deserialize(send.Serialize());
        Assert.Equal(clientMsgId, sendCopy.ClientMessageId);
        Assert.Equal(replyToId, sendCopy.ReplyToMessageId);
        Assert.Equal("Xin chào @all", sendCopy.Body);
        Assert.Equal([member2], sendCopy.MentionIds);
        Assert.True(sendCopy.MentionAll);

        using SendMessageReply sendReply = new()
        {
            Status = OpStatus.Ok,
            RoomId = roomId,
            ClientMessageId = clientMsgId,
            MessageId = messageId,
            RoomSeq = 7,
            CreatedAtUnixMs = 1_797_000_001_000L,
        };
        using SendMessageReply sendReplyCopy = SendMessageReply.Deserialize(sendReply.Serialize());
        Assert.Equal(messageId, sendReplyCopy.MessageId);
        Assert.Equal(7, sendReplyCopy.RoomSeq);

        using MarkRoomRead markRead = new() { RoomId = roomId, UpToRoomSeq = 7 };
        using MarkRoomRead markReadCopy = MarkRoomRead.Deserialize(markRead.Serialize());
        Assert.Equal(7, markReadCopy.UpToRoomSeq);

        using SyncRooms syncRooms = new();
        using SyncRooms syncRoomsCopy = SyncRooms.Deserialize(syncRooms.Serialize());
        Assert.Equal(ChatOpCode.SyncRooms, syncRoomsCopy.OpCode);

        using SyncRoomsReply syncRoomsReply = new()
        {
            Status = OpStatus.Ok,
            Rooms =
            [
                new RoomSummaryWire
                {
                    RoomId = roomId,
                    Kind = RoomKind.PublicChannel,
                    Name = "chung",
                    Topic = "Chung",
                    PeerMemberId = Guid.Empty,
                    LastSeq = 7,
                    MemberCount = 5,
                    MyRole = RoomMemberRole.Owner,
                    LastReadSeq = 5,
                    MentionCount = 1,
                    UnreadCountCapped = 2,
                    AllMentionCountCapped = 1,
                },
            ],
        };
        using SyncRoomsReply syncRoomsReplyCopy = SyncRoomsReply.Deserialize(syncRoomsReply.Serialize());
        _ = Assert.Single(syncRoomsReplyCopy.Rooms);
        Assert.Equal("chung", syncRoomsReplyCopy.Rooms[0].Name);
        Assert.Equal(2, syncRoomsReplyCopy.Rooms[0].UnreadCountCapped);

        MessageWire wireMessage = new()
        {
            MessageId = messageId,
            RoomId = roomId,
            RoomSeq = 7,
            ModSeq = 7,
            SenderMemberId = member1,
            ClientMessageId = clientMsgId,
            Kind = MessageKind.User,
            ReplyToMessageId = replyToId,
            Body = "Nội dung tiếng Việt",
            MentionIds = [member2],
            MentionAll = false,
            CreatedAtUnixMs = 1_797_000_001_000L,
            EditedAtUnixMs = 0L,
            IsRecalled = false,
        };

        using SyncRoom syncRoom = new() { RoomId = roomId, SinceModSeq = 3, Limit = 200 };
        using SyncRoom syncRoomCopy = SyncRoom.Deserialize(syncRoom.Serialize());
        Assert.Equal(3, syncRoomCopy.SinceModSeq);
        Assert.Equal(200, syncRoomCopy.Limit);

        using SyncRoomReply syncRoomReply = new()
        {
            Status = OpStatus.Ok,
            RoomId = roomId,
            HasMore = false,
            Messages = [wireMessage],
        };
        using SyncRoomReply syncRoomReplyCopy = SyncRoomReply.Deserialize(syncRoomReply.Serialize());
        _ = Assert.Single(syncRoomReplyCopy.Messages);
        Assert.Equal("Nội dung tiếng Việt", syncRoomReplyCopy.Messages[0].Body);

        using GetRoomHistory history = new() { RoomId = roomId, BeforeRoomSeq = 7, Limit = 50 };
        using GetRoomHistory historyCopy = GetRoomHistory.Deserialize(history.Serialize());
        Assert.Equal(7, historyCopy.BeforeRoomSeq);

        using GetRoomHistoryReply historyReply = new()
        {
            Status = OpStatus.Ok,
            RoomId = roomId,
            HasMore = true,
            Messages = [wireMessage],
        };
        using GetRoomHistoryReply historyReplyCopy = GetRoomHistoryReply.Deserialize(historyReply.Serialize());
        Assert.True(historyReplyCopy.HasMore);
        _ = Assert.Single(historyReplyCopy.Messages);

        using RoomTimelineEvent timelineEvent = new()
        {
            RoomId = roomId,
            RoomSeq = 7,
            Kind = RoomTimelineEventKind.MessageCreated,
            Message = wireMessage,
        };
        using RoomTimelineEvent timelineEventCopy = RoomTimelineEvent.Deserialize(timelineEvent.Serialize());
        Assert.Equal(7, timelineEventCopy.RoomSeq);
        Assert.Equal(messageId, timelineEventCopy.Message.MessageId);

        using RoomListChangedEvent listChanged = new()
        {
            RoomId = roomId,
            ChangeKind = RoomListChangeKind.ReadStateUpdated,
            LastReadSeq = 7,
            MentionCount = 0,
            MetadataVersion = 1,
        };
        using RoomListChangedEvent listChangedCopy = RoomListChangedEvent.Deserialize(listChanged.Serialize());
        Assert.Equal(RoomListChangeKind.ReadStateUpdated, listChangedCopy.ChangeKind);
        Assert.Equal(7, listChangedCopy.LastReadSeq);

        Guid labelId = Guid.Parse("01930000-0000-7000-8000-000000000099");
        ConversationLabelWire labelWire = new()
        {
            LabelId = labelId,
            Name = "Work",
            ColorIndex = 3,
            SortOrder = 2,
            RoomIds = [roomId],
        };

        using SyncConversationLabels syncLabels = new();
        using SyncConversationLabels syncLabelsCopy = SyncConversationLabels.Deserialize(syncLabels.Serialize());
        Assert.Equal(ChatOpCode.SyncConversationLabels, syncLabelsCopy.OpCode);

        using SyncConversationLabelsReply syncLabelsReply = new()
        {
            Status = OpStatus.Ok,
            Labels = [labelWire],
        };
        using SyncConversationLabelsReply syncLabelsReplyCopy = SyncConversationLabelsReply.Deserialize(syncLabelsReply.Serialize());
        _ = Assert.Single(syncLabelsReplyCopy.Labels);
        Assert.Equal("Work", syncLabelsReplyCopy.Labels[0].Name);

        using UpsertConversationLabel upsertLabel = new()
        {
            LabelId = labelId,
            Name = "Work",
            ColorIndex = 3,
            SortOrder = 2,
            RoomIds = [roomId],
        };
        using UpsertConversationLabel upsertLabelCopy = UpsertConversationLabel.Deserialize(upsertLabel.Serialize());
        Assert.Equal(labelId, upsertLabelCopy.LabelId);
        Assert.Equal([roomId], upsertLabelCopy.RoomIds);

        using UpsertConversationLabelReply upsertLabelReply = new()
        {
            Status = OpStatus.Ok,
            Label = labelWire,
        };
        using UpsertConversationLabelReply upsertLabelReplyCopy = UpsertConversationLabelReply.Deserialize(upsertLabelReply.Serialize());
        Assert.Equal(labelId, upsertLabelReplyCopy.Label.LabelId);

        using DeleteConversationLabel deleteLabel = new() { LabelId = labelId };
        using DeleteConversationLabel deleteLabelCopy = DeleteConversationLabel.Deserialize(deleteLabel.Serialize());
        Assert.Equal(labelId, deleteLabelCopy.LabelId);

        using SetRoomConversationLabels setRoomLabels = new() { RoomId = roomId, LabelIds = [labelId] };
        using SetRoomConversationLabels setRoomLabelsCopy = SetRoomConversationLabels.Deserialize(setRoomLabels.Serialize());
        Assert.Equal([labelId], setRoomLabelsCopy.LabelIds);

        using ConversationLabelsChangedEvent labelsChanged = new() { Labels = [labelWire] };
        using ConversationLabelsChangedEvent labelsChangedCopy = ConversationLabelsChangedEvent.Deserialize(labelsChanged.Serialize());
        _ = Assert.Single(labelsChangedCopy.Labels);
        Assert.Equal((byte)3, labelsChangedCopy.Labels[0].ColorIndex);

        using ListRoomMembers listRoomMembers = new() { RoomId = roomId };
        using ListRoomMembers listRoomMembersCopy = ListRoomMembers.Deserialize(listRoomMembers.Serialize());
        Assert.Equal(roomId, listRoomMembersCopy.RoomId);

        using RemoveRoomMember removeMember = new() { RoomId = roomId, TargetMemberId = member2 };
        using RemoveRoomMember removeMemberCopy = RemoveRoomMember.Deserialize(removeMember.Serialize());
        Assert.Equal(member2, removeMemberCopy.TargetMemberId);

        using SetRoomMemberRole setRoomMemberRole = new() { RoomId = roomId, TargetMemberId = member2, Role = RoomMemberRole.Moderator };
        using SetRoomMemberRole setRoomMemberRoleCopy = SetRoomMemberRole.Deserialize(setRoomMemberRole.Serialize());
        Assert.Equal(RoomMemberRole.Moderator, setRoomMemberRoleCopy.Role);

        using UpdateRoomProfile updateRoomProfile = new() { RoomId = roomId, Name = "Kỹ thuật", Topic = "Backend", AvatarObjectId = member1 };
        using UpdateRoomProfile updateRoomProfileCopy = UpdateRoomProfile.Deserialize(updateRoomProfile.Serialize());
        Assert.Equal("Kỹ thuật", updateRoomProfileCopy.Name);

        using UpdateRoomManagement updateMgmt = new() { RoomId = roomId, MemberPermissions = RoomMemberPermissions.SendMessages, HighlightAdminMessages = true, AllowNewMemberHistory = false, DisappearingSeconds = 86400 };
        using UpdateRoomManagement updateMgmtCopy = UpdateRoomManagement.Deserialize(updateMgmt.Serialize());
        Assert.Equal(86400, updateMgmtCopy.DisappearingSeconds);

        using DeleteRoom deleteRoom = new() { RoomId = roomId };
        using DeleteRoom deleteRoomCopy = DeleteRoom.Deserialize(deleteRoom.Serialize());
        Assert.Equal(roomId, deleteRoomCopy.RoomId);

        using SetRoomPreference setPref = new() { RoomId = roomId, IsPinned = true, MutedUntilUnixMs = -1, IsHidden = false };
        using SetRoomPreference setPrefCopy = SetRoomPreference.Deserialize(setPref.Serialize());
        Assert.True(setPrefCopy.IsPinned);

        using ClearRoomHistory clearHistory = new() { RoomId = roomId, UpToRoomSeq = 10 };
        using ClearRoomHistory clearHistoryCopy = ClearRoomHistory.Deserialize(clearHistory.Serialize());
        Assert.Equal(10, clearHistoryCopy.UpToRoomSeq);

        using SetMessagePinned pinMsg = new() { RoomId = roomId, MessageId = messageId, IsPinned = true };
        using SetMessagePinned pinMsgCopy = SetMessagePinned.Deserialize(pinMsg.Serialize());
        Assert.True(pinMsgCopy.IsPinned);

        using SearchRoomMessages searchMsgs = new() { RoomId = roomId, Query = "hợp đồng", SenderMemberId = member1, Limit = 25 };
        using SearchRoomMessages searchMsgsCopy = SearchRoomMessages.Deserialize(searchMsgs.Serialize());
        Assert.Equal("hợp đồng", searchMsgsCopy.Query);

        using ListMutualGroups listMutual = new() { PeerMemberId = member2 };
        using ListMutualGroups listMutualCopy = ListMutualGroups.Deserialize(listMutual.Serialize());
        Assert.Equal(member2, listMutualCopy.PeerMemberId);

        using ListRoomBoardItems listBoard = new() { RoomId = roomId };
        using ListRoomBoardItems listBoardCopy = ListRoomBoardItems.Deserialize(listBoard.Serialize());
        Assert.Equal(roomId, listBoardCopy.RoomId);

        using UpsertRoomBoardItem upsertBoard = new() { ItemId = labelId, RoomId = roomId, Kind = RoomBoardItemKind.Reminder, Title = "Họp", Content = "9h sáng", DueAtUnixMs = 1_798_000_000_000L, IsPinned = true };
        using UpsertRoomBoardItem upsertBoardCopy = UpsertRoomBoardItem.Deserialize(upsertBoard.Serialize());
        Assert.Equal(RoomBoardItemKind.Reminder, upsertBoardCopy.Kind);

        using DeleteRoomBoardItem deleteBoard = new() { RoomId = roomId, ItemId = labelId };
        using DeleteRoomBoardItem deleteBoardCopy = DeleteRoomBoardItem.Deserialize(deleteBoard.Serialize());
        Assert.Equal(labelId, deleteBoardCopy.ItemId);

        using SyncContacts syncContacts = new();
        using SyncContacts syncContactsCopy = SyncContacts.Deserialize(syncContacts.Serialize());
        Assert.Equal(ChatOpCode.SyncContacts, syncContactsCopy.OpCode);

        using SyncContactsReply syncContactsReply = new()
        {
            Status = OpStatus.Ok,
            AllowStrangerMessages = false,
            Friends =
            [
                new FriendContactWire
                {
                    MemberId = member2,
                    DisplayName = "Trần Quốc Bảo",
                    Email = "bao@ppnsystems.vn",
                    AvatarObjectId = labelId,
                    FriendedAtUnixMs = 1_798_000_000_000L,
                },
            ],
            IncomingRequests =
            [
                new FriendRequestWire
                {
                    RequestId = clientMsgId,
                    PeerMemberId = member1,
                    PeerDisplayName = "Vương Bảo",
                    PeerEmail = "vuongbao@ppnsystems.vn",
                    PeerAvatarObjectId = Guid.Empty,
                    Greeting = "Xin chào, kết bạn nhé!",
                    Source = FriendRequestSource.Directory,
                    CreatedAtUnixMs = 1_798_000_001_000L,
                },
            ],
            OutgoingRequests = [],
            RoomInvitations =
            [
                new RoomInvitationWire
                {
                    InvitationId = replyToId,
                    RoomId = roomId,
                    RoomName = "Kế hoạch Q4",
                    RoomAvatarObjectId = Guid.Empty,
                    MemberCount = 8,
                    InviterMemberId = member1,
                    InviterDisplayName = "Nguyễn Minh Anh",
                    CreatedAtUnixMs = 1_798_000_002_000L,
                },
            ],
        };
        using SyncContactsReply syncContactsReplyCopy = SyncContactsReply.Deserialize(syncContactsReply.Serialize());
        Assert.False(syncContactsReplyCopy.AllowStrangerMessages);
        _ = Assert.Single(syncContactsReplyCopy.Friends);
        _ = Assert.Single(syncContactsReplyCopy.IncomingRequests);
        _ = Assert.Single(syncContactsReplyCopy.RoomInvitations);

        using SendFriendRequest sendFriendReq = new() { TargetMemberId = member2, Greeting = "Chào bạn", Source = FriendRequestSource.Chat };
        using SendFriendRequest sendFriendReqCopy = SendFriendRequest.Deserialize(sendFriendReq.Serialize());
        Assert.Equal("Chào bạn", sendFriendReqCopy.Greeting);
        Assert.Equal(FriendRequestSource.Chat, sendFriendReqCopy.Source);

        using ListMutualGroupsReply mutualReply = new()
        {
            Status = OpStatus.Ok,
            PeerMemberId = member2,
            Rooms = [new MutualGroupWire { RoomId = roomId, Kind = RoomKind.PrivateChannel, Name = "Nhóm", AvatarObjectId = clientMsgId, MemberCount = 2 }],
        };
        using ListMutualGroupsReply mutualReplyCopy = ListMutualGroupsReply.Deserialize(mutualReply.Serialize());
        MutualGroupWire mutualGroup = Assert.Single(mutualReplyCopy.Rooms);
        Assert.Equal(roomId, mutualGroup.RoomId);
        Assert.Equal(RoomKind.PrivateChannel, mutualGroup.Kind);
        Assert.Equal("Nhóm", mutualGroup.Name);
        Assert.Equal(clientMsgId, mutualGroup.AvatarObjectId);
        Assert.Equal(2, mutualGroup.MemberCount);

        using SendFriendRequestReply sendFriendReqReply = new() { Status = OpStatus.Ok, RequestId = clientMsgId, AutoAccepted = true };
        using SendFriendRequestReply sendFriendReqReplyCopy = SendFriendRequestReply.Deserialize(sendFriendReqReply.Serialize());
        Assert.True(sendFriendReqReplyCopy.AutoAccepted);

        using RespondFriendRequest respondFriendReq = new() { RequestId = clientMsgId, Accept = true };
        using RespondFriendRequest respondFriendReqCopy = RespondFriendRequest.Deserialize(respondFriendReq.Serialize());
        Assert.True(respondFriendReqCopy.Accept);

        using CancelFriendRequest cancelFriendReq = new() { RequestId = clientMsgId };
        using CancelFriendRequest cancelFriendReqCopy = CancelFriendRequest.Deserialize(cancelFriendReq.Serialize());
        Assert.Equal(clientMsgId, cancelFriendReqCopy.RequestId);

        using RemoveFriend removeFriend = new() { PeerMemberId = member2 };
        using RemoveFriend removeFriendCopy = RemoveFriend.Deserialize(removeFriend.Serialize());
        Assert.Equal(member2, removeFriendCopy.PeerMemberId);

        using SendRoomInvitation sendInvite = new() { RoomId = roomId, InviteeMemberId = member2 };
        using SendRoomInvitation sendInviteCopy = SendRoomInvitation.Deserialize(sendInvite.Serialize());
        Assert.Equal(member2, sendInviteCopy.InviteeMemberId);

        using RespondRoomInvitation respondInvite = new() { InvitationId = replyToId, Accept = true };
        using RespondRoomInvitation respondInviteCopy = RespondRoomInvitation.Deserialize(respondInvite.Serialize());
        Assert.True(respondInviteCopy.Accept);

        using SetStrangerMessagingPrivacy setPrivacy = new() { AllowStrangerMessages = false };
        using SetStrangerMessagingPrivacy setPrivacyCopy = SetStrangerMessagingPrivacy.Deserialize(setPrivacy.Serialize());
        Assert.False(setPrivacyCopy.AllowStrangerMessages);

        using ContactsChangedEvent contactsChanged = new() { ChangeKind = ContactsChangeKind.FriendRequestReceived, SubjectId = member1 };
        using ContactsChangedEvent contactsChangedCopy = ContactsChangedEvent.Deserialize(contactsChanged.Serialize());
        Assert.Equal(ContactsChangeKind.FriendRequestReceived, contactsChangedCopy.ChangeKind);
        Assert.Equal(member1, contactsChangedCopy.SubjectId);
    }

    [Fact]
    public void AllPackets_HaveUniqueStaticOpCodesAndContiguousExplicitSerializeOrders()
    {
        List<(Type Type, ushort OpCode)> allPackets = [];

        foreach (Assembly assembly in LoadContractAssemblies())
        {
            foreach (Type packetType in assembly.GetTypes().Where(IsPacketType))
            {
                Assert.True(
                    typeof(IPacketStaticOpcode).IsAssignableFrom(packetType),
                    $"Packet {packetType.Name} must implement {nameof(IPacketStaticOpcode)}.");

                PropertyInfo? opCodeProp = packetType.GetProperty(nameof(IPacketStaticOpcode.StaticOpCode), BindingFlags.Public | BindingFlags.Static);
                Assert.NotNull(opCodeProp);
                ushort opCode = (ushort)opCodeProp.GetValue(null)!;
                allPackets.Add((packetType, opCode));

                List<int> orders = [];
                foreach (PropertyInfo prop in packetType.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (prop.GetMethod?.IsSpecialName == false)
                    {
                        continue;
                    }

                    SerializeOrderAttribute? orderAttr = prop.GetCustomAttribute<SerializeOrderAttribute>();
                    SerializeIgnoreAttribute? ignoreAttr = prop.GetCustomAttribute<SerializeIgnoreAttribute>();

                    Assert.True(
                        orderAttr is not null || ignoreAttr is not null,
                        $"Property {packetType.Name}.{prop.Name} must declare [SerializeOrder] or [SerializeIgnore].");

                    if (orderAttr is not null)
                    {
                        orders.Add(orderAttr.Order);
                    }
                }

                int[] sorted = [.. orders.OrderBy(static o => o)];
                int[] expected = [.. Enumerable.Range(0, sorted.Length)];
                Assert.True(
                    sorted.SequenceEqual(expected),
                    $"Packet {packetType.Name} must have unique contiguous [SerializeOrder] values 0..{Math.Max(0, sorted.Length - 1)}, found [{string.Join(", ", sorted)}].");
            }
        }

        Assert.NotEmpty(allPackets);

        string[] duplicates =
        [
            .. allPackets
                .GroupBy(static p => p.OpCode)
                .Where(static g => g.Count() > 1)
                .Select(static g => $"0x{g.Key:X4}: {string.Join(", ", g.Select(static p => p.Type.Name))}"),
        ];

        Assert.True(duplicates.Length == 0, $"Duplicate packet StaticOpCode(s): {string.Join("; ", duplicates)}");
    }

    [Fact]
    public void BaselineCommonPackets_RoundTrip_PreservesPayloads()
    {
        using MutationResult mutation = new()
        {
            Status = OpStatus.RateLimited,
            RequestOpCode = SharedOpCode.WireHello,
        };
        using MutationResult mutationCopy = MutationResult.Deserialize(mutation.Serialize());
        Assert.Equal(OpStatus.RateLimited, mutationCopy.Status);
        Assert.Equal(SharedOpCode.WireHello, mutationCopy.RequestOpCode);

        using WireHello hello = new()
        {
            ProtocolVersion = WireProtocol.Version,
            Platform = ClientPlatform.Windows,
            Build = "0.1.0-dev+abc1234",
        };
        using WireHello helloCopy = WireHello.Deserialize(hello.Serialize());
        Assert.Equal(WireProtocol.Version, helloCopy.ProtocolVersion);
        Assert.Equal(ClientPlatform.Windows, helloCopy.Platform);
        Assert.Equal("0.1.0-dev+abc1234", helloCopy.Build);

        using WireHelloReply reply = new()
        {
            Status = WireHelloStatus.VersionMismatch,
            RequiredVersion = WireProtocol.Version,
        };
        using WireHelloReply replyCopy = WireHelloReply.Deserialize(reply.Serialize());
        Assert.Equal(WireHelloStatus.VersionMismatch, replyCopy.Status);
        Assert.Equal(WireProtocol.Version, replyCopy.RequiredVersion);
    }

    private static IReadOnlyList<Assembly> LoadContractAssemblies()
    {
        string[] dlls = Directory.GetFiles(AppContext.BaseDirectory, "Nx.Contracts.*.dll");
        List<Assembly> assemblies = new(dlls.Length);

        foreach (string dll in dlls)
        {
            assemblies.Add(Assembly.LoadFrom(dll));
        }

        return assemblies;
    }

    private static IEnumerable<(Type Type, ushort OpCode)> GetPacketOpCodes(Assembly assembly)
    {
        foreach (Type type in assembly.GetTypes().Where(IsPacketType))
        {
            PropertyInfo? prop = type.GetProperty(nameof(IPacketStaticOpcode.StaticOpCode), BindingFlags.Public | BindingFlags.Static);
            if (prop is not null)
            {
                yield return (type, (ushort)prop.GetValue(null)!);
            }
        }
    }

    private static bool IsPacketType(Type type)
        => type.IsClass && !type.IsAbstract && typeof(IPacket).IsAssignableFrom(type);

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "contracts")) && File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root from test base directory.");
    }
}
