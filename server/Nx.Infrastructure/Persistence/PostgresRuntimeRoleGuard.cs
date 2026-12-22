// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Detects whether a runtime process is connected as a role that bypasses row-level security
/// (a superuser or a <c>BYPASSRLS</c> role). Returns data only; each process logs with its own logger.
/// </summary>
public static class PostgresRuntimeRoleGuard
{
    private const string InspectSql = "SELECT rolname, rolsuper, rolbypassrls FROM pg_roles WHERE rolname = current_user;";

    /// <summary>Privilege facts about the connected database role. Contains no connection details.</summary>
    /// <param name="RoleName">The <c>current_user</c> role name.</param>
    /// <param name="IsSuperuser">Whether the role is a superuser.</param>
    /// <param name="BypassesRowLevelSecurity">Whether the role has <c>BYPASSRLS</c>.</param>
    public readonly record struct RuntimeRoleStatus(string RoleName, bool IsSuperuser, bool BypassesRowLevelSecurity)
    {
        /// <summary>Whether row-level security would not be enforced for this role.</summary>
        public bool IsPrivileged => this.IsSuperuser || this.BypassesRowLevelSecurity;
    }

    /// <summary>Reads the privileges of <c>current_user</c> (the role RLS evaluates).</summary>
    /// <param name="dataSource">The data source the process uses at runtime.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The role status.</returns>
    /// <exception cref="InvalidOperationException">The role could not be inspected (fail closed).</exception>
    public static async Task<RuntimeRoleStatus> InspectAsync(NpgsqlDataSource dataSource, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        NpgsqlConnection connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            NpgsqlCommand command = new(InspectSql, connection);
            await using (command.ConfigureAwait(false))
            {
                NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        throw new InvalidOperationException("The connected database role could not be inspected.");
                    }

                    return new RuntimeRoleStatus(reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2));
                }
            }
        }
    }

    /// <summary>Whether the environment name denotes Development (case-insensitive).</summary>
    /// <param name="environmentName">The <c>NX_ENVIRONMENT</c> value.</param>
    /// <returns><see langword="true"/> for Development.</returns>
    public static bool IsDevelopment(string? environmentName)
        => string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase);
}
