// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// The files that hold member names or phone numbers never log or store them. Nothing logged cannot be observed from
/// outside, so their text is scanned.
/// </summary>
public sealed class PersonalDataTokenScanTests
{
    private const string NoLogNoStore = "ILogger Logger Log. Debug. Trace. Console. Preferences SecureStorage LocalStore File. JsonSerializer";

    public static TheoryData<string, string> Scans => new()
    {
        // Group participants: the path of a name from the database to the client.
        { "ILogger LoggerMessage Console. Debug. Trace. File. LocalStore Preferences Storage", """
            server/Nx.Infrastructure/Persistence/Omnichannel/Conversations/PostgresGroupParticipantStore.cs
            server/Nx.Handlers/Omnichannel/OmnichannelGroupParticipantHandlers.cs
            socket/Nx.Socket/Omnichannel/Contacts/GroupParticipantSocketClient.cs
            app/Nx.Shell/Services/Omnichannel/GroupParticipantSessionService.cs
            socket/Nx.Socket/Omnichannel/Abstractions/IGroupParticipantSocketClient.cs
            ui/Nx.UI.Core/Omnichannel/Abstractions/IGroupParticipantClient.cs
            """ },

        // Names in the participant panel, the mention picker and the draft.
        { NoLogNoStore, """
            ui/Nx.UI.ViewModels/Workspace/Omnichannel/Contacts/GroupParticipantsViewModel.cs
            ui/Nx.UI.ViewModels/Workspace/Omnichannel/Contacts/GroupParticipantItemViewModel.cs
            ui/Nx.UI.ViewModels/Workspace/Composer/Suggestions/ComposerMentionDraft.cs
            ui/Nx.UI.ViewModels/Workspace/Composer/Suggestions/ChannelMentionPickerViewModel.cs
            ui/Nx.UI.ViewModels/Workspace/Composer/Suggestions/ChannelMentionCandidateViewModel.cs
            """ },

        // The phone number of a friend request.
        { NoLogNoStore + " Telemetry Activity", """
            socket/Nx.Socket/Omnichannel/Abstractions/IChannelFriendSocketClient.cs
            socket/Nx.Socket/Omnichannel/Contacts/ChannelFriendSocketClient.cs
            ui/Nx.UI.Core/Omnichannel/Abstractions/IChannelFriendRequestClient.cs
            app/Nx.Shell/Services/Omnichannel/ChannelFriendRequestSessionService.cs
            ui/Nx.UI.ViewModels/Workspace/Omnichannel/Contacts/ChannelFriendRequestDialogViewModel.cs
            ui/Nx.UI.ViewModels/Workspace/Omnichannel/Contacts/ChannelFriendRequestPoller.cs
            """ },
    };

    [Theory]
    [MemberData(nameof(Scans))]
    public void PersonalDataFiles_NeverLogOrStore(string forbidden, string files)
    {
        ArgumentNullException.ThrowIfNull(forbidden);
        ArgumentNullException.ThrowIfNull(files);
        foreach (string file in files.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, file));
            foreach (string token in forbidden.Split(' '))
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal), file + " contains " + token);
            }
        }
    }
}
