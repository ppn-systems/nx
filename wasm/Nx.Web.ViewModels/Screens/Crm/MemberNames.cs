// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>The names of the members in charge, read once and then only for an id not met before. In memory only.</summary>
public sealed class MemberNames
{
    private readonly Dictionary<Guid, string> _names = [];
    private readonly Dictionary<Guid, string> _looked = [];
    private readonly Func<IMemberSocketClient?> _client;
    private readonly Func<string, bool> _can;

    /// <summary>Initializes the names.</summary>
    public MemberNames(Func<IMemberSocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Returns the name of a member, or a dash while it is not known.</summary>
    public string NameOrDash(Guid memberId) => _names.GetValueOrDefault(memberId) ?? "—";

    /// <summary>Returns the name of a member, or null while it is not known.</summary>
    public string? NameOf(Guid memberId) => _names.GetValueOrDefault(memberId);

    /// <summary>Keeps a name a member search just showed.</summary>
    public void Remember(Guid memberId, string name) => _names[memberId] = name;

    /// <summary>Returns the names of several members, apart by commas.</summary>
    public string NamesOrDashes(IReadOnlyList<Guid> memberIds) => string.Join(", ", memberIds.Select(this.NameOrDash));

    /// <summary>Forgets every name.</summary>
    public void Clear()
    {
        _names.Clear();
        _looked.Clear();
    }

    /// <summary>Reads the names of the ids not known yet; a member who may not see the directory is sent nothing.</summary>
    public async Task ReadAsync(IEnumerable<Guid> memberIds, CancellationToken ct = default)
    {
        Guid[] missing = [.. memberIds.Where(id => id != Guid.Empty && !_names.ContainsKey(id)).Distinct()];
        IMemberSocketClient? client = _client();
        if (missing.Length == 0 || client is null || !_can(AdminPermissions.MemberRead))
        {
            return;
        }

        try
        {
            MemberReading reading = await MemberReading.ReadAsync(client, _can, ct).ConfigureAwait(false);
            if (reading.Status != OpStatus.Ok)
            {
                return;
            }

            await reading.NameMissingAsync(client, missing, _looked, ct).ConfigureAwait(false);
            foreach (Guid id in missing)
            {
                if (reading.NameOf(id) is { } name)
                {
                    _names[id] = name;
                }
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            // The names stay dashes; the next read asks again.
        }
    }
}
