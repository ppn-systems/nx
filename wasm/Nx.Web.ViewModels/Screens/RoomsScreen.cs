// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Identity;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the <c>/rooms</c> page: the list of the organization's channels and the panel of one room with its members.
/// It never asks for and never holds a message.
/// </summary>
public sealed class RoomsScreen
{
    /// <summary>Longest search text sent.</summary>
    public const int MaxQueryLength = 128;

    private const int PageSize = 50;

    private readonly LoadSequence _listLoads = new();
    private readonly LoadSequence _memberLoads = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<IRoomAdministrationSocketClient?> _client;
    private readonly Func<IMemberSocketClient?> _directory;
    private readonly Func<Guid> _callerId;
    private readonly List<AdministeredRoomSnapshot> _rooms = [];
    private readonly List<RoomMemberSnapshot> _members = [];
    private bool _peopleLoaded;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live room-administration client.</param>
    /// <param name="directory">Accessor of the live member client, for the person search.</param>
    /// <param name="callerId">Accessor of the signed-in member's id.</param>
    public RoomsScreen(Func<IRoomAdministrationSocketClient?> client, Func<IMemberSocketClient?> directory, Func<Guid> callerId)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(callerId);
        _client = client;
        _directory = directory;
        _callerId = callerId;
    }

    /// <summary>Gets or sets the search text; <see cref="LoadAsync"/> applies it.</summary>
    public string Query { get; set; } = string.Empty;

    /// <summary>Gets the kind of channel shown.</summary>
    public AdministeredRoomKindFilter Kind { get; private set; }

    /// <summary>Gets the narrowing filters in effect.</summary>
    public AdministeredRoomFilter Filter { get; private set; }

    /// <summary>Gets the channels loaded so far, by name.</summary>
    public IReadOnlyList<AdministeredRoomSnapshot> Rooms => _rooms;

    /// <summary>Gets a value indicating whether another page of channels exists.</summary>
    public bool HasMore { get; private set; }

    /// <summary>Gets a value indicating whether the list arrived for the current search and filters.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether the first page is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether a further page is loading.</summary>
    public bool IsLoadingMore { get; private set; }

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets the room shown in the panel, or null while the list is shown.</summary>
    public AdministeredRoomSnapshot? Selected { get; private set; }

    /// <summary>Gets the loaded members of <see cref="Selected"/>, owners first, then by name.</summary>
    public IReadOnlyList<RoomMemberSnapshot> Members
        => [.. _members.OrderBy(static m => m.Role == RoomMemberRole.Owner ? 0 : 1).ThenBy(static m => m.DisplayName, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Gets a value indicating whether another page of members exists.</summary>
    public bool HasMoreMembers { get; private set; }

    /// <summary>Gets a value indicating whether members are loading.</summary>
    public bool IsLoadingMembers { get; private set; }

    /// <summary>Gets the localization key of the last member list error, or null.</summary>
    public string? MembersErrorKey { get; private set; }

    /// <summary>Gets the person search used to add a member.</summary>
    public AuditPersonPicker Picker { get; } = new();

    /// <summary>Gets the localization key of the error of loading the people to search, or null.</summary>
    public string? PeopleErrorKey { get; private set; }

    /// <summary>Gets the localization key saying why the picked person cannot be added, or null.</summary>
    public string? PickNoticeKey { get; private set; }

    /// <summary>Gets a value indicating whether people can be added: not to an automatic or a closed room.</summary>
    public bool CanAdd => this.Selected is { IsManaged: false, IsClosed: false };

    /// <summary>Gets the change awaiting confirmation, or null.</summary>
    public RoomAction? Pending { get; private set; }

    /// <summary>Gets the localization key of the last refused change, or null.</summary>
    public string? ActionErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a change is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets a value indicating whether <paramref name="memberId"/> is the signed-in administrator.</summary>
    public bool IsCaller(Guid memberId) => memberId == _callerId();

    /// <summary>Loads the first page for the current search and filters with one request.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IRoomAdministrationSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        this.IsLoaded = false;
        this.IsLoadingMore = false;
        await _listLoads.RunAsync(
            v => this.IsLoading = v,
            k => this.ListErrorKey = k,
            async ticket =>
            {
                AdministeredRoomsOutcome page = await this.ListAsync(client, this.Query, Guid.Empty, ct).ConfigureAwait(false);
                if (!_listLoads.IsCurrent(ticket))
                {
                    return;
                }

                _rooms.Clear();
                this.HasMore = false;
                if (page.Status != OpStatus.Ok)
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(page.Status);
                    return;
                }

                _rooms.AddRange(page.Rooms);
                this.HasMore = page.HasMore;
                this.IsLoaded = true;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Appends the next page.</summary>
    public async Task LoadMoreAsync(CancellationToken ct = default)
    {
        IRoomAdministrationSocketClient? client = _client();
        if (client is null || !this.HasMore || this.IsLoading || this.IsLoadingMore || _rooms.Count == 0)
        {
            return;
        }

        Guid after = _rooms[^1].RoomId;
        await _listLoads.RunAsync(
            v => this.IsLoadingMore = v,
            k => this.ListErrorKey = k,
            async ticket =>
            {
                AdministeredRoomsOutcome page = await this.ListAsync(client, this.Query, after, ct).ConfigureAwait(false);
                if (!_listLoads.IsCurrent(ticket))
                {
                    return;
                }

                if (page.Status != OpStatus.Ok)
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(page.Status);
                    return;
                }

                _rooms.AddRange(page.Rooms);
                this.HasMore = page.HasMore;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Shows public channels, private channels or both.</summary>
    public Task SetKindAsync(AdministeredRoomKindFilter kind, CancellationToken ct = default)
    {
        this.Kind = kind;
        return this.LoadAsync(ct);
    }

    /// <summary>Switches one narrowing filter on or off.</summary>
    public Task SetFilterAsync(AdministeredRoomFilter filter, bool on, CancellationToken ct = default)
    {
        this.Filter = on ? this.Filter | filter : this.Filter & ~filter;
        return this.LoadAsync(ct);
    }

    /// <summary>Opens the panel of one room and loads its first page of members.</summary>
    public Task OpenAsync(AdministeredRoomSnapshot room, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        this.Selected = room;
        this.Pending = null;
        this.ActionErrorKey = null;
        this.PickNoticeKey = null;
        this.Picker.Search(string.Empty);
        _members.Clear();
        this.HasMoreMembers = false;
        return this.LoadMembersAsync(ct);
    }

    /// <summary>Goes back to the list.</summary>
    public void CloseRoom()
    {
        _ = _memberLoads.Begin();
        this.Selected = null;
        this.Pending = null;
        this.ActionErrorKey = null;
        this.IsLoadingMembers = false;
        _members.Clear();
    }

    /// <summary>Loads the first page of the members of the open room again.</summary>
    public Task LoadMembersAsync(CancellationToken ct = default) => this.FetchMembersAsync(Guid.Empty, ct);

    /// <summary>Appends the next page of members.</summary>
    public Task LoadMoreMembersAsync(CancellationToken ct = default)
        => this.HasMoreMembers && !this.IsLoadingMembers && _members.Count > 0
            // The server pages by member id; the list here keeps the order it arrived in.
            ? this.FetchMembersAsync(_members[^1].MemberId, ct)
            : Task.CompletedTask;

    /// <summary>Loads the people the search looks through, once.</summary>
    public async Task LoadPeopleAsync(CancellationToken ct = default)
    {
        IMemberSocketClient? directory = _directory();
        if (directory is null || _peopleLoaded)
        {
            return;
        }

        _peopleLoaded = true;
        this.PeopleErrorKey = null;
        try
        {
            (OpStatus status, IReadOnlyList<OrganizationMemberSnapshot> people) = await directory.ListOrganizationMembersAsync(ct).ConfigureAwait(false);
            if (status == OpStatus.Ok)
            {
                this.Picker.SetMembers(people);
                return;
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
        }

        _peopleLoaded = false;
        this.PeopleErrorKey = "Rooms_PeopleFailed";
    }

    /// <summary>Takes the person picked in the search: asks to confirm, or says why they cannot be added.</summary>
    public void Pick(Guid memberId)
    {
        string name = this.Picker.Matches.Find(m => m.MemberId == memberId)?.DisplayName ?? string.Empty;
        this.PickNoticeKey = this.IsCaller(memberId)
            ? "Rooms_SelfAdd"
            : _members.Exists(m => m.MemberId == memberId) ? "Rooms_AlreadyMember" : null;
        this.Picker.Search(string.Empty);
        if (this.PickNoticeKey is null && this.CanAdd)
        {
            this.Ask(new RoomAction(RoomActionKind.AddMember, memberId, name));
        }
    }

    /// <summary>Asks to confirm <paramref name="action"/>.</summary>
    public void Ask(RoomAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        this.Pending = action;
        this.ActionErrorKey = null;
    }

    /// <summary>Closes the confirmation.</summary>
    public void Cancel() => this.Pending = null;

    /// <summary>Sends the confirmed change; a refusal stays on the confirmation, in words.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        IRoomAdministrationSocketClient? client = _client();
        if (client is null || this.Selected is not { } room || this.Pending is not { } action || this.IsBusy)
        {
            return false;
        }

        bool done = await _command.RunAsync(
            () => Send(client, room.RoomId, action, ct),
            k => this.ActionErrorKey = k,
            ct,
            Explain).ConfigureAwait(false);
        if (done)
        {
            this.Pending = null;
            if (action.Kind is not (RoomActionKind.Close or RoomActionKind.Reopen))
            {
                await this.LoadMembersAsync(ct).ConfigureAwait(false);
            }
        }

        // Also after a refusal: somebody else may have changed the room since it was listed.
        await this.RefreshSelectedAsync(client, ct).ConfigureAwait(false);
        return done;
    }

    private static Task<OpStatus> Send(IRoomAdministrationSocketClient client, Guid roomId, RoomAction action, CancellationToken ct)
        => action.Kind switch
        {
            RoomActionKind.AppointOwner => client.SetRoleAsync(roomId, action.MemberId, RoomMemberRole.Owner, ct),
            RoomActionKind.RemoveOwner => client.SetRoleAsync(roomId, action.MemberId, RoomMemberRole.Member, ct),
            RoomActionKind.AddMember => client.AddMembersAsync(roomId, [action.MemberId], ct),
            RoomActionKind.RemoveMember => client.RemoveMemberAsync(roomId, action.MemberId, ct),
            RoomActionKind.Close => client.SetClosedAsync(roomId, true, ct),
            RoomActionKind.Reopen => client.SetClosedAsync(roomId, false, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

    private static string Explain(OpStatus status)
        => status switch
        {
            OpStatus.Forbidden => "Rooms_Error_Forbidden",
            OpStatus.NotFound => "Rooms_Error_Gone",
            OpStatus.Ok or OpStatus.Unauthorized or OpStatus.Invalid or OpStatus.Conflict or OpStatus.RateLimited
                or OpStatus.Unavailable or OpStatus.Fault => ScreenErrors.ForStatus(status),
            _ => ScreenErrors.ForStatus(status),
        };

    private Task<AdministeredRoomsOutcome> ListAsync(IRoomAdministrationSocketClient client, string query, Guid after, CancellationToken ct)
    {
        string text = query.Trim();
        return client.ListRoomsAsync(
            text.Length > MaxQueryLength ? text[..MaxQueryLength] : text,
            this.Kind,
            this.Filter,
            after,
            PageSize,
            ct);
    }

    private Task FetchMembersAsync(Guid after, CancellationToken ct)
    {
        IRoomAdministrationSocketClient? client = _client();
        if (client is null || this.Selected is not { } room)
        {
            return Task.CompletedTask;
        }

        return _memberLoads.RunAsync(
            v => this.IsLoadingMembers = v,
            k => this.MembersErrorKey = k,
            async ticket =>
            {
                AdministeredRoomMembersOutcome page = await client.ListMembersAsync(room.RoomId, after, PageSize, ct).ConfigureAwait(false);
                if (!_memberLoads.IsCurrent(ticket))
                {
                    return;
                }

                if (after == Guid.Empty)
                {
                    _members.Clear();
                    this.HasMoreMembers = false;
                }

                if (page.Status != OpStatus.Ok)
                {
                    this.MembersErrorKey = Explain(page.Status);
                    return;
                }

                _members.AddRange(page.Members);
                this.HasMoreMembers = page.HasMore;
            },
            ct);
    }

    // The list by the room's name, without the filters it may no longer match.
    private async Task RefreshSelectedAsync(IRoomAdministrationSocketClient client, CancellationToken ct)
    {
        if (this.Selected is not { } room)
        {
            return;
        }

        try
        {
            AdministeredRoomsOutcome page = await client
                .ListRoomsAsync(room.Name, AdministeredRoomKindFilter.Any, AdministeredRoomFilter.None, Guid.Empty, 100, ct)
                .ConfigureAwait(false);
            if (this.Selected?.RoomId != room.RoomId || page.Rooms.FirstOrDefault(r => r.RoomId == room.RoomId) is not { } fresh)
            {
                return;
            }

            this.Selected = fresh;
            int index = _rooms.FindIndex(r => r.RoomId == fresh.RoomId);
            if (index >= 0)
            {
                _rooms[index] = fresh;
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            // The facts stay as they were; reloading the list reads them again.
        }
    }
}
