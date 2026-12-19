# Cheat sheet

Unity TinyLang on one page: one script per field kind, each a tour of what it does in a scene. The comments are the
headings. Every script compiles in the docs' `GameplayLang` (`UniLang` with all the [Unity libraries](libraries.md)).
The [TinyLang Core cheat sheet](../core/cheatsheet.md) holds here too.

<div class="tabs" markdown="1">

<div class="tab" data-tab="Method" markdown="1">

`TinyUnityMethod<GameplayLang, float, Vector3>`: a point on a curve, called many times per frame.

<!-- check: method unity -->
```tiny
// ---- Rows ----
in float t = 0
link Transform center
out Vector3 point

// ---- Vectors ----
float angle = 2 * PI * t
Vector3 offset = (Cos(angle), Sin(angle) * 0.5, t)   // a literal typed by where it goes
offset.y += 0.1                                       // fields of a vector variable
float length = offset.Magnitude
Vector3 dir = offset.Normalized

// ---- Rotation ----
Quaternion turn = Euler((0, 90 * time, 0))          // time: seconds since start
point = center.Position + turn * offset
```

</div>

<div class="tab" data-tab="Coroutine" markdown="1">

`TinyUnityCoroutine<GameplayLang, None, None>`: a per-frame behaviour.

<!-- check: coroutine unity -->
```tiny
// ---- Rows ----
link Transform follower
link Transform target
link state<float> speed

// ---- Setup ----
follower.Scale = (1, 1, 1)
follower.LookAt(target)
wait seconds 0.5                  // scaled time; freezes while paused

// ---- Per frame ----
loop
	follower.Position = MoveTowards(follower.Position, target.Position, speed * deltaTime)
	if (Distance(follower.Position, target.Position) < 1)
		break
	wait Frame()                  // the next frame

// ---- Feedback ----
mainCamera.FieldOfView = 50
Warning(alloc "Arrived at " + time)
```

</div>

<div class="tab" data-tab="Observable" markdown="1">

`TinyUnityObservable<GameplayLang, (float size, Color color)>`: a look driven by shared states.

<!-- check: observable unity -->
```tiny
// ---- Rows: links and outs only ----
link state<float> health
link state<bool> shielded

// ---- Computed from the links, again on every change ----
out float size = 0.5 + health / 100
out Color color = Lerp((1, 0.2, 0.2), (0.3, 1, 0.4), health / 100)
if (shielded)
	color = (0.4, 0.6, 1)
```

</div>

<div class="tab" data-tab="Event" markdown="1">

`TinyUnityEvent<GameplayLang, float>`: fires on the frame a condition becomes true.

<!-- check: event unity -->
```tiny
// ---- Rows: links and outs only ----
link Transform player
link Transform goal
out float distance

// ---- One pass: wait, check, invoke ----
wait Frame()
distance = Distance(player.Position, goal.Position)
if (distance < 2)
	invoke                                  // raises Invoked with distance
	wait until change player.Position.x     // not again until the player moves
```

</div>

</div>

## Unity rules worth knowing

- **Fields log, the core throws.** A compile or runtime error goes to the console; `Run` returns `default`, `TryRun`
  returns false.
- **Give an owner** (`Run(input, this)`, `StartBroadcast(this)`): destroying it stops the run. See
  [Lifecycle](unilang.md#lifecycle).
- **Raw fields lowercase, members PascalCase**: `v.x`, `c.r`, `v.Magnitude`, `t.Position`; functions of two or more
  values are global like Unity's statics: `Distance(a, b)`.
- **`wait Frame()`** for per-frame loops, **`wait seconds`** for scaled time.
- **Inspector runs** use the `in` rows' default values and the field's object as owner.
