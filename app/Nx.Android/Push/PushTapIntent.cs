// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Android.Content;
using Android.OS;
using Nx.Shell.Push;

namespace Nx.Android.Push;

/// <summary>Takes the data of a tapped notification off the intent that started or resumed the activity.</summary>
internal static class PushTapIntent
{
    // Any app can start the launcher activity: the extras are untrusted, and they are never logged.
    public static void Take(Intent? intent)
    {
        // A start from recent apps replays the intent of an earlier tap.
        if (intent is null || (intent.Flags & ActivityFlags.LaunchedFromHistory) != 0)
        {
            return;
        }

        Dictionary<string, string> values = new(StringComparer.Ordinal);
        try
        {
            if (intent.Extras is not { } extras || extras.KeySet() is not { } keys)
            {
                return;
            }

            foreach (string key in keys)
            {
                if (extras.GetString(key) is { } value)
                {
                    values[key] = value;
                }
            }
        }
        catch (Java.Lang.RuntimeException)
        {
            // Extras another app built so that they cannot be read.
            return;
        }

        foreach (string key in values.Keys)
        {
            intent.RemoveExtra(key);
        }

        PushTapRelay.Shared.Submit(values);
    }
}
