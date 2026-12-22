# 354 — Forward the two Zalo feature switches through compose and the deploy workflow

> **Type:** chore
> **Scope:** deployment configuration of `connector-zalo`, its documentation and the parity test. No product code.
> **Depends on:** none
> **Declared paths:**
> - `deploy/docker-compose.yml`
> - `deploy/.env.example`
> - `.github/workflows/deploy.yml`
> - `scripts/gh-bootstrap-environments.sh`
> - `docs/deploy/secrets-and-variables.md`
> - `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs`

## Context

Two merged Zalo features are behind connector switches that default to off: on-demand older group history (prompt 347, `NX_ZALO_HISTORY_LOAD`) and conversation pin/mute/unread sync (prompts 322 and 330, `NX_ZALO_CONVERSATION_MARKER_SYNC`). The connector reads both, but neither compose nor the deploy workflow passes them, so the owner cannot turn them on for the real-account verification they are waiting for. This prompt makes them settable per GitHub Environment. It turns nothing on.

## Findings

- Verified: the variables are declared at `satellites/Nx.Connector.Zalo/Configuration/ZaloConnectorOptions.cs:25-26` and read with `ParseFlag`, which accepts only `1` or `true`; an empty value means off (lines 96-102).
- Verified: `connector-zalo` in `deploy/docker-compose.yml:244-245` forwards only `NX_ZALO_MEDIA_MAX_BYTES` and `NX_ZALO_MEDIA_HOST_SUFFIXES`; the same two are at `.github/workflows/deploy.yml:90-91`, `deploy/.env.example:99-100` and `scripts/gh-bootstrap-environments.sh:56-57`.
- Verified: `deploy.yml` writes one line per key of `deploy/.env.example`, so a key missing there never reaches the host.
- Verified: `docs/deploy/secrets-and-variables.md` has one table per environment (rows of `NX_ZALO_MEDIA_HOST_SUFFIXES` at lines 71 and 170). The section "Biến đọc từ môi trường container nhưng cố ý không chuyển tiếp qua compose/workflow" mentions neither switch.
- Suspected: none.

## Tasks

Use the order `NX_ZALO_HISTORY_LOAD`, then `NX_ZALO_CONVERSATION_MARKER_SYNC`, always right after `NX_ZALO_MEDIA_HOST_SUFFIXES`.

1. `deploy/docker-compose.yml`, service `connector-zalo` only: `NX_ZALO_HISTORY_LOAD: ${NX_ZALO_HISTORY_LOAD:-}` and `NX_ZALO_CONVERSATION_MARKER_SYNC: ${NX_ZALO_CONVERSATION_MARKER_SYNC:-}`.
2. `deploy/.env.example`: both keys with empty values, under a short English comment: feature switches, empty = off, `1` or `true` = on, enable only after verifying on a real Zalo account.
3. `.github/workflows/deploy.yml`: both keys in the job `env` block as `${{ vars.<NAME> }}`.
4. `scripts/gh-bootstrap-environments.sh`: `"variable|NX_ZALO_HISTORY_LOAD|optional"` and `"variable|NX_ZALO_CONVERSATION_MARKER_SYNC|optional"` in the CATALOG.
5. `docs/deploy/secrets-and-variables.md`: one row per key in both environment tables, type `Variable`, `Optional`, consumer `connector-zalo`, example `1`. Vietnamese descriptions must state what the switch enables, that empty means off, that only `1` or `true` enables it, that it applies to every Zalo account of the connector, and that it may be enabled only after verification on a real account. For history, name that it covers group conversations only; for marker sync, name pin, mute and unread.
6. `DeploymentConfigParityTests.cs`: add `[Theory] ZaloFeatureSwitch_IsForwardedToConnector_AndDefaultsToOff` with both names as `[InlineData]`. Assert that `ZaloConnectorOptions.cs` contains the quoted name; that the `connector-zalo:` block of compose (up to `connector-messenger:`) contains `NAME: ${NAME:-}`; that `deploy/.env.example` has the line `NAME=` with an empty value; and that the docs have at least two rows for the name. Normalise `\r`.

## Constraints

- `omnichannel` scope policy and `review-gates`: both features stay **default off**. Never write `1` or `true` as a default anywhere.
- Plausible wrong fix: adding the keys only to compose. `deploy.yml` builds `.env` from `.env.example`, so they would always be empty on the host.
- Never forward them to `host` or `connector-messenger`; only `connector-zalo` reads them.
- `csharp-aot`, `testing`, `do-not-do`: explicit types, no `var`, no line-count pins.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] `ZaloFeatureSwitch_IsForwardedToConnector_AndDefaultsToOff` passes for both names, and fails when one compose line is temporarily removed (check, then restore).
- [ ] All existing `DeploymentConfigParityTests` pass unchanged.
- [ ] `bash scripts/gh-bootstrap-environments.sh --list` prints both names.
- [ ] No default, example `.env` value or workflow value enables either feature.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
bash -n scripts/gh-bootstrap-environments.sh
bash scripts/gh-bootstrap-environments.sh --list
bash deploy/remote-deploy.test.sh
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Enabling either feature, per-account switches, and the other connector variables that are deliberately not forwarded.
- Any change under `satellites/`, `server/`, `ui/` or `.agents/`.
