# Debugging

The Inspector is a debugger for every TinyLang field: set breakpoints, run line by line, look at and change the values,
and edit the code of a paused run.

<div class="placeholder">IMAGE PLACEHOLDER: a paused run with forks: two ▶ pointers, hollow ▷ marks and progress bars in the value column</div>

## Breakpoints

Click left of a line number to set a breakpoint; click again to remove it. A run started with ▶ (or ⏭) pauses when it
reaches one, in Edit mode and in Play mode. Runs started from C# with `Run` ignore breakpoints, like a release build;
the core's `RunDebug` (and an Event's `StartBroadcast(debug: true)`) honours them.

Breakpoints are saved with the field.

## Line-by-line execution

- **⏭ Step** runs one statement, then pauses. When nothing runs, it starts a paused run before the first statement.
- A wait gets 0.1 s per step, so stepping through `wait seconds 1` takes ten steps.
- With [forks](../pure/forks.md), one step moves every flow (the main code, then each task) by one statement.
- **▶** continues to the next breakpoint, **■** stops.

## The pointer

The pointer ▶ in the gutter shows the next statement. A running fork gets its own ▶, and a line whose fork still runs
a hollow ▷. While paused, click or drag in the gutter to move the pointer: the run goes on from there.

## Values

While paused, the value column is editable: change a number, toggle a bool, drag a `wait seconds` bar to change the
time left. Variables that haven't been reached yet show greyed out.

## Live editing

Touching the code pauses a run. The code recompiles as you type, and Continue goes on in the new code: the pointer
stays on the same statement, and variables keep their values when name and type still match. While the code doesn't
compile, the run waits.

With **keep play mode edits** (⤓) on, the code and `link` objects you change in Play mode are written back to the scene
objects when Play mode ends.
