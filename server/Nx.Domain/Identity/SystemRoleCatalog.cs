// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using Nalix.Abstractions.Security;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity;

/// <summary>
/// Built-in Rocket.Chat-inspired organization system roles seeded per organization.
/// </summary>
public static class SystemRoleCatalog
{
    /// <summary>The priority of the administrator role; a role at or above it is elevated.</summary>
    public const short AdminPriority = 200;

    /// <summary>Slug of the organization owner role.</summary>
    public const string OwnerSlug = "owner";

    /// <summary>Slug of the organization administrator role.</summary>
    public const string AdminSlug = "admin";

    /// <summary>Slug of the omnichannel supervisor role (member-level chat; no chat moderation).</summary>
    public const string SupervisorSlug = "supervisor";

    /// <summary>Slug of the audited read-only oversee role (must be granted explicitly).</summary>
    public const string AuditorSlug = "auditor";

    /// <summary>Slug of the omnichannel agent role.</summary>
    public const string OmniAgentSlug = "omni-agent";

    /// <summary>Slug of the standard organization member role.</summary>
    public const string MemberSlug = "member";

    /// <summary>Slug of the read-only announcement viewer role.</summary>
    public const string ReadOnlySlug = "read-only";

    /// <summary>Slug of the restricted external guest role.</summary>
    public const string GuestSlug = "guest";

    /// <summary>Builds the 8 deterministic built-in system roles for <paramref name="organizationId"/>.</summary>
    public static IReadOnlyList<OrganizationRoleDefinition> CreateSystemRoles(
        OrganizationId organizationId,
        DateTimeOffset createdAtUtc)
        =>
        [
            new OrganizationRoleDefinition
            {
                Id = DeriveDeterministicRoleId(organizationId, OwnerSlug),
                OrganizationId = organizationId,
                Slug = OwnerSlug,
                DisplayName = "Owner",
                Priority = 255,
                AuthorityTier = PermissionLevel.OWNER,
                IsSystem = true,
                Permissions =
                [
                    Permissions.WildcardAll,
                    Permissions.ComplianceErase,
                    Permissions.OmnichannelFriendRequestSend,
                    Permissions.ChatRoomAdminister,
                    Permissions.StaffRecordRead,
                    Permissions.StaffRecordManage,
                    Permissions.StaffRecordReveal,
                    Permissions.CompliancePictureRead,
                    Permissions.CompliancePictureDelete,
                ],
                CreatedAt = createdAtUtc,
            },
            new OrganizationRoleDefinition
            {
                Id = DeriveDeterministicRoleId(organizationId, AdminSlug),
                OrganizationId = organizationId,
                Slug = AdminSlug,
                DisplayName = "Administrator",
                Priority = AdminPriority,
                AuthorityTier = PermissionLevel.TENANT_ADMINISTRATOR,
                IsSystem = true,
                Permissions =
                [
                    Permissions.SessionManageOwn,
                    Permissions.PasswordChangeOwn,
                    "organization.*",
                    Permissions.OrganizationUnitManage,
                    "chat.*",
                    "omnichannel.*",
                    Permissions.ComplianceAuditRead,
                    Permissions.ComplianceExport,
                    Permissions.ComplianceErase,
                    Permissions.OmnichannelFriendRequestSend,
                    Permissions.ChatRoomAdminister,
                ],
                CreatedAt = createdAtUtc,
            },
            new OrganizationRoleDefinition
            {
                Id = DeriveDeterministicRoleId(organizationId, SupervisorSlug),
                OrganizationId = organizationId,
                Slug = SupervisorSlug,
                DisplayName = "Supervisor",
                Priority = 160,
                AuthorityTier = PermissionLevel.SUPERVISOR,
                IsSystem = true,
                Permissions =
                [
                    Permissions.SessionManageOwn,
                    Permissions.PasswordChangeOwn,
                    Permissions.OrganizationMemberRead,
                    Permissions.OrganizationRoleRead,
                    Permissions.ChatDirectOpen,
                    Permissions.ChatChannelJoinPublic,
                    Permissions.ChatChannelCreatePublic,
                    Permissions.ChatChannelCreatePrivate,
                    Permissions.ChatMessagePost,
                    Permissions.ChatMessageEditOwn,
                    Permissions.ChatMessageDeleteOwn,
                    Permissions.ChatMessagePin,
                    Permissions.ChatMentionAll,
                    Permissions.ChatRoomManageMembers,
                    "omnichannel.*",
                ],
                CreatedAt = createdAtUtc,
            },
            new OrganizationRoleDefinition
            {
                Id = DeriveDeterministicRoleId(organizationId, AuditorSlug),
                OrganizationId = organizationId,
                Slug = AuditorSlug,
                DisplayName = "Compliance Auditor",
                Priority = 155,
                AuthorityTier = PermissionLevel.SUPERVISOR,
                IsSystem = true,
                Permissions =
                [
                    Permissions.SessionManageOwn,
                    Permissions.PasswordChangeOwn,
                    Permissions.OrganizationMemberRead,
                    Permissions.ComplianceOverseeRead,
                    Permissions.ComplianceAuditRead,
                    Permissions.ComplianceExport,
                ],
                CreatedAt = createdAtUtc,
            },
            new OrganizationRoleDefinition
            {
                Id = DeriveDeterministicRoleId(organizationId, OmniAgentSlug),
                OrganizationId = organizationId,
                Slug = OmniAgentSlug,
                DisplayName = "Omnichannel Agent",
                Priority = 110,
                AuthorityTier = PermissionLevel.USER,
                IsSystem = true,
                Permissions =
                [
                    Permissions.SessionManageOwn,
                    Permissions.PasswordChangeOwn,
                    Permissions.OrganizationMemberRead,
                    Permissions.OmnichannelConversationRead,
                    Permissions.OmnichannelConversationHandle,
                    Permissions.OmnichannelPipelineOwn,
                    Permissions.OmnichannelNoteWrite,
                ],
                CreatedAt = createdAtUtc,
            },
            new OrganizationRoleDefinition
            {
                Id = DeriveDeterministicRoleId(organizationId, MemberSlug),
                OrganizationId = organizationId,
                Slug = MemberSlug,
                DisplayName = "Member",
                Priority = 100,
                AuthorityTier = PermissionLevel.USER,
                IsSystem = true,
                Permissions =
                [
                    Permissions.SessionManageOwn,
                    Permissions.PasswordChangeOwn,
                    Permissions.OrganizationMemberRead,
                    Permissions.OrganizationRoleRead,
                    Permissions.ChatDirectOpen,
                    Permissions.ChatChannelJoinPublic,
                    Permissions.ChatChannelCreatePublic,
                    Permissions.ChatChannelCreatePrivate,
                    Permissions.ChatMessagePost,
                    Permissions.ChatMessageEditOwn,
                    Permissions.ChatMessageDeleteOwn,
                    Permissions.ChatMessagePin,
                    Permissions.ChatMentionAll,
                    Permissions.ChatRoomManageMembers,
                ],
                CreatedAt = createdAtUtc,
            },
            new OrganizationRoleDefinition
            {
                Id = DeriveDeterministicRoleId(organizationId, ReadOnlySlug),
                OrganizationId = organizationId,
                Slug = ReadOnlySlug,
                DisplayName = "Read Only",
                Priority = 40,
                AuthorityTier = PermissionLevel.READ_ONLY,
                IsSystem = true,
                Permissions =
                [
                    Permissions.SessionManageOwn,
                    Permissions.PasswordChangeOwn,
                    Permissions.OrganizationMemberRead,
                ],
                CreatedAt = createdAtUtc,
            },
            new OrganizationRoleDefinition
            {
                Id = DeriveDeterministicRoleId(organizationId, GuestSlug),
                OrganizationId = organizationId,
                Slug = GuestSlug,
                DisplayName = "Guest",
                Priority = 20,
                AuthorityTier = PermissionLevel.GUEST,
                IsSystem = true,
                Permissions =
                [
                    Permissions.SessionManageOwn,
                    Permissions.PasswordChangeOwn,
                    Permissions.ChatMessagePost,
                    Permissions.ChatMessageEditOwn,
                    Permissions.ChatMessageDeleteOwn,
                ],
                CreatedAt = createdAtUtc,
            },
        ];

    /// <summary>
    /// Computes fallback role slugs from legacy <see cref="OrganizationRole"/> and <see cref="OrganizationCapabilities"/>
    /// for existing members or tests that do not specify explicit role slugs.
    /// </summary>
    public static string[] MapLegacyToRoleSlugs(
        OrganizationRole role,
        OrganizationCapabilities capabilities)
    {
        List<string> slugs =
        [
            role switch
            {
                OrganizationRole.Owner => OwnerSlug,
                OrganizationRole.Admin => AdminSlug,
                OrganizationRole.Guest => GuestSlug,
                OrganizationRole.Member => MemberSlug,
                _ => MemberSlug,
            },
        ];

        if (role != OrganizationRole.Guest)
        {
            if (capabilities.HasFlag(OrganizationCapabilities.Oversee))
            {
                slugs.Add(AuditorSlug);
            }

            if (capabilities.HasFlag(OrganizationCapabilities.OmniSupervisor))
            {
                slugs.Add(SupervisorSlug);
            }
            else if (capabilities.HasFlag(OrganizationCapabilities.OmniAgent))
            {
                slugs.Add(OmniAgentSlug);
            }
        }

        return [.. slugs];
    }

    /// <summary>
    /// Compiles an <see cref="EffectivePermissionSet"/> directly from legacy role/capabilities using
    /// the deterministic system role definitions (used as fallback when a member has no explicit DB role rows).
    /// </summary>
    public static EffectivePermissionSet CompileFallback(
        OrganizationId organizationId,
        OrganizationRole role,
        OrganizationCapabilities capabilities)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = CreateSystemRoles(organizationId, DateTimeOffset.UnixEpoch);
        string[] targetSlugs = MapLegacyToRoleSlugs(role, capabilities);
        List<OrganizationRoleDefinition> matched = [];

        for (int i = 0; i < systemRoles.Count; i++)
        {
            for (int j = 0; j < targetSlugs.Length; j++)
            {
                if (string.Equals(systemRoles[i].Slug, targetSlugs[j], StringComparison.Ordinal))
                {
                    matched.Add(systemRoles[i]);
                    break;
                }
            }
        }

        return EffectivePermissionSet.FromDefinitions([.. matched]);
    }

    /// <summary>Derives a deterministic UUIDv4-formatted <see cref="RoleId"/> for a built-in system role.</summary>
    public static RoleId DeriveDeterministicRoleId(OrganizationId organizationId, string slug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);

        const ulong fnvPrime = 1_099_511_628_211UL;
        ulong laneA = 14_695_981_039_346_656_037UL;
        ulong laneB = 7_809_847_782_465_536_322UL;

        byte[] input = Encoding.UTF8.GetBytes($"nx-role:{organizationId.Value:N}:{slug.Trim().ToLowerInvariant()}");
        for (int i = 0; i < input.Length; i++)
        {
            byte b = input[i];
            laneA ^= b;
            laneA *= fnvPrime;

            laneB ^= (byte)(b ^ 0xA5);
            laneB *= fnvPrime;
        }

        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[..8], laneA);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], laneB);
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new RoleId(new Guid(bytes));
    }
}
