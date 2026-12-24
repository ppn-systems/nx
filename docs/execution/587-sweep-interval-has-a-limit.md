# 587 — A connector's sweep interval has an upper limit

> **Type:** fix (satellites, configuration)
> **Scope:** `NX_ZALO_SWEEP_SECONDS` and `NX_MESSENGER_SWEEP_SECONDS`
> **Depends on:** nothing. Start from `origin/master`.
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/Configuration/`
> - `satellites/Nx.Connector.Messenger/Configuration/`
> - `satellites/Nx.Satellites.Runtime/EnvironmentReader.cs`
> - `tests/satellites/`
> - `docs/deploy/secrets-and-variables.md`
> - `docs/execution/587-sweep-interval-has-a-limit.md`

## Findings (by reading)

1. Both connectors read the interval with `ReadInt`, which has a minimum of 1 and no maximum. The sweep stamps `served_at`, and the server calls an active account "not served" once the stamp is older than 5 minutes (`ChannelAccountSqlFragments`). With an interval of 600 a healthy account is reported as down half of the time, and a reply whose `NOTIFY` was lost waits up to 10 minutes.
2. The neighbouring call timeouts are capped (40 seconds). `docs/deploy/secrets-and-variables.md` names both variables with their default only.

## Decided

- The range is 1 to 120 seconds. A value outside it stops the start with a message that names the variable and the range, as `ReadRange` does. The default stays 30.

## Tasks

1. Read both through `ReadRange`. If that needs a cast, make it once and safely; do not add a second range reader next to it.
2. A comment where the limit is defined says why it exists: it has to stay well under the server's 5 minutes, the sweep's own duration included.
3. State the range in the deploy document, in Vietnamese like the text around it.

## Definition of done

- Option tests for both connectors: unset gives 30; 1 and 120 are accepted; 0, 121, a negative number and text are refused, and the message names the variable and both limits.

## Constraints

- No other variable changes. No new variable.

## Verification

- `tests/satellites/Nx.Connector.Zalo.Tests`, `tests/satellites/Nx.Connector.Messenger.Tests` (say what needs Docker), `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

- Telling the server the connector's interval.
