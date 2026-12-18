# The Editor

Every TinyLang field draws as a code editor in the Inspector: a header, a row of commands, the code box with a value
column, and the errors under it.

<div class="placeholder">IMAGE PLACEHOLDER: a TinyUnityCoroutine field: header, command row, code box with line numbers, breakpoints, pointer and the value column</div>

## Header

The field name, then `Language · Kind · signature` and a state mark: ✓ compiles, ❌ doesn't, ▶ runs (also while
waiting), yellow while paused. An Observable or Event also shows an eye with its listener count, and an Event that
isn't broadcasting says so. The tooltip lists the rows the signature expects.

## Command row

| Button | Does |
|---|---|
| ▶ / ❚❚ | Runs with the `in` rows' default values (from the pointer, if there is one) / pauses. On an Event it is `StartBroadcast`. |
| ⏭ | Runs one statement, then pauses (starts a paused run when nothing runs). A wait gets 0.1 s per step. |
| ■ | Stops the run; the values stay. |
| ↺ | Resets every variable to its default. |
| ↩ ↕ ⤓ ⌕ ⚙ | Word wrap, follow the pointer, keep play mode edits, find and replace, Preferences > TinyLang. |

A run started here behaves the same as one started from C#, with the field's object as owner.

## Code box

- The **gutter** holds breakpoints, the line numbers and the pointer ▶ (see [Debugging](debugging.md)).
- **Indent guides**: a thin colored line runs down each block's indentation, one color per depth, so you see at a
  glance which lines belong to which block and which step back closes it. TinyLang has no closing braces, so this does
  their job.
- The **value column** on the right shows every variable's value on its declaration line: green while running,
  yellow while paused, and editable while paused. Waits show their progress bar, `task` variables their state,
  collections an item count with a ▾ list.
- **`link` rows** get an object field at the end of their line. It accepts only objects of the declared type
  (components or assets implementing an interface too). A `link list<T>` row gets a ▾ list of object fields.
- **Errors and warnings** are underlined and listed under the box. Warnings don't stop a run. A `link` object whose
  line is gone (after a merge, for example) shows as a warning with select →, restore ⇑ and delete × buttons.

## Editing

Tab inserts a tab (blocks are tab-indented), Ctrl+Space completes names, Ctrl+F finds, Ctrl+H replaces, F2 renames a
variable, F12 goes to a declaration, Ctrl+K Ctrl+I shows info, Ctrl+K Ctrl+D formats, Alt+↑ / Alt+↓ move lines,
Ctrl+wheel changes the font size. Ctrl+Z undoes code edits word by word.

The code recompiles as you type. While it doesn't compile, the last version that did keeps running.

## Preferences

**Preferences > TinyLang**: font size, word wrap, indent guides, view (Code, State: a table of variables, or Both), follow
pointer, keep play mode edits (writes the code and `link` objects changed in Play mode back to the scene objects when
Play mode ends), and the shortcuts.

## What is saved

With the field: the code (rows included), the `link` objects, the box height and the breakpoints. Pointers and
values are not saved.

## Showing code at runtime

`Tiny.UI.TinyScriptView` (assembly `Tiny.Unity.UI`) shows a field's code, highlighted and with line numbers, in a
uGUI `ScrollRect`, also in a build: set its `Script` to the field. The
[Tiny Samples](examples.md#tiny-samples) sidebar uses it.
