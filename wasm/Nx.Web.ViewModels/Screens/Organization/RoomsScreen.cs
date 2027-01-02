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
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Administration;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Identity;
using Nx.Socket.Identity.Abstractions;
using Nx.Web.ViewModels.Screens.People;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>
/// State of the <c>/rooms</c> page: the list of the organization's channels and the panel of one room with its members.
/// It never asks for and never holds a message.
/// </summary>
public sealed class RoomsScreen : IDisposable
{
    /// <summary>Longest search text sent.</summary>
    public const int MaxQueryLength = 128;

    private const string ByName = "name";
    private const string ByMembers = "members";
    private const string ByActivity = "activity";

    private readonly LoadSequence _listLoads = new();
    private readonly LoadSequence _memberLoads = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<IRoomAdministrationSocketClient?> _client;
    private readonly Func<Guid> _callerId;
    private readonly TimeProvider _time;
    private readonly List<AdministeredRoomSnapshot> _rooms = [];
    private readonly List<RoomMemberSnapshot> _members = [];

    // The search as it was sent; what is typed since counts once it is sent too.
    private string _query = string.Empty;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live room-administration client.</param>
    /// <param name="directory">Accessor of the live member client, for the person search.</param>
    /// <param name="callerId">Accessor of the signed-in member's id.</param>
    /// <param name="time">Clock of the person search and of the member search.</param>
    public RoomsScreen(
        Func<IRoomAdministrationSocketClient?> client,
        Func<IMemberSocketClient?> directory,
        Func<Guid> callerId,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(callerId);
        _client = client;
        _callerId = callerId;
        _time = time ?? TimeProvider.System;
        this.Search = new MemberSearch(directory, time);
    }

    /// <summary>Gets or sets the search text; <see cref="SearchAsync"/> applies it.</summary>
    public string Query { get; set; } = string.Empty;

    /// <summary>Gets the kind of channel shown.</summary>
    public AdministeredRoomKindFilter Kind { get; private set; }

    /// <summary>Gets the narrowing filters in effect.</summary>
    public AdministeredRoomFilter Filter { get; private set; }

    /// <summary>Gets the page, size and order of the list of channels.</summary>
    public PageState Pages { get; } = new(ByName, false, ByName, ByMembers, ByActivity);

    /// <summary>Gets the page of the members of the open room; their order and size are fixed.</summary>
    public PageState MemberPages { get; } = new();

    /// <summary>Gets the channels of the page shown.</summary>
    public IReadOnlyList<AdministeredRoomSnapshot> Rooms => _rooms;

    /// <summary>Gets how many channels match the search and filters.</summary>
    public PagedTotal Total { get; private set; }

    /// <summary>Gets a value indicating whether the sent search holds text, which never goes into an address.</summary>
    public bool HasFreeText => Sent(_query).Length > 0;

    /// <summary>Gets a value indicating whether the list arrived for the current search and filters.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether a page is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets the room shown in the panel, or null while the list is shown.</summary>
    public AdministeredRoomSnapshot? Selected { get; private set; }

    /// <summary>Gets the loaded members of <see cref="Selected"/>, in the server's order: owners first, then by name.</summary>
    public IReadOnlyList<RoomMemberSnapshot> Members => _members;

    /// <summary>Gets the text searched for among the members of <see cref="Selected"/>, as typed.</summary>
    public string MemberQuery { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether the last answer was to a search, so an empty one means nobody matches.</summary>
    public bool IsMemberSearchAnswer { get; private set; }

    /// <summary>Gets how many members match the member search.</summary>
    public PagedTotal MembersTotal { get; private set; }

    /// <summary>Gets a value indicating whether members are loading.</summary>
    public bool IsLoadingMembers { get; private set; }

    /// <summary>Gets the localization key of the last member list error, or null.</summary>
    public string? MembersErrorKey { get; private set; }

    /// <summary>Gets the person search used to add a member.</summary>
    public MemberSearch Search { get; }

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

    /// <summary>
    /// Loads the page shown with one request. A page past the end is left for the last one there is, which is asked for
    /// in turn.
    /// </summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IRoomAdministrationSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        await _listLoads.RunAsync(
            v => this.IsLoading = v,
            k => this.ListErrorKey = k,
            async ticket =>
            {
                while (true)
                {
                    AdministeredRoomsOutcome page;
                    try
                    {
                        page = await client
                            .ListRoomsPageAsync(Sent(_query), this.Kind, this.Filter, this.Pages.Page, this.SortOrder, this.Pages.Descending, this.Pages.Size, ct)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex) when (_listLoads.IsCurrent(ticket) && ScreenErrors.IsTransport(ex, ct))
                    {
                        // The rows of another page are not an answer to this one.
                        this.Forget();
                        throw;
                    }

                    if (!_listLoads.IsCurrent(ticket))
                    {
                        return;
                    }

                    if (page.Status != OpStatus.Ok)
                    {
                        this.Forget();
                        this.ListErrorKey = ScreenErrors.ForStatus(page.Status);
                        return;
                    }

                    if (this.Pages.Correct(page.Rooms.Count, page.Total.Total))
                    {
                        continue;
                    }

                    _rooms.Clear();
                    _rooms.AddRange(page.Rooms);
                    this.Total = page.Total;
                    this.IsLoaded = true;
                    return;
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Applies the typed search and shows its first page.</summary>
    public Task SearchAsync(CancellationToken ct = default)
    {
        _query = this.Query;
        return this.AskAnewAsync(ct);
    }

    /// <summary>Shows public channels, private channels or both.</summary>
    public Task SetKindAsync(AdministeredRoomKindFilter kind, CancellationToken ct = default)
    {
        this.Kind = kind;
        return this.AskAnewAsync(ct);
    }

    /// <summary>Switches one narrowing filter on or off.</summary>
    public Task SetFilterAsync(AdministeredRoomFilter filter, bool on, CancellationToken ct = default)
    {
        this.Filter = on ? this.Filter | filter : this.Filter & ~filter;
        return this.AskAnewAsync(ct);
    }

    /// <summary>Takes every filter off, and the search text too when <paramref name="search"/> is set.</summary>
    public Task ClearAsync(bool search, CancellationToken ct = default)
    {
        this.Kind = AdministeredRoomKindFilter.Any;
        this.Filter = AdministeredRoomFilter.None;
        if (search)
        {
            this.Query = _query = string.Empty;
        }

        return this.AskAnewAsync(ct);
    }

    /// <summary>Shows another page of channels.</summary>
    public Task TurnAsync(int page, CancellationToken ct = default)
    {
        this.Pages.Turn(page);
        return this.LoadAsync(ct);
    }

    /// <summary>Changes how many channels one page holds.</summary>
    public Task ResizeAsync(int size, CancellationToken ct = default)
    {
        this.Pages.Resize(size);
        return this.LoadAsync(ct);
    }

    /// <summary>
    /// Orders the channels by <paramref name="order"/>. The order shown turns around; a new one starts with names from A,
    /// and with most members or latest activity first.
    /// </summary>
    public Task SortAsync(AdministeredRoomSort order, CancellationToken ct = default)
    {
        bool descending = order == this.SortOrder ? !this.Pages.Descending : order != AdministeredRoomSort.Name;
        this.Pages.OrderBy(Word(order), descending);
        return this.LoadAsync(ct);
    }

    /// <summary>Gets the order of the list of channels.</summary>
    public AdministeredRoomSort SortOrder => this.Pages.Order switch
    {
        ByMembers => AdministeredRoomSort.Members,
        ByActivity => AdministeredRoomSort.LastActivity,
        _ => AdministeredRoomSort.Name,
    };

    /// <summary>
    /// Takes the filters, order and page from <paramref name="address"/>. The search text is not in it and stays. True
    /// when what is to be shown changed.
    /// </summary>
    public bool Read(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        (AdministeredRoomKindFilter, AdministeredRoomFilter, int, int, string, bool) before = (this.Kind, this.Filter, this.Pages.Page, this.Pages.Size, this.Pages.Order, this.Pages.Descending);
        int start = address.IndexOf('?', StringComparison.Ordinal);
        string[] said = start < 0 ? [] : address[(start + 1)..].Split('#')[0].Split('&', StringSplitOptions.RemoveEmptyEntries);
        this.Kind = said.Contains("kind=public") ? AdministeredRoomKindFilter.Public
            : said.Contains("kind=private") ? AdministeredRoomKindFilter.Private
            : AdministeredRoomKindFilter.Any;
        this.Filter = (said.Contains("owner=none") ? AdministeredRoomFilter.WithoutOwner : AdministeredRoomFilter.None)
            | (said.Contains("idle=1") ? AdministeredRoomFilter.Inactive : AdministeredRoomFilter.None)
            | (said.Contains("closed=1") ? AdministeredRoomFilter.Closed : AdministeredRoomFilter.None);
        this.Pages.Read(address, this.HasFreeText);
        return before != (this.Kind, this.Filter, this.Pages.Page, this.Pages.Size, this.Pages.Order, this.Pages.Descending);
    }

    /// <summary>The address of the list as it is shown, or of another of its pages. It never holds the search text.</summary>
    public string Address(int? page = null)
    {
        List<string> said = [];
        if (this.Kind != AdministeredRoomKindFilter.Any)
        {
            said.Add(this.Kind == AdministeredRoomKindFilter.Public ? "kind=public" : "kind=private");
        }

        if ((this.Filter & AdministeredRoomFilter.WithoutOwner) != 0)
        {
            said.Add("owner=none");
        }

        if ((this.Filter & AdministeredRoomFilter.Inactive) != 0)
        {
            said.Add("idle=1");
        }

        if ((this.Filter & AdministeredRoomFilter.Closed) != 0)
        {
            said.Add("closed=1");
        }

        string filtered = said.Count == 0 ? "rooms" : "rooms?" + string.Join('&', said);
        return this.Pages.Write(filtered, this.HasFreeText, page);
    }

    /// <summary>Opens the panel of one room and loads its first page of members.</summary>
    public Task OpenAsync(AdministeredRoomSnapshot room, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        this.Selected = room;
        this.Pending = null;
        this.ActionErrorKey = null;
        this.PickNoticeKey = null;
        this.Search.Close();
        this.MemberQuery = string.Empty;
        this.IsMemberSearchAnswer = false;
        _members.Clear();
        this.MembersTotal = default;
        this.MemberPages.Restart();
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
        this.ForgetMembers();
    }

    /// <summary>Loads the page shown of the members of the open room again, for the same search.</summary>
    public Task LoadMembersAsync(CancellationToken ct = default) => this.FetchMembersAsync(TimeSpan.Zero, ct);

    /// <summary>Searches the members of the open room for <paramref name="text"/> once typing pauses.</summary>
    public Task SetMemberQueryAsync(string? text, CancellationToken ct = default)
    {
        string query = text ?? string.Empty;
        if (this.Selected is null || query == this.MemberQuery)
        {
            return Task.CompletedTask;
        }

        bool same = Sent(query) == Sent(this.MemberQuery);
        this.MemberQuery = query;
        if (same)
        {
            return Task.CompletedTask;
        }

        this.MemberPages.Restart();
        return this.FetchMembersAsync(MemberSearch.Debounce, ct);
    }

    /// <summary>Shows another page of members.</summary>
    public Task TurnMembersAsync(int page, CancellationToken ct = default)
    {
        this.MemberPages.Turn(page);
        return this.LoadMembersAsync(ct);
    }

    /// <summary>Takes the person picked in the search: asks to confirm, or says why they cannot be added.</summary>
    public void Pick(Guid memberId)
    {
        string name = this.Search.Results.FirstOrDefault(m => m.MemberId == memberId)?.DisplayName ?? string.Empty;
        this.PickNoticeKey = this.IsCaller(memberId)
            ? "Rooms_SelfAdd"
            : _members.Exists(m => m.MemberId == memberId) ? "Rooms_AlreadyMember" : null;
        if (this.PickNoticeKey is null && this.CanAdd)
        {
            this.Ask(new RoomAction(RoomActionKind.AddMember, memberId, name));
        }
    }

    /// <summary>Asks to confirm <paramref name="action"/>.</summary>
    public void Ask(RoomAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        this.Pending = action with
        {
            HidesHistoryFromLaterMembers = action.Kind is RoomActionKind.AddMember or RoomActionKind.AppointOwner
                && this.Selected?.Kind == RoomKind.PrivateChannel,
        };
        this.ActionErrorKey = null;
    }

    /// <summary>Closes the confirmation.</summary>
    public void Cancel() => this.Pending = null;

    /// <inheritdoc />
    public void Dispose()
    {
        // A member search still waiting for its pause is not sent.
        _ = _memberLoads.Begin();
        this.Search.Dispose();
    }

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
                or OpStatus.Unavailable or OpStatus.Fault or OpStatus.Stale => ScreenErrors.ForStatus(status),
            _ => ScreenErrors.ForStatus(status),
        };

    private static string Sent(string query)
    {
        string text = query.Trim();
        return text.Length > MaxQueryLength ? text[..MaxQueryLength] : text;
    }

    private static string Word(AdministeredRoomSort order) => order switch
    {
        AdministeredRoomSort.Members => ByMembers,
        AdministeredRoomSort.LastActivity => ByActivity,
        AdministeredRoomSort.Name => ByName,
        _ => ByName,
    };

    private Task AskAnewAsync(CancellationToken ct)
    {
        this.Pages.Restart();
        // What is shown answers another question.
        this.Forget();
        return this.LoadAsync(ct);
    }

    private void Forget()
    {
        _rooms.Clear();
        this.Total = default;
        this.IsLoaded = false;
    }

    // The ticket is taken before the pause, so an answer to an earlier text is dropped as soon as the text changes.
    private Task FetchMembersAsync(TimeSpan pause, CancellationToken ct)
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
                if (pause > TimeSpan.Zero)
                {
                    await Task.Delay(pause, _time, ct).ConfigureAwait(false);
                    if (!_memberLoads.IsCurrent(ticket))
                    {
                        return;
                    }
                }

                string query = Sent(this.MemberQuery);
                while (true)
                {
                    AdministeredRoomMembersOutcome page;
                    try
                    {
                        page = await client
                            .ListMembersPageAsync(room.RoomId, query, this.MemberPages.Page, this.MemberPages.Size, ct)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex) when (_memberLoads.IsCurrent(ticket) && ScreenErrors.IsTransport(ex, ct))
                    {
                        // The rows of an earlier question are not an answer to this one.
                        this.ForgetMembers();
                        throw;
                    }

                    if (!_memberLoads.IsCurrent(ticket))
                    {
                        return;
                    }

                    if (page.Status != OpStatus.Ok)
                    {
                        this.ForgetMembers();
                        this.MembersErrorKey = Explain(page.Status);
                        return;
                    }

                    if (this.MemberPages.Correct(page.Members.Count, page.Total.Total))
                    {
                        continue;
                    }

                    _members.Clear();
                    _members.AddRange(page.Members);
                    this.MembersTotal = page.Total;
                    this.IsMemberSearchAnswer = query.Length > 0;
                    return;
                }
            },
            ct);
    }

    private void ForgetMembers()
    {
        _members.Clear();
        this.MembersTotal = default;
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
                .ListRoomsPageAsync(room.Name, AdministeredRoomKindFilter.Any, AdministeredRoomFilter.None, 1, default, descending: false, 100, ct)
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
