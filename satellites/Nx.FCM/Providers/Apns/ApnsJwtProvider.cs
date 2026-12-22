// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Nx.FCM.Providers.Apns;

/// <summary>Creates and caches the APNs provider token (ES256 JWT, refreshed every 50 minutes).</summary>
internal sealed class ApnsJwtProvider : IDisposable
{
    private static readonly TimeSpan s_lifetime = TimeSpan.FromMinutes(50);

    private readonly ECDsa _key;
    private readonly string _keyId;
    private readonly string _teamId;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _gate = new();
    private string? _token;
    private DateTimeOffset _expiresAt;

    public ApnsJwtProvider(string keyP8Base64, string keyId, string teamId, TimeProvider? timeProvider = null)
    {
        byte[] raw = Convert.FromBase64String(keyP8Base64);
        _key = ECDsa.Create();
        string text = Encoding.UTF8.GetString(raw);
        if (text.Contains("-----BEGIN", StringComparison.Ordinal))
        {
            _key.ImportFromPem(text);
        }
        else
        {
            _key.ImportPkcs8PrivateKey(raw, out _);
        }

        _keyId = keyId;
        _teamId = teamId;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string GetToken()
    {
        lock (_gate)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (_token is null || now >= _expiresAt)
            {
                string header = string.Create(CultureInfo.InvariantCulture, $"{{\"alg\":\"ES256\",\"kid\":\"{_keyId}\"}}");
                string payload = string.Create(CultureInfo.InvariantCulture, $"{{\"iss\":\"{_teamId}\",\"iat\":{now.ToUnixTimeSeconds()}}}");
                _token = Jwt.SignEs256(header, payload, _key);
                _expiresAt = now + s_lifetime;
            }

            return _token;
        }
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _token = null;
        }
    }

    public void Dispose() => _key.Dispose();
}
