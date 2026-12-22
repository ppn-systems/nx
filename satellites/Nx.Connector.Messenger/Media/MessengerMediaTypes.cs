// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Satellites.Media;

namespace Nx.Connector.Messenger.Media;

/// <summary>Which Messenger attachment types are re-hosted, and the family each one claims.</summary>
internal static class MessengerMediaTypes
{
    /// <summary>Maps a provider attachment type to its media family; unknown types are not downloaded (<c>false</c>).</summary>
    public static bool TryGetFamily(string type, out MediaFamily family)
    {
        switch (type)
        {
            case "image":
                family = MediaFamily.Image;
                return true;
            case "video":
                family = MediaFamily.Video;
                return true;
            case "audio":
                family = MediaFamily.Audio;
                return true;
            case "file":
                family = MediaFamily.Any;
                return true;
            default:
                family = default;
                return false;
        }
    }
}
