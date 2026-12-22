# Vietnamese IME in the composer

Vietnamese input methods (Telex, VNI) build a word through a composition: the text being typed is a "preedit" that the platform has not yet committed to the text box. Platforms differ. Android writes the composing text into `Text` as you type. iOS, macOS and the Windows IME do not until the word is committed. UniKey, EVKey and OpenKey on Windows do not compose at all: they send a synthetic Backspace followed by replacement characters.

The code is in `ComposerKeyboardBehavior` (`ui/Nx.UI.Components/Behaviors`), the code-behind of the control that holds the composer's text box (`ComposerInput`), and `ComposerCommit` (`ui/Nx.UI.ViewModels/Workspace/Composer`). Each rule below fixed a real bug. Do not simplify them away.

## Rules

1. Never handle Backspace on the composer in key-down or text-input handlers. The synthetic Backspace of UniKey-style tools must reach the text box untouched.
2. Enter sends only when there is no preedit. With a preedit, Enter commits the composition.
3. The send button's visibility and enabled state include the preedit. The view pushes the preedit text to the view model, and the state comes from `ComposerCommit`. Otherwise the button stays disabled while the user has typed one uncommitted word.
4. Sending commits first. A pointer press on Send must not move focus away from the composer, because Avalonia drops the preedit on focus loss without committing it. The commit reads preedit and selection, moves focus to a non-text ancestor, writes the text, then returns focus.
5. On iOS the input method cannot be reset, so writing `Text` during a live composition duplicates the word. Follow the commit order in rule 4.
6. Never commit on every preedit change. It breaks tone placement in Telex.
7. Never change the composer text while a preedit is active: no trimming, no autocorrect, no mention replacement.

## What tests can and cannot show

Headless tests cover the commit logic and the send state. They cannot run a real input method. A change to the composer therefore needs a manual check before release, which an unattended session cannot do; say so in the PR and list the cases for a person:

- Tools: UniKey (Telex and VNI), EVKey, OpenKey, the Windows Telex keyboard, Apple Telex and VNI on macOS and iOS, Gboard, Laban Key, Samsung keyboard.
- Cases: type a word with tone marks and send with Enter; send with the button while the last word is still composing; correct a tone with Backspace; type quickly and send immediately; type after a mention; paste then type.
