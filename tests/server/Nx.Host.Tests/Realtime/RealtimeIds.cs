// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Host.Tests.Realtime;

/// <summary>Group-name literals duplicated on purpose: the tests lock the persisted formats independently of production code.</summary>
internal static class RealtimeIds
{
    public static string Organization(OrganizationId organization) => "o:" + N(organization.Value);

    public static string Omnichannel(OrganizationId organization) => "omni:" + N(organization.Value);

    public static string OmnichannelManager(OrganizationId organization) => "omni-mgr:" + N(organization.Value);

    public static string OmnichannelAccountManager(OrganizationId organization) => "omni-acct-mgr:" + N(organization.Value);

    public static string Member(OrganizationId organization, MemberId member) => "m:" + N(organization.Value) + ":" + N(member.Value);

    public static string Room(OrganizationId organization, RoomId room) => "r:" + N(organization.Value) + ":" + N(room.Value);

    public static OrganizationId NewOrganization() => new(Guid.NewGuid());

    public static MemberId NewMember() => new(Guid.NewGuid());

    private static string N(Guid id) => id.ToString("N");
}
