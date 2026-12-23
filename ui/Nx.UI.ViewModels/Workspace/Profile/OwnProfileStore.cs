// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Profile;

/// <summary>The own profiles of the signed-in accounts, by scope key, kept until their account leaves.</summary>
internal sealed class OwnProfileStore
{
    private readonly Dictionary<string, OwnProfile> _profiles = new(StringComparer.Ordinal);

    /// <summary>The profile of an account. Ask before the first await of a call: asking later could bring a dropped account back.</summary>
    public OwnProfile Of(string scopeKey)
    {
        if (!_profiles.TryGetValue(scopeKey, out OwnProfile? profile))
        {
            profile = new OwnProfile();
            _profiles.Add(scopeKey, profile);
        }

        return profile;
    }

    /// <summary>What is held of an account, if anything.</summary>
    public MemberProfileModel? Find(string scopeKey)
        => _profiles.TryGetValue(scopeKey, out OwnProfile? profile) ? profile.Stored : null;

    /// <summary>Forgets an account; calls still on their way for it store nothing.</summary>
    public void Drop(string scopeKey)
    {
        if (_profiles.Remove(scopeKey, out OwnProfile? profile))
        {
            profile.Drop();
        }
    }
}

/// <summary>What the server last stored of one member, and the order of the calls about it.</summary>
internal sealed class OwnProfile
{
    /// <summary>Held while a read or a change is on its way, so each is built on the one before it.</summary>
    public SemaphoreSlim Order { get; } = new(1, 1);

    /// <summary>The stored profile, or <see langword="null"/> when none was read.</summary>
    public MemberProfileModel? Stored { get; private set; }

    /// <summary>True once the account was signed out or its session ended.</summary>
    public bool IsDropped { get; private set; }

    /// <summary>Records what the server holds and returns it with the picture bytes known.</summary>
    public MemberProfileModel Store(MemberProfileModel profile)
    {
        // A reply carries no picture bytes: the ones held stay while the picture is the same.
        MemberProfileModel stored = profile with
        {
            AvatarBytes = profile.AvatarBytes ?? (this.Stored?.AvatarObjectId == profile.AvatarObjectId ? this.Stored.AvatarBytes : null),
            CoverBytes = profile.CoverBytes ?? (this.Stored?.CoverObjectId == profile.CoverObjectId ? this.Stored.CoverBytes : null),
        };
        if (!this.IsDropped)
        {
            this.Stored = stored;
        }

        return stored;
    }

    /// <summary>Forgets the profile for good.</summary>
    public void Drop()
    {
        this.IsDropped = true;
        this.Stored = null;
    }

    /// <summary>
    /// Runs one change after the ones before it. <paramref name="read"/> asks the server what it holds by then, which
    /// another device may have changed, and <paramref name="send"/> is given the answer. <paramref name="stored"/> is
    /// given the result before the next change starts. A read that does not succeed ends the change with its status. An
    /// account that was dropped, or is no longer shown (<paramref name="isShown"/>) after the read, sends nothing.
    /// </summary>
    public async Task<OpStatus> ChangeAsync(
        Func<Task<(OpStatus Status, MemberProfileModel? Profile)>> read,
        Func<bool> isShown,
        Func<MemberProfileModel, Task<(OpStatus Status, MemberProfileModel? Profile)>> send,
        Func<MemberProfileModel, MemberProfileModel> withPictures,
        Action<MemberProfileModel> stored,
        CancellationToken ct)
    {
        await this.Order.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            if (this.Stored is null)
            {
                return OpStatus.Ok;
            }

            // A read that throws stored nothing: it is a plain failure, not a change with no known outcome.
            (OpStatus readStatus, MemberProfileModel? fresh) = await SaveCall
                .RunAsync(read, (OpStatus.Fault, null))
                .ConfigureAwait(true);
            if (this.IsDropped || !isShown())
            {
                return OpStatus.Ok;
            }

            if (readStatus != OpStatus.Ok || fresh is null)
            {
                return readStatus == OpStatus.Ok ? OpStatus.Fault : readStatus;
            }

            (OpStatus status, MemberProfileModel? updated) = await send(this.Store(fresh)).ConfigureAwait(true);
            if (this.IsDropped)
            {
                return OpStatus.Ok;
            }

            if (status != OpStatus.Ok || updated is null)
            {
                return status == OpStatus.Ok ? OpStatus.Fault : status;
            }

            stored(this.Store(withPictures(updated)));
            return OpStatus.Ok;
        }
        finally
        {
            _ = this.Order.Release();
        }
    }
}
