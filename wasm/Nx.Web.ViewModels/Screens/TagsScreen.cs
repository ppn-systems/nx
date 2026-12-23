// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the <c>/tags</c> page: the organization's tag catalog, the editor and the archive confirmation.
/// A change push carries the whole catalog; it updates the list and never the text being typed.
/// </summary>
public sealed class TagsScreen : IDisposable
{
    /// <summary>Most active tags the server accepts.</summary>
    public const int MaxActiveTags = 200;

    /// <summary>Longest accepted name.</summary>
    public const int MaxNameLength = 40;

    private readonly LoadSequence _loads = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<ITagSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private IReadOnlyList<TagSnapshot> _tags = [];
    private ITagSocketClient? _attached;
    private IDisposable? _subscription;
    private long _pushes;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live tag client.</param>
    /// <param name="can">Permission check used to hide command buttons.</param>
    public TagsScreen(Func<ITagSocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Raised after a change push.</summary>
    public event Action? Changed;

    /// <summary>Gets the tags in use, in the server's order.</summary>
    public IReadOnlyList<TagSnapshot> Active => [.. _tags.Where(static t => !t.IsArchived)];

    /// <summary>Gets the archived tags.</summary>
    public IReadOnlyList<TagSnapshot> Archived => [.. _tags.Where(static t => t.IsArchived)];

    /// <summary>Gets a value indicating whether the catalog arrived at least once.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the member may create, change and archive tags.</summary>
    public bool CanManage => _can(AdminPermissions.ConversationAssign);

    /// <summary>Gets the open editor, or null.</summary>
    public TagDraft? Draft { get; private set; }

    /// <summary>Gets the localization key of the last editor error, or null.</summary>
    public string? EditorErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether somebody else changed the tag being edited since the editor opened.</summary>
    public bool ChangedElsewhere
        => !this.IsBusy && this.Draft?.Original is { } original && this.Find(original.TagId) is { } current && !Same(original, current);

    /// <summary>Gets the localization key of the warning shown while <see cref="ChangedElsewhere"/>.</summary>
    public string ChangedElsewhereKey
        => this.Draft?.Original is { IsArchived: false } original && this.Find(original.TagId) is { IsArchived: true }
            ? "Tags_ArchivedElsewhere"
            : "Tags_ChangedElsewhere";

    /// <summary>Gets the localization key of the message for the last successful save.</summary>
    public string SavedToastKey { get; private set; } = "Toast_TagSaved";

    /// <summary>Gets the tag awaiting the archive confirmation, or null.</summary>
    public TagSnapshot? PendingArchive { get; private set; }

    /// <summary>Gets a value indicating whether the tag awaiting the archive confirmation was changed since it was asked about.</summary>
    public bool PendingArchiveChanged
        => !this.IsBusy && this.PendingArchive is { } pending && this.Find(pending.TagId) is { } current && !Same(pending, current);

    /// <summary>Gets the localization key of the last archive error, or null.</summary>
    public string? ArchiveErrorKey { get; private set; }

    /// <summary>Gets the localization key of the last failed restore, or null.</summary>
    public string? RestoreErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Subscribes to changes and loads the catalog with one request, archived tags included.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        ITagSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        this.Attach(client);
        long pushes = _pushes;
        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ListErrorKey = k,
            async ticket =>
            {
                ListTagsOutcome outcome = await client.ListTagsAsync(true, ct).ConfigureAwait(false);

                // A push that arrived while waiting is newer than this reply.
                if (!_loads.IsCurrent(ticket) || pushes != _pushes)
                {
                    return;
                }

                if (outcome.IsOk)
                {
                    _tags = outcome.Tags;
                    this.IsLoaded = true;
                }
                else
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(outcome.Status);
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opens the editor for a new tag.</summary>
    public void OpenCreate()
    {
        this.Draft = new TagDraft();
        this.EditorErrorKey = null;
    }

    /// <summary>Opens the editor for an existing tag.</summary>
    public void OpenEdit(TagSnapshot tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        this.Draft = new TagDraft { Original = tag, Name = tag.Name, ColorArgb = tag.ColorArgb };
        this.EditorErrorKey = null;
    }

    /// <summary>Closes the editor.</summary>
    public void CloseEditor() => this.Draft = null;

    /// <summary>Replaces what was typed with the other person's version.</summary>
    public void TakeTheirs()
    {
        if (this.Draft?.Original is { } original && this.Find(original.TagId) is { } current)
        {
            this.OpenEdit(current);
        }
    }

    /// <summary>Keeps what was typed; the next save replaces the other person's version.</summary>
    public void KeepMine()
    {
        if (this.Draft?.Original is { } original && this.Find(original.TagId) is { } current)
        {
            this.Draft.Original = current;
        }
    }

    /// <summary>Saves the editor; on failure it stays open with what was typed.</summary>
    public async Task<bool> SaveAsync(CancellationToken ct = default)
    {
        ITagSocketClient? client = _client();
        TagDraft? draft = this.Draft;
        if (client is null || draft is null || this.IsBusy || this.ChangedElsewhere)
        {
            return false;
        }

        string name = draft.Name.Trim();
        if (name.Length is < 1 or > MaxNameLength)
        {
            this.EditorErrorKey = "Tags_Error_Name";
            return false;
        }

        if (draft.TagId == Guid.Empty && this.Active.Count >= MaxActiveTags)
        {
            this.EditorErrorKey = "Tags_Error_Limit";
            return false;
        }

        bool saved = await _command.RunAsync(
            async () => (await client.UpsertTagAsync(draft.TagId, name, draft.ColorArgb, ct).ConfigureAwait(false)).Status,
            k => this.EditorErrorKey = k,
            ct,
            static status => Explain(status, "Tags_Error_Duplicate", "Tags_Error_Invalid")).ConfigureAwait(false);
        if (!saved)
        {
            return false;
        }

        this.Draft = null;
        await this.LoadAsync(ct).ConfigureAwait(false);

        // Saving an archived tag does not bring it back; say so.
        this.SavedToastKey = this.Find(draft.TagId) is { IsArchived: true } ? "Toast_TagSavedArchived" : "Toast_TagSaved";
        return true;
    }

    /// <summary>Asks to confirm archiving.</summary>
    public void RequestArchive(TagSnapshot tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        this.PendingArchive = tag;
        this.ArchiveErrorKey = null;
        this.RestoreErrorKey = null;
    }

    /// <summary>Closes the archive confirmation.</summary>
    public void CancelArchive() => this.PendingArchive = null;

    /// <summary>Archives the confirmed tag.</summary>
    public async Task<bool> ConfirmArchiveAsync(CancellationToken ct = default)
    {
        ITagSocketClient? client = _client();
        TagSnapshot? tag = this.PendingArchive;
        if (client is null || tag is null || this.IsBusy)
        {
            return false;
        }

        if (!await _command.RunAsync(
            () => client.ArchiveTagAsync(tag.TagId, true, ct),
            k => this.ArchiveErrorKey = k,
            ct).ConfigureAwait(false))
        {
            return false;
        }

        this.PendingArchive = null;
        await this.LoadAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Puts an archived tag back into use.</summary>
    public async Task<bool> RestoreAsync(TagSnapshot tag, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ITagSocketClient? client = _client();
        if (client is null || this.IsBusy)
        {
            return false;
        }

        if (!await _command.RunAsync(
            () => client.ArchiveTagAsync(tag.TagId, false, ct),
            k => this.RestoreErrorKey = k,
            ct,
            static status => Explain(status, "Tags_Error_RestoreDuplicate", "Tags_Error_Limit")).ConfigureAwait(false))
        {
            return false;
        }

        await this.LoadAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public void Dispose() => _subscription?.Dispose();

    private static string Explain(OpStatus status, string conflict, string invalid)
        => status == OpStatus.Conflict ? conflict : status == OpStatus.Invalid ? invalid : ScreenErrors.ForStatus(status);

    private static bool Same(TagSnapshot a, TagSnapshot b)
        => a.Name == b.Name && a.ColorArgb == b.ColorArgb && a.IsArchived == b.IsArchived;

    private TagSnapshot? Find(Guid tagId) => _tags.FirstOrDefault(t => t.TagId == tagId);

    private void Attach(ITagSocketClient client)
    {
        if (ReferenceEquals(client, _attached))
        {
            return;
        }

        _subscription?.Dispose();
        _attached = client;
        _subscription = client.SubscribeTagsChanged(tags =>
        {
            _pushes++;
            _tags = tags;
            this.IsLoaded = true;
            this.ListErrorKey = null;
            this.Changed?.Invoke();
        });
    }
}
