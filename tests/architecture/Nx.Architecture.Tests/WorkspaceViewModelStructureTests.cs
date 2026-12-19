// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Caps the size of the <c>WorkspaceViewModel</c> facade so extracted concerns cannot grow back, and keeps the
/// extracted collaborators small and free of back-references to the facade.
/// </summary>
public sealed partial class WorkspaceViewModelStructureTests
{
    // measured at a9dc583 + prompt 84 changes, lowered by prompt 117 (support-status control removed); lower these when you extract more, never raise them.
    private const int MeasuredTotalLines = 3840;
    private const int MeasuredObservableProperties = 64;
    private const int MeasuredRelayCommands = 50;

    private static readonly Dictionary<string, int> s_measuredFileLines = new(StringComparer.Ordinal)
    {
        ["WorkspaceViewModel.Avatars.cs"] = 31,
        ["WorkspaceViewModel.Composer.cs"] = 575,
        ["WorkspaceViewModel.Connection.cs"] = 75,
        ["WorkspaceViewModel.Contacts.cs"] = 304,
        ["WorkspaceViewModel.Details.cs"] = 297,
        ["WorkspaceViewModel.Modals.cs"] = 116,
        ["WorkspaceViewModel.Omnichannel.cs"] = 293,
        ["WorkspaceViewModel.RoomModals.cs"] = 295,
        ["WorkspaceViewModel.Sidebar.cs"] = 277,
        ["WorkspaceViewModel.Timeline.cs"] = 349,
        ["WorkspaceViewModel.cs"] = 1201,
    };

    private static readonly string[] s_collaboratorFiles =
    [
        "MessageJumpCoordinator.cs",
        "ComposerMentionTracker.cs",
        "QuickReplyLibraryViewModel.cs",
        "OverseeViewModel.cs",
        "AddRoomMembersModalViewModel.cs",
        "WorkspacePreferences.cs",
        "MuteConversationModalViewModel.cs",
        "RoomNotifyLevelViewModel.cs",
        "EditRoomProfileModalViewModel.cs",
        "CreateGroupModalViewModel.cs",
        "NewDirectChatModalViewModel.cs",
        "IActiveRoomContext.cs",
        "OmnichannelAssignmentViewModel.cs",
        "OmnichannelMergeViewModel.cs",
        "RoomSharedMediaViewModel.cs",
        "RoomBoardViewModel.cs",
        "QuickBoardModalViewModel.cs",
        "SendContactModalViewModel.cs",
        "MessageDetailsModalViewModel.cs",
        "RoomInChatSearchViewModel.cs",
        "RoomManagementViewModel.cs",
        "RoomActionsViewModel.cs",
        "RoomMembersViewModel.cs",
        "DetailsDrawerViewModel.cs",
        "RoomPhotoViewerAdapter.cs",
        "ComposerAttachmentPolicy.cs",
        "RoomMuteCoordinator.cs",
    ];

    private static readonly string[] s_forbiddenInCollaborators =
    [
        "WorkspaceViewModel",
        "RoomStateCache",
        "IUIDispatcher",
        "Dispatcher",
        "Task.Run",
        "System.Reflection",
        "IsExternalSendUnavailable",
        "IsSendBlocked",
        "SendUnavailable",
        "ChannelAccountNotice",
    ];

    private static string WorkspaceFolder
        => Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace");

    [Fact]
    public void WorkspaceViewModel_StaysWithinMeasuredBudget()
    {
        List<string> violations = [];
        string[] files = Directory.GetFiles(WorkspaceFolder, "WorkspaceViewModel*.cs");
        string[] names = [.. files.Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];
        string[] expected = [.. s_measuredFileLines.Keys.Order(StringComparer.Ordinal)];
        if (!names.SequenceEqual(expected, StringComparer.Ordinal))
        {
            violations.Add($"WorkspaceViewModel*.cs set changed: [{string.Join(", ", names)}]");
        }

        int total = 0;
        int properties = 0;
        int commands = 0;
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            int lines = text.Count(c => c == '\n');
            total += lines;
            properties += ObservablePropertyAttribute().Count(text);
            commands += RelayCommandAttribute().Count(text);
            string name = Path.GetFileName(file);
            if (s_measuredFileLines.TryGetValue(name, out int cap) && lines > cap)
            {
                violations.Add($"{name}: {lines} lines > {cap}");
            }
        }

        if (total > MeasuredTotalLines)
        {
            violations.Add($"total lines {total} > {MeasuredTotalLines}");
        }

        if (properties > MeasuredObservableProperties)
        {
            violations.Add($"[ObservableProperty] {properties} > {MeasuredObservableProperties}");
        }

        if (commands > MeasuredRelayCommands)
        {
            violations.Add($"[RelayCommand] {commands} > {MeasuredRelayCommands}");
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void WorkspaceCollaborators_AreSmallAndDoNotReachBack()
    {
        List<string> violations = [];
        foreach (string name in s_collaboratorFiles)
        {
            string path = name == "IActiveRoomContext.cs"
                ? Path.Combine(WorkspaceFolder, "..", "Abstractions", name)
                : Path.Combine(WorkspaceFolder, name);
            if (!File.Exists(path))
            {
                violations.Add($"{name}: missing");
                continue;
            }

            string text = File.ReadAllText(path);
            int lines = text.Count(c => c == '\n');
            if (lines > 400)
            {
                violations.Add($"{name}: {lines} lines > 400");
            }

            foreach (string forbidden in s_forbiddenInCollaborators)
            {
                if (text.Contains(forbidden, StringComparison.Ordinal))
                {
                    violations.Add($"{name}: contains '{forbidden}'");
                }
            }

            if (name == "IActiveRoomContext.cs")
            {
                int getters = text.Split("{ get; }").Length - 1;
                if (getters != 3)
                {
                    violations.Add($"{name}: {getters} '{{ get; }}' members, expected exactly 3");
                }

                foreach (string widened in new[] { "{ get; set; }", "event ", "void " })
                {
                    if (text.Contains(widened, StringComparison.Ordinal))
                    {
                        violations.Add($"{name}: contains '{widened}'");
                    }
                }
            }

            if (name is "MuteConversationModalViewModel.cs" or "EditRoomProfileModalViewModel.cs")
            {
                if (!text.Contains("IActiveRoomContext", StringComparison.Ordinal))
                {
                    violations.Add($"{name}: does not use IActiveRoomContext");
                }

                if (text.Contains("Func<ConversationRoomItem?>", StringComparison.Ordinal))
                {
                    violations.Add($"{name}: still carries a Func<ConversationRoomItem?> delegate");
                }
            }

            // One constructor parameter plus the field that stores it; nothing else may be session-typed.
            int sessions = SessionType().Count(text);
            if (sessions > 2)
            {
                violations.Add($"{name}: {sessions} IWorkspaceSession occurrences (> 2)");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void WorkspaceViewModel_ConstructsEachCollaboratorInTheConstructor()
    {
        List<string> violations = [];
        string facade = File.ReadAllText(Path.Combine(WorkspaceFolder, "WorkspaceViewModel.cs"));
        if (!facade.Contains("this.QuickReplyLibrary = new", StringComparison.Ordinal)
            && !facade.Contains("QuickReplyLibrary = new", StringComparison.Ordinal))
        {
            violations.Add("QuickReplyLibrary is not constructed in WorkspaceViewModel.cs");
        }

        if (!facade.Contains("AddMembersModal = new", StringComparison.Ordinal))
        {
            violations.Add("AddMembersModal is not constructed in WorkspaceViewModel.cs");
        }

        foreach (string constructed in new[] { "MuteModal = new", "EditRoomProfileModal = new", "CreateGroupModal = new", "NewDirectChatModal = new", "OmnichannelAssignment = new", "SharedMedia = new", "Board = new", "QuickBoardModal = new", "SendContactModal = new", "MessageDetails = new", "InChatSearch = new", "Management = new", "RoomActions = new", "RoomMembers = new", "DetailsDrawer = new", "_photoViewer = new" })
        {
            if (!facade.Contains(constructed, StringComparison.Ordinal))
            {
                violations.Add($"{constructed} is not constructed in WorkspaceViewModel.cs");
            }
        }

        string[] movedMembers =
        [
            "QuickReplySearchQuery",
            "IsAddMembersOpen",
            "_allAddCandidates",
            "IsMuteModalOpen",
            "SelectedMuteOptionIndex",
            "IsEditRoomProfileOpen",
            "EditRoomName",
            "IsCreateChannelOpen",
            "NewChannelName",
            "_newGroupAvatarFile",
            "_allNewGroupCandidates",
            "IsNewDirectChatOpen",
            "FriendRequestGreeting",
            "_allDirectoryColleagues",
            "_autoRestoreDrafts",
            "_sendReadReceipts",
            "ComputeNext8AmUtc",
            "_omnichannelDirectoryCache",
            "OmnichannelAssignedAgents",
            "OmnichannelAssigneeCandidates",
            "AssigneeSearchQuery",
            "HasDetailsAssignee",
            "CanAssignActiveOmnichannelRoom",
            "CanAssignOmnichannelToSelf",
            "DetailsAssignee",
            "SyncAssignedAgentsVisuals",
            "RebuildAssigneeCandidates",
            "ApplyOmnichannelAssigneesAsync",
            "RaiseAssignRightChanged",
            "NotifyOmnichannelLocaleChanged",
            "RebuildSharedMediaCollections",
            "SharedPhotosVideos",
            "SharedFiles",
            "SharedLinks",
            "HasSharedPhotosVideos",
            "UrlPattern",
            "RoomBoardItems",
            "NewBoardItemTitle",
            "ReloadBoardItemsAsync",
            "CreateBoardItem",
            "DeleteBoardItemCoreAsync",
            "IsSendContactOpen",
            "ContactCardCandidates",
            "IsQuickBoardModalOpen",
            "IsQuickBoardReminder",
            "QuickBoardTitle",
            "QuickBoardContent",
            "QuickBoardModalTitle",
            "OpenQuickReminderModal",
            "OpenQuickNoteModal",
            "ConfirmQuickBoardItem",
            "SendContactCardCoreAsync",
            "IsMessageDetailsOpen",
            "MessageDetailsSenderName",
            "MessageDetailsBody",
            "ViewMessageDetailsCore",
            "InChatSearchQuery",
            "InChatSearchResults",
            "ExecuteInChatSearch",
            "_suppressManagementSave",
            "TriggerManagementSave",
            "SaveRoomManagementAsync",
            "AllowChangeGroupInfo",
            "AllowNewMemberHistory",
            "IsActiveRoomPinned",
            "IsActiveRoomHidden",
            "ActiveRoomDisappearingSeconds",
            "SetDisappearingMessagesAsync",
            "TogglePinConversationAsync",
            "ToggleHideConversationAsync",
            "ClearRoomHistoryAsync",
            "LeaveActiveRoomAsync",
            "DeleteActiveRoomAsync",
            "DetailedRoomMembers",
            "ActiveRoomMemberCountText",
            "RebuildDetailedMembers",
            "SetRoomMemberRoleCoreAsync",
            "RemoveRoomMemberCoreAsync",
            "ReloadActiveRoomMembersAsync",
            "ActiveDetailsSubPane",
            "IsDetailsOverview",
            "IsDetailsMembers",
            "IsDetailsManageGroup",
            "IsDetailsBoard",
            "IsDetailsPhotosVideos",
            "IsDetailsFiles",
            "IsDetailsLinks",
            "IsDetailsMutualGroups",
            "IsDetailsSearchInChat",
            "HasDetailsBackButton",
            "DetailsHeaderTitle",
            "DetailsBack",
            "ToggleMembersSection",
            "ToggleBoardSection",
            "TogglePhotosVideosSection",
            "ToggleFilesSection",
            "ToggleLinksSection",
            "TogglePrivacySection",
            "ToggleMergedProfileSection",
            "ToggleAssigneeSection",
            "IsMembersSectionExpanded",
            "IsBoardSectionExpanded",
            "IsPhotosVideosSectionExpanded",
            "IsFilesSectionExpanded",
            "IsLinksSectionExpanded",
            "IsPrivacySectionExpanded",
            "IsMergedProfileSectionExpanded",
            "IsAssigneeSectionExpanded",
            "OpenSearchInChat",
            "OpenMembersPane",
            "OpenManageGroupPane",
            "OpenBoardPane",
            "OpenPhotosVideosPane",
            "OpenFilesPane",
            "OpenLinksPane",
            "OpenMutualGroupsPane",
            "DownloadPhotoBytesForViewerAsync",
            "TogglePhotoLikeAsync",
            "SharePhotoFromViewer",
            "CopyPhotoToClipboardAsync",
            "SavePhotoFromViewerAsync",
            "SelectPhotoInViewer",
            "_clipboardImageWriter",
        ];
        foreach (string file in Directory.GetFiles(WorkspaceFolder, "WorkspaceViewModel*.cs"))
        {
            string text = File.ReadAllText(file);
            foreach (string member in movedMembers)
            {
                if (text.Contains(member, StringComparison.Ordinal))
                {
                    violations.Add($"{Path.GetFileName(file)} still contains moved member '{member}'");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [GeneratedRegex(@"\[ObservableProperty\]")]
    private static partial Regex ObservablePropertyAttribute();

    [GeneratedRegex(@"\[RelayCommand")]
    private static partial Regex RelayCommandAttribute();

    [GeneratedRegex(@"\bIWorkspaceSession\b")]
    private static partial Regex SessionType();
}
