# Forks and tasks

`fork` starts the indented block next to the main code, as a **task**. Tasks take turns one statement at a time, so
there are no races. `wait` joins them, `stop` ends them. Only coroutines and events can fork.

<!-- check: coroutine -->
```tiny
link state<bool> goal
out float elapsed

task clock = fork loop                    // fork loop, fork while (...), fork for (...)
	elapsed += 0.1
	wait seconds 0.1
task reach = fork wait until goal         // one wait on the fork line
task limit = fork wait seconds 10
task hint = fork                          // or a block
	wait seconds 5
	log "Hint: the goal is behind you"

wait any reach, limit                     // also: wait t, wait all a, b, wait all list
stop clock, reach, limit, hint
log goal ? "Made it" : "Too slow"
```

- `task t = fork …` keeps the task in a variable; a plain `fork …` statement starts one without.
- `wait t`, `wait all a, b`, `wait any a, b` and `wait all list` join tasks.
- `stop fork` ends the fork block it is in; `stop a, b` ends tasks from anywhere.
- `IsRunning(t)` and `Progress(t)` read a task, and a task converts to `bool` as "finished".
- A `fork` inside a loop must be joined or stopped in the same round (a compile error otherwise).
- The run ends only when the main code and all its tasks have ended, so an endless task must be stopped. Stopping,
  restarting or resetting the run stops its tasks.

In an [event](events.md), every fork needs a task variable that is waited for or stopped before the pass ends.
