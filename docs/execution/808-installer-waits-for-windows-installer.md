# 808 — The installer waits when Windows Installer is still busy

> **Type:** fix
> **Scope:** `installer`
> **Depends on:** nothing open.
> **Declared paths:** `installer/Nx.Install/**`, `scripts/test-windows-installer.ps1`, the tests of the installer under `tests/`

## Context

After an install or an update the app's installer removes the small MSI that brought it, so that only the app's folder is left (723). In the full CI run 52979572187 on master (`34be3a35`, "Windows installer") the check "and leaves the app alone in Program Files" (`scripts/test-windows-installer.ps1:1244`) failed; the runs of the hours before passed with the same installer code.

## Findings

Read at `34be3a35`.

- `RemoveCarrier` (`installer/Nx.Install/Application/MachineInstaller.cs`, at the end of `RunAsync`) swallows every failure on purpose: the app is installed, and the next run removes the rest.
- `WindowsMsiProducts.Uninstall` starts `msiexec /x … /qn` once and throws for every code but 0 and 3010. In the failed run the update began 0.4 s after another `msiexec` had ended. **Likely, not proven:** code 1618, "another installation is already in progress". The run does not say which code it was, nor what was left.
- The same call removes an **earlier** product during an install (`DeployAsync`). There a 1618 is not swallowed: the member's installation fails and is put back, although waiting a moment would do.

## Tasks

1. `Uninstall` waits and tries again while Windows Installer answers 1618, for at most 60 s, then fails as today. No other code is tried again. The waiting is testable without Windows: the decision stands apart from the process call.
2. The checks that count products and folders say what they found (products, folders with their files, the exit code when it is known), so that the next failure explains itself. `Test-OneFolder` is the pattern. What they ask for stays as strict.
3. Prove the cause as far as this environment allows: a step in the script that holds a Windows Installer transaction open for some seconds while the installer removes its MSI, and finds only the app afterwards. It must fail without task 1. If it does not, the cause is another one: say so on a `blocked` issue with what the messages of task 2 show.

## Constraints

- No wait that every install pays for: only code 1618 costs time.
- A failed removal of the MSI after a successful install stays no failure of the install.
- The window goes on showing the stage it is in; no new text.

## Definition of done

- [ ] A unit test: 1618 twice and then 0 succeeds; 1618 to the end of the limit fails; 1603 fails at once.
- [ ] `ci.yml` was run by hand on the branch (`workflow_dispatch`) and the job "Windows installer" is green with the new step; the PR links the run.
- [ ] Installer and architecture tests pass; a draft pull request with a green `CI gate`.
