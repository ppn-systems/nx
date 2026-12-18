// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private readonly List<AddMemberCandidateViewModel> _allAddCandidates = [];

    /// <summary>True when the Mute Conversation duration modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsMuteModalOpen { get; set; }

    /// <summary>Selected mute duration index (<c>0</c>=1h, <c>1</c>=4h, <c>2</c>=8AM, <c>3</c>=Until on).</summary>
    [ObservableProperty]
    public partial int SelectedMuteOptionIndex { get; set; }

    /// <summary>True when the Add Members modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsAddMembersOpen { get; set; }

    /// <summary>Search query inside the Add Members modal.</summary>
    [ObservableProperty]
    public partial string AddMembersSearchQuery { get; set; } = string.Empty;

    /// <summary>Number of newly selected candidates to add.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirmAddMembers))]
    public partial int SelectedAddMembersCount { get; set; }

    /// <summary>True when at least one candidate is checked in the Add Members modal.</summary>
    public bool CanConfirmAddMembers => this.SelectedAddMembersCount > 0;

    /// <summary>Filtered candidates inside the Add Members modal.</summary>
    public ObservableRangeList<AddMemberCandidateViewModel> AddMemberCandidates { get; } = [];

    /// <summary>True when the Edit Group Profile modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsEditRoomProfileOpen { get; set; }

    /// <summary>Editable group name input.</summary>
    [ObservableProperty]
    public partial string EditRoomName { get; set; } = string.Empty;

    /// <summary>Editable group topic/description input.</summary>
    [ObservableProperty]
    public partial string EditRoomTopic { get; set; } = string.Empty;

    /// <summary>Uploaded S3 avatar object ID for the edited group.</summary>
    [ObservableProperty]
    public partial Guid EditRoomAvatarObjectId { get; set; }

    /// <summary>Preview bytes for the edited group avatar.</summary>
    [ObservableProperty]
    public partial byte[]? EditRoomAvatarBytes { get; set; }

    partial void OnAddMembersSearchQueryChanged(string value)
    {
        _ = value;
        this.FilterAddMemberCandidates();
    }

    [RelayCommand]
    private async Task OpenMuteOrUnmuteAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        if (room.IsMuted)
        {
            OpStatus status = await _session
                .SetRoomPreferenceAsync(room.RoomId, room.IsPinned, 0L, room.IsHidden)
                .ConfigureAwait(true);

            if (status == OpStatus.Ok)
            {
                _cache.UpdateRoom(room with { MutedUntilUtc = null, IsMuted = false });
                this.IsActiveRoomMuted = false;
                this.RefreshConversationList();
            }

            return;
        }

        this.SelectedMuteOptionIndex = 0;
        this.IsMuteModalOpen = true;
    }

    [RelayCommand]
    private void CloseMuteModal() => this.IsMuteModalOpen = false;

    [RelayCommand]
    private void SelectMuteOption(int index) => this.SelectedMuteOptionIndex = index;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmMuteAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            this.IsMuteModalOpen = false;
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset mutedUntilUtc = this.SelectedMuteOptionIndex switch
        {
            0 => now.AddHours(1),
            1 => now.AddHours(4),
            2 => ComputeNext8AmUtc(now),
            _ => DateTimeOffset.MaxValue,
        };
        long mutedUntilMs = this.SelectedMuteOptionIndex == 3 ? -1L : mutedUntilUtc.ToUnixTimeMilliseconds();

        OpStatus status = await _session
            .SetRoomPreferenceAsync(room.RoomId, room.IsPinned, mutedUntilMs, room.IsHidden)
            .ConfigureAwait(true);

        this.IsMuteModalOpen = false;
        if (status == OpStatus.Ok)
        {
            _cache.UpdateRoom(room with { MutedUntilUtc = mutedUntilUtc, IsMuted = true });
            this.IsActiveRoomMuted = true;
            this.RefreshConversationList();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenAddMembersAsync(CancellationToken ct)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || !this.IsGroupOrChannel)
        {
            return;
        }

        this.AddMembersSearchQuery = string.Empty;
        this.IsAddMembersOpen = true;

        HashSet<Guid> joined = [];
        for (int i = 0; i < _cache.ActiveMembers.Count; i++)
        {
            _ = joined.Add(_cache.ActiveMembers[i].MemberId);
        }

        List<AddMemberCandidateViewModel> loaded = await MemberDirectoryPicker
            .LoadCandidatesAsync(
                _session,
                this.Account.MemberId,
                joined,
                preselectedPeerId: null,
                _loc.AddMembersJoinedLabel,
                this.UpdateSelectedAddMembersCount,
                ct)
            .ConfigureAwait(true);

        _allAddCandidates.Clear();
        _allAddCandidates.AddRange(loaded);

        this.UpdateSelectedAddMembersCount();
        this.FilterAddMemberCandidates();
    }

    [RelayCommand]
    private void CloseAddMembers() => this.IsAddMembersOpen = false;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAddMembersAsync(CancellationToken ct)
    {
        if (this.ActiveRoomId == Guid.Empty)
        {
            this.IsAddMembersOpen = false;
            return;
        }

        List<Guid> toAdd = [];
        for (int i = 0; i < _allAddCandidates.Count; i++)
        {
            if (_allAddCandidates[i].IsSelected && _allAddCandidates[i].CanSelect)
            {
                toAdd.Add(_allAddCandidates[i].MemberId);
            }
        }

        if (toAdd.Count == 0)
        {
            this.IsAddMembersOpen = false;
            return;
        }

        OpStatus status = await _session.AddRoomMembersAsync(this.ActiveRoomId, toAdd, ct).ConfigureAwait(true);
        this.IsAddMembersOpen = false;
        if (status == OpStatus.Ok)
        {
            IReadOnlyList<ConversationMemberItem> members = await this.ReloadActiveRoomMembersAsync(ct).ConfigureAwait(true);
            this.ActiveRoomMemberCountText = _loc.FormatMemberCount(members.Count);
        }
    }

    [RelayCommand]
    private async Task HeaderEditOrProfileAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        if (this.IsOmnichannelRoom)
        {
            this.BeginEditCustomerInfo();
            return;
        }

        if (!this.IsGroupOrChannel && room.PeerMemberId != Guid.Empty)
        {
            await this.OpenMemberProfileCoreAsync(room.PeerMemberId).ConfigureAwait(true);
            return;
        }

        if (!this.CanEditActiveRoomInfo)
        {
            return;
        }

        this.EditRoomName = room.Title;
        this.EditRoomTopic = room.Topic;
        this.EditRoomAvatarObjectId = room.AvatarObjectId;
        this.EditRoomAvatarBytes = this.ActiveRoomAvatarBytes;
        this.IsEditRoomProfileOpen = true;
    }

    [RelayCommand]
    private void CloseEditRoomProfile() => this.IsEditRoomProfileOpen = false;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickEditRoomAvatarAsync(CancellationToken ct)
    {
        if (this.ActiveRoomId == Guid.Empty)
        {
            return;
        }

        PickedMediaFile? file = await _filePickerService.PickImageAsync(ct).ConfigureAwait(true);
        if (file is null)
        {
            return;
        }

        (OpStatus status, Guid objectId) = await _session.UploadRoomAvatarAsync(this.ActiveRoomId, file, ct).ConfigureAwait(true);
        if (status == OpStatus.Ok && objectId != Guid.Empty)
        {
            this.EditRoomAvatarObjectId = objectId;
            this.EditRoomAvatarBytes = file.Data;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SaveEditRoomProfileAsync(CancellationToken ct)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        string name = (this.EditRoomName ?? string.Empty).Trim();
        if (room is null || string.IsNullOrEmpty(name))
        {
            return;
        }

        string topic = (this.EditRoomTopic ?? string.Empty).Trim();
        OpStatus status = await _session
            .UpdateRoomProfileAsync(room.RoomId, name, topic, this.EditRoomAvatarObjectId, ct)
            .ConfigureAwait(true);

        this.IsEditRoomProfileOpen = false;
        if (status == OpStatus.Ok)
        {
            ConversationRoomItem updated = room with
            {
                Title = name,
                Topic = topic,
                AvatarObjectId = this.EditRoomAvatarObjectId,
            };
            _cache.UpdateRoom(updated);
            this.ActiveRoomTitle = name;
            this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(name);
            this.ActiveRoomAvatarBytes = this.EditRoomAvatarBytes;
            this.RefreshConversationList();
        }
    }

    [RelayCommand]
    private Task CreateGroupWithPeerAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is not null && room.PeerMemberId != Guid.Empty)
        {
            _preselectedPeerForNewGroup = room.PeerMemberId;
        }

        return this.OpenCreateChannelAsync(CancellationToken.None);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendImageAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        IReadOnlyList<PickedMediaFile> files = await _filePickerService.PickImagesAsync(ct).ConfigureAwait(true);
        if (files.Count == 0)
        {
            PickedMediaFile? single = await _filePickerService.PickImageAsync(ct).ConfigureAwait(true);
            if (single is not null)
            {
                this.StagePickedFile(single, isImage: true);
            }

            return;
        }

        for (int i = 0; i < files.Count; i++)
        {
            this.StagePickedFile(files[i], isImage: true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendFileAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        IReadOnlyList<PickedMediaFile> files = await _filePickerService.PickAttachmentFilesAsync(ct).ConfigureAwait(true);
        if (files.Count == 0)
        {
            PickedMediaFile? single = await _filePickerService.PickAttachmentFileAsync(ct).ConfigureAwait(true);
            if (single is not null)
            {
                this.StagePickedFile(single, isImage: false);
            }

            return;
        }

        for (int i = 0; i < files.Count; i++)
        {
            this.StagePickedFile(files[i], isImage: false);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAndSendFolderAsync(CancellationToken ct)
    {
        if (!this.IsComposerVisible)
        {
            return;
        }

        PickedMediaFile? zip = await _filePickerService.PickFolderAsZipAsync(ct).ConfigureAwait(true);
        if (zip is not null)
        {
            this.StagePickedFile(zip, isImage: false);
        }
    }

    private void StagePickedFile(PickedMediaFile file, bool isImage)
    {
        ChatAttachmentPreview preview = ChatAttachmentPreview.Create(
            Guid.Empty,
            file.FileName,
            file.ContentType,
            file.Data.LongLength,
            isImage ? file.Data : null,
            file.ImageWidth,
            file.ImageHeight);
        this.PendingAttachments.Add(new PendingAttachmentItemViewModel(preview, file, this.RemovePendingAttachment));
        this.NotifyPendingAttachmentsChanged();
    }

    private async Task TogglePinMessageCoreAsync(Guid messageId, bool isPinned)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        OpStatus status = await _session.SetMessagePinnedAsync(room.RoomId, messageId, isPinned).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            return;
        }

        if (_cache.TryGetRoomMessages(room.RoomId, out List<ChatMessageItem>? messages) && messages is not null)
        {
            string? pinnedBody = null;
            for (int i = 0; i < messages.Count; i++)
            {
                if (messages[i].MessageId == messageId)
                {
                    messages[i] = messages[i] with { IsPinned = isPinned };
                    pinnedBody = messages[i].Body;
                    break;
                }
            }

            if (isPinned && pinnedBody is not null)
            {
                this.HasPinnedBanner = true;
                this.PinnedBannerMessageId = messageId;
                this.PinnedBannerText = pinnedBody;
                _cache.UpdateRoom(room with { PinnedMessageId = messageId, PinnedMessagePreview = pinnedBody });
            }
            else if (!isPinned && this.PinnedBannerMessageId == messageId)
            {
                this.HasPinnedBanner = false;
                this.PinnedBannerMessageId = Guid.Empty;
                this.PinnedBannerText = string.Empty;
                _cache.UpdateRoom(room with { PinnedMessageId = null, PinnedMessagePreview = null });
            }

            this.RebuildTimeline(room);
        }
    }

    private async Task DownloadAttachmentAsync(Guid objectId, string fileName)
    {
        if (objectId == Guid.Empty)
        {
            return;
        }

        byte[]? bytes = await _session.DownloadObjectBytesAsync(objectId).ConfigureAwait(true);
        if (bytes is null)
        {
            return;
        }

        _ = await _filePickerService.SaveFileAsync(fileName, bytes).ConfigureAwait(true);
    }

    private async Task<byte[]?> ResolveAttachmentPayloadBytesAsync(
        Guid objectId,
        string fileName,
        byte[]? fallbackInlineBytes)
    {
        if (objectId != Guid.Empty)
        {
            byte[]? downloaded = await _session.DownloadObjectBytesAsync(objectId).ConfigureAwait(true);
            if (downloaded is { Length: > 0 })
            {
                return downloaded;
            }
        }

        if (fallbackInlineBytes is { Length: > 0 })
        {
            return fallbackInlineBytes;
        }

        return System.Text.Encoding.UTF8.GetBytes(fileName);
    }

    private async Task<string?> DownloadMessageAttachmentAsync(
        Guid messageId,
        Guid objectId,
        string fileName,
        byte[]? fallbackInlineBytes)
    {
        byte[]? bytes = await this.ResolveAttachmentPayloadBytesAsync(objectId, fileName, fallbackInlineBytes).ConfigureAwait(true);
        if (bytes is null)
        {
            return null;
        }

        string? savedPath = await _filePickerService.SaveFileWithPathAsync(fileName, bytes).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(savedPath))
        {
            _cache.SetSavedAttachmentPath(messageId, savedPath);
            _ = _session.SetSavedAttachmentPathAsync(messageId, savedPath, CancellationToken.None);
        }

        return savedPath;
    }

    private async Task<string?> OpenAttachmentFolderAsync(
        Guid messageId,
        Guid objectId,
        string fileName,
        byte[]? fallbackInlineBytes,
        string? existingLocalPath)
    {
        byte[]? bytes = string.IsNullOrWhiteSpace(existingLocalPath)
            ? await this.ResolveAttachmentPayloadBytesAsync(objectId, fileName, fallbackInlineBytes).ConfigureAwait(true)
            : [];
        if (bytes is null)
        {
            return null;
        }

        string? savedPath = await _filePickerService
            .SaveToDownloadsAndRevealAsync(fileName, bytes, existingLocalPath)
            .ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(savedPath))
        {
            _cache.SetSavedAttachmentPath(messageId, savedPath);
            _ = _session.SetSavedAttachmentPathAsync(messageId, savedPath, CancellationToken.None);
        }

        return savedPath;
    }

    private HashSet<Guid> GetAdminSenderIdSet()
    {
        HashSet<Guid> admins = [];
        for (int i = 0; i < _cache.ActiveMembers.Count; i++)
        {
            if (_cache.ActiveMembers[i].Role is RoomMemberRole.Owner or RoomMemberRole.Moderator)
            {
                _ = admins.Add(_cache.ActiveMembers[i].MemberId);
            }
        }

        return admins;
    }

    private void FilterAddMemberCandidates()
    {
        List<AddMemberCandidateViewModel> filtered = [];
        for (int i = 0; i < _allAddCandidates.Count; i++)
        {
            AddMemberCandidateViewModel c = _allAddCandidates[i];
            if (!VietnameseTextFolder.ContainsFolded(c.DisplayName, this.AddMembersSearchQuery)
                && !VietnameseTextFolder.ContainsFolded(c.RoleLabel, this.AddMembersSearchQuery))
            {
                continue;
            }

            filtered.Add(c);
        }

        this.AddMemberCandidates.ReplaceAll(filtered);
    }

    private void UpdateSelectedAddMembersCount()
    {
        int count = 0;
        for (int i = 0; i < _allAddCandidates.Count; i++)
        {
            if (_allAddCandidates[i].IsSelected && _allAddCandidates[i].CanSelect)
            {
                count++;
            }
        }

        this.SelectedAddMembersCount = count;
    }

    private static DateTimeOffset ComputeNext8AmUtc(DateTimeOffset nowUtc)
    {
        DateTime local = nowUtc.ToLocalTime().DateTime;
        DateTime targetLocal = local.Hour < 8
            ? local.Date.AddHours(8)
            : local.Date.AddDays(1).AddHours(8);
        return new DateTimeOffset(targetLocal, TimeZoneInfo.Local.GetUtcOffset(targetLocal)).ToUniversalTime();
    }
}
