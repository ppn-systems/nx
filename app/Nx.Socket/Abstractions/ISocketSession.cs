// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Chat;
using Nx.Socket.Identity;
using Nx.Socket.Session;

namespace Nx.Socket.Abstractions;

/// <summary>
/// Encrypted WebSocket client session abstraction for WireHello negotiation,
/// standalone/OIDC identity operations, and realtime chat commands.
/// </summary>
public interface ISocketSession : IAsyncDisposable
{
    /// <summary>Gets a value indicating whether the underlying WebSocket is connected.</summary>
    bool IsConnected { get; }

    /// <summary>Gets a value indicating whether WireHello succeeded on this session.</summary>
    bool IsNegotiated { get; }

    /// <summary>Gets a value indicating whether an authenticated member session is active on this connection.</summary>
    bool IsAuthenticated { get; }

    /// <summary>Gets the server's X25519 public key (64 hex chars) observed or pinned on this session.</summary>
    string NegotiatedServerPublicKeyHex { get; }

    /// <summary>Connects over WebSocket, completes the X25519 handshake, and negotiates WireHello.</summary>
    Task<WireHelloOutcome> ConnectAndNegotiateAsync(CancellationToken ct = default);

    /// <summary>Mints a single-use server OIDC nonce bound to this connection.</summary>
    Task<BeginSignInOutcome> BeginOidcSignInAsync(
        OidcProvider provider,
        CancellationToken ct = default);

    /// <summary>Completes OIDC sign-in on this negotiated connection and marks it authenticated on success.</summary>
    Task<CompleteSignInOutcome> CompleteOidcSignInAsync(
        OidcProvider provider,
        string idToken,
        string authorizationCode,
        string codeVerifier,
        string redirectUri,
        Guid deviceId,
        string deviceName,
        string organizationSlugHint = "",
        CancellationToken ct = default);

    /// <summary>Signs in with pre-provisioned organization slug, email, and password.</summary>
    Task<SignInWithPasswordOutcome> SignInWithPasswordAsync(
        string organizationSlug,
        string email,
        string password,
        Guid deviceId,
        string deviceName,
        CancellationToken ct = default);

    /// <summary>Authenticates and rotates an existing <c>nxs_</c> device session token after WireHello.</summary>
    Task<SessionAuthOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default);

    /// <summary>Signs out the current device session or all active sessions for the authenticated member.</summary>
    Task<OpStatus> SignOutAsync(bool allDevices = false, CancellationToken ct = default);

    /// <summary>Revokes a specific device session (caller's own or, for admins, another member's).</summary>
    Task<OpStatus> RevokeDeviceSessionAsync(
        Guid targetMemberId,
        Guid targetDeviceSessionId,
        CancellationToken ct = default);

    /// <summary>Pre-provisions a member inside the caller's organization.</summary>
    Task<(OpStatus Status, Guid MemberId, string InviteToken)> ProvisionMemberAsync(
        string email,
        string displayName,
        string initialPassword,
        bool mustChangePassword,
        string[] roleSlugs,
        long[]? roleExpiresAtUnixMs = null,
        CancellationToken ct = default);

    /// <summary>Changes the caller's own password.</summary>
    Task<OpStatus> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default);

    /// <summary>Lists all system and custom RBAC roles in the caller's organization.</summary>
    Task<(OpStatus Status, OrganizationRoleDefinitionWire[] Roles)> ListOrganizationRolesAsync(
        CancellationToken ct = default);

    /// <summary>Creates or updates a custom RBAC role inside the caller's organization.</summary>
    Task<(OpStatus Status, Guid RoleId)> UpsertCustomRoleAsync(
        string slug,
        string displayName,
        short rolePriority,
        string[] permissions,
        string[]? inheritedRoleSlugs = null,
        CancellationToken ct = default);

    /// <summary>Deletes a custom (non-system) RBAC role inside the caller's organization.</summary>
    Task<OpStatus> DeleteCustomRoleAsync(string slug, CancellationToken ct = default);

    /// <summary>Replaces the RBAC roles assigned to a member in the caller's organization.</summary>
    Task<OpStatus> SetMemberRolesAsync(
        Guid targetMemberId,
        string[] roleSlugs,
        long[]? roleExpiresAtUnixMs = null,
        CancellationToken ct = default);

    /// <summary>Opens or lazily creates a 1-1 direct message room with <paramref name="peerMemberId"/>.</summary>
    Task<OpenRoomOutcome> OpenDirectRoomAsync(
        Guid peerMemberId,
        CancellationToken ct = default);

    /// <summary>Creates a public or private channel in the authenticated member's organization.</summary>
    Task<OpenRoomOutcome> CreateChannelAsync(
        RoomKindWire kind,
        string name,
        string topic = "",
        RoomPostPolicyWire postPolicy = RoomPostPolicyWire.AllMembers,
        Guid[]? initialMemberIds = null,
        CancellationToken ct = default);

    /// <summary>Joins a public channel in the authenticated member's organization.</summary>
    Task<OpStatus> JoinPublicChannelAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Adds organization members to a channel.</summary>
    Task<OpStatus> AddRoomMembersAsync(
        Guid roomId,
        Guid[] memberIds,
        CancellationToken ct = default);

    /// <summary>Leaves a non-managed channel.</summary>
    Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Sends a message (or inline quote-reply) idempotently to a room.</summary>
    Task<SendMessageOutcome> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        Guid? replyToMessageId = null,
        Guid[]? mentionIds = null,
        bool mentionAll = false,
        CancellationToken ct = default);

    /// <summary>Advances the member's monotonic read cursor in a room.</summary>
    Task<OpStatus> MarkRoomReadAsync(
        Guid roomId,
        long upToRoomSeq,
        CancellationToken ct = default);

    /// <summary>Synchronizes the member's authoritative room list and unread state.</summary>
    Task<SyncRoomsOutcome> SyncRoomsAsync(CancellationToken ct = default);

    /// <summary>Synchronizes state-based timeline deltas (<c>mod_seq &gt; sinceModSeq</c>) for a room.</summary>
    Task<SyncRoomOutcome> SyncRoomAsync(
        Guid roomId,
        long sinceModSeq,
        int limit = 200,
        CancellationToken ct = default);

    /// <summary>Fetches older messages in a room strictly before <paramref name="beforeRoomSeq"/>.</summary>
    Task<RoomHistoryOutcome> GetRoomHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default);

    /// <summary>Subscribes to unsolicited room timeline pushes.</summary>
    IDisposable SubscribeRoomTimeline(Action<ChatTimelinePush> callback);

    /// <summary>Subscribes to unsolicited room-list and read-state pushes.</summary>
    IDisposable SubscribeRoomListChanges(Action<ChatRoomListPush> callback);
}
