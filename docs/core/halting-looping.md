# Halting vs. looping

A coroutine **halts**: it runs its code once, from the top to the end (and waits for its [tasks](forks.md)), and the run
is over. `onEnd` gets the outputs,
and `IsDone` is true. To keep it going, the script loops by itself:

<!-- check: coroutine -->
```tiny
link state<float> heat
loop                         // runs until C# stops it
	if (heat > 0)
		heat -= 1
	wait seconds 1
```

An [event](events.md) is the other way round: it **loops** on its own. While it is broadcasting, its main code starts
over after each pass, so an event script is written as one pass and needs no `loop`.

| | Coroutine | Event |
|---|---|---|
| Starts with | `Run(input, onEnd)` | `StartBroadcast()` |
| At the end of the code | Halts: the run is over | Starts the next pass |
| Ends gently | When its code ends | `StopBroadcast()`: the current pass finishes, then it halts |
| Ends at once | `Stop()` | `Stop()` |

## Ending a run

- `Stop()` revokes a run at once, wherever it waits: its tasks end too, and no further line runs. The values stay
  readable. `Reset()` stops it and puts every variable back to its default.
- A new `Run` stops the current run and starts again from the top.
- A loop that never waits doesn't freeze the host: after 10 000 statements without a wait, the run yields to the next
  tick.
- In Unity, the owner given to `Run(input, owner)` ties the run to an object: destroying it stops the run. See
  [Lifecycle](../unity/unilang.md#lifecycle).
