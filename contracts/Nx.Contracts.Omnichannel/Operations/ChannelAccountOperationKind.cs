// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Operations;

/// <summary>Account-level platform operations executed by a connector for an organization admin.</summary>
public enum ChannelAccountOperationKind : byte
{
    /// <summary>Fetch the connected account's profile and status.</summary>
    FetchAccountInfo = 1,

    /// <summary>Update the connected account's display name, gender, or birthday.</summary>
    UpdateProfile = 2,

    /// <summary>Update the connected account's bio text.</summary>
    UpdateProfileBio = 3,

    /// <summary>List the connected account's stored avatar IDs.</summary>
    ListAvatars = 4,

    /// <summary>Upload and set a new account avatar from an Nx storage object.</summary>
    ChangeAccountAvatar = 5,

    /// <summary>Reuse a previously uploaded account avatar by ID.</summary>
    ReuseAvatar = 6,

    /// <summary>Delete one or more stored account avatars by ID.</summary>
    DeleteAvatars = 7,

    /// <summary>List linked companion devices for the account.</summary>
    ListLinkedDevices = 8,

    /// <summary>Send an explicit keep-alive ping on the session.</summary>
    KeepAlive = 9,

    /// <summary>Log out the provider session remotely.</summary>
    RemoteLogout = 10,

    /// <summary>Read provider account settings.</summary>
    GetSettings = 11,

    /// <summary>Update one provider account setting key/value.</summary>
    UpdateSetting = 12,

    /// <summary>Set the account's online/active visibility status.</summary>
    UpdateActiveStatus = 13,

    /// <summary>List provider-side conversation labels.</summary>
    ListProviderLabels = 14,

    /// <summary>Update provider-side conversation labels.</summary>
    UpdateProviderLabels = 15,

    /// <summary>List provider-side quick messages.</summary>
    ListProviderQuickMessages = 16,

    /// <summary>Add a provider-side quick message.</summary>
    AddProviderQuickMessage = 17,

    /// <summary>Update a provider-side quick message.</summary>
    UpdateProviderQuickMessage = 18,

    /// <summary>Remove one or more provider-side quick messages.</summary>
    RemoveProviderQuickMessages = 19,
}
