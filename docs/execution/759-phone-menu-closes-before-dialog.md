# 759 — A menu closes when it opens a dialog, and the Android sign-in check passes again

> **Type:** fix
> **Scope:** `ui`, Android check
> **Depends on:** 746 (merged)
> **Declared paths:**
> - `ui/Nx.UI.Components/`: the plus menu of the conversation list, and the shared behaviour or style of menus if the cause is there
> - `ui/Nx.UI.ViewModels/`: only if the cause is there
> - `scripts/android-emulator-signin.py`
> - `tests/ui/`

## Context

The job `Android APK starts (emulator)` has been red on `master` since 98db993b (runs 52906807991, 52908313211, 52910420007, 52912998047). It is skipped for most pull requests, so nobody saw it. Two causes, read from its logs and artifact `android-emulator-check`:

1. **A fault in the app.** On the phone, plus menu, "Tạo nhóm": the dialog "Tạo nhóm mới" opens and the menu stays open **on top of it**, over the group's name box (screenshot `signin/03-no-keyboard.png` in the artifact of run 52912998047). The keyboard does not open for the name. The menu stayed open before too (the script says "the first tap after a menu only closes the menu"), but the dialog of 748 is laid out higher, so now it covers the first field.
2. **The script is behind the app.** Since 744 the phone's message box says "Tin nhắn" and no longer "@, Tin nhắn …" (run 52906807991: "the message box did not appear"). `open_group` and `send_message` still look for the old words. `box()` matches the start of the description, and the button of the tab bar is not a `TextBox`.

## Tasks

1. Close the menu when one of its entries is chosen, before or as the dialog opens. Find out why it stays open (for example a button in a flyout that nobody hides) and fix the cause in one shared place if other menus have it: check every flyout menu of the phone whose entry opens a dialog or a page (plus menu, "Tùy chọn khác", conversation details, CRM, Me), and list them in the PR with what you found. Keep keyboard use, focus return and the desktop look.
2. Focus after the menu closed must not steal the dialog's focus or close the keyboard.
3. Bring the script up to date with the app's words and layout. Read the current views for every text and fixed place it uses; do not weaken what it checks (message box above the open keyboard, message accepted by the Host, the restart checks). Remove comments that task 1 makes wrong.

## Definition of done

- A headless test on the phone layout: choose "Tạo nhóm" in the plus menu; the menu is closed, the dialog is open, its name box takes focus on tap. It fails without the change. The same for each other menu you had to fix.
- The job `Android APK starts (emulator)` runs on this pull request (the changed script selects it; check that it did not say skipped) and is **green**. Its last screenshots are looked at.
- UI tests and `tests/architecture/Nx.Architecture.Tests` pass. A draft pull request with green `CI gate`.
