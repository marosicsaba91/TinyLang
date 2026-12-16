[Home](../index.md) › [Unity TinyLang](index.md) · **Cheatsheets**

# Unity cheatsheets

The Unity libraries, one call each in a language's `Define` (`Tiny.Unity`, class `TinyLibrary_Unity`). The examples
compile in the docs' `GameplayLang` (see [Pick a language](index.md#pick-a-language)), which has all of them. The
[language cheatsheet](../tinylang/language.md) and the [core libraries](../tinylang/libraries.md) apply in Unity too.

| Call | Adds | In `UniLang` |
|---|---|---|
| `TinyLibrary.AddMathBasics(b)` | [Math functions](../tinylang/libraries.md#math-basics) | yes |
| `AddVectors(b)` | `Vector2`, `Vector3` | yes |
| `AddIntVectors(b)` | `Vector2Int`, `Vector3Int` (after `AddVectors`) | yes |
| `AddUnityTime(b)` | `time`, `deltaTime`, `fixedDeltaTime`, `unscaledDeltaTime`, `wait Frame()`, Unity's `wait Seconds` | yes |
| `AddLogging(b)` | `Warning(value)`, `Error(value)` | yes |
| `AddColor(b)` | `Color` | |
| `AddQuaternion(b)` | `Quaternion` (after `AddVectors`) | |
| `AddTransform(b)` | `Transform` (after `AddVectors` and `AddQuaternion`) | |
| `AddCamera(b)` | `Camera`, `mainCamera` (after `AddVectors` and `AddColor`) | |
| `AddRandom(b)` | `Random(min, max)` | |
| `TinySharedState.Add(b)` | [Shared states and events](../tinylang/libraries.md#shared-state) | |
| `TinySharedState_Unity.Add(b)` | `IVector2`, `IVector3`, `IColor` states (after `AddVectors` and `AddColor`) | |

Names follow one rule: raw fields are lowercase (`v.x`, `c.r`), other members PascalCase (`v.Magnitude`,
`t.Position`), and functions of two or more values are global like Unity's statics (`Distance(a, b)`).

## Vectors

<!-- check: method unity -->
```tiny
Vector2 a = (1, 2)                       // literals typed by where they go
Vector3 p = (1, 2, 3)
Vector3 q = Vector3(0, 1, 0)             // or by the type's name
p.x = 5                                  // x y z, settable on variables
p.y += 1
Vector3 dir = (q - p).Normalized         // + - between vectors, * / by a number, unary -
float length = p.Magnitude
float d = Distance(p, q)
Vector3 step = MoveTowards(p, q, 0.5)
Vector2 flat = (Vector2) p               // drops z; (Vector3) a sets z = 0
Vector3 velocity
(p, velocity) = SmoothDamp(p, q, velocity, 0.3)   // two results at once

Vector2Int cell = (3, 4)                 // int vectors convert to float vectors by themselves
Vector2 center = cell
Vector2Int back = Round(center * 0.5)    // back with Round, Floor, Ceil or (Vector2Int)
Vector3Int big = Max((1, 5, 2), (4, 0, 3))
```

## Color and Quaternion

<!-- check: method unity -->
```tiny
Color red = (1, 0, 0)                    // (r, g, b) or (r, g, b, a)
Color faded = Lerp(red, (0, 0, 1), 0.5) * 0.8
faded.a = 0.5

Quaternion turn = Euler((0, 90, 0))      // default: identity
Quaternion tilt = AngleAxis(30, (1, 0, 0))
Quaternion look = LookRotation((0, 0, 1), (0, 1, 0))
Quaternion half = Slerp(turn, tilt, 0.5)
Vector3 forward = turn * (0, 0, 1)       // rotates a vector
float between = Angle(turn, Inverse(tilt))
Vector3 euler = half.EulerAngles
```

## Transform, Camera, Random, time

<!-- check: coroutine unity -->
```tiny
link Transform self
link Transform target

self.Position = (0, 1, 0)                // Position, LocalPosition, Rotation, LocalRotation, EulerAngles, Scale
self.Scale = (2, 2, 2)
self.LookAt(target)                      // a Transform or a point
loop
	self.Rotate((0, 90 * deltaTime, 0))  // Rotate and Translate in the transform's own space
	self.Translate((0, 0, deltaTime))   // forward, one unit per second
	if (Distance(self.Position, target.Position) < 1)
		break
	wait Frame()                         // the next frame

mainCamera.FieldOfView = 60              // FieldOfView, OrthographicSize, BackgroundColor
Vector3 screen = mainCamera.WorldToScreenPoint(self.Position)
float x = Random(-1.0, 1.0)              // floats: max inclusive
int roll = Random(1, 7)                  // ints: max exclusive, 1 to 6
float started = time                     // time, deltaTime, fixedDeltaTime, unscaledDeltaTime
wait Seconds(0.5)                        // scaled time; freezes while paused
Warning(alloc "Took " + (time - started) + " s")
Error("Something went wrong", roll)      // one or two values of any type
```

## The four entry points in Unity

A per-frame behaviour is a coroutine with `wait Frame()` in a loop:

<!-- check: coroutine unity -->
```tiny
link Transform follower
link Transform target
float speed = 2

loop
	follower.Position = MoveTowards(follower.Position, target.Position, speed * deltaTime)
	wait Frame()
```

A method that returns a point, called many times per frame (like the Function Plotter):

<!-- check: method unity -->
```tiny
in float t = 0
out Vector3 point

float angle = 2 * PI * t
point = (Cos(angle), Sin(angle) * 0.5, t)
```

An observable that drives a look from shared states:

<!-- check: observable unity -->
```tiny
link IFloat health
out float size = 0.5 + health / 100
out Color color = Lerp((1, 0.2, 0.2), (0.3, 1, 0.4), health / 100)
```

An event that fires on the frame a condition becomes true:

<!-- check: event unity -->
```tiny
link Transform player
link Transform goal
out float distance

wait Frame()
distance = Distance(player.Position, goal.Position)
if (distance < 2)
	invoke
	wait until change player.Position.x   // not again until the player moves
```

## Unity shared states

`Assets/TinyLang-Unity-SharedState` (assembly `Tiny.Unity.SharedState`) has ready objects for the shared state
interfaces. Drag any of them onto a `link` row.

| Kind | Types | Notes |
|---|---|---|
| Components | `BoolState`, `IntState`, `FloatState`, `StringState`, `Vector2State`, `Vector3State`, `ColorState`, `SharedEvent` | Start at the default value each Play mode; the live value shows in the Inspector. |
| Assets | Create > Shared State > Global Bool, Int, Float, String, Vector2, Vector3, Color, Event | One state for the whole project, with an optional log of every change. |
| UI controls as states | `ToggleState` (`IBool`), `SliderState` (`IFloat`), `DropdownState` (`IInt`, the index), `TextState` (`IString`), `ButtonEvent` (`IEvent`) | Put them on the control: the control itself is the state. |
| Bindings | `ToggleBinding`, `SliderBinding`, `TextBinding`, `ButtonEventBinding` | Keep a control and a separate state in step. |

Events show when they were last raised, and a button raises them by hand in Play mode. For your own C# fields of these
interfaces, `UniRef<T>` (`[SerializeField] UniRef<IFloat> speed;` then `speed.Interface`) accepts only objects that
implement `T`.

<!-- check: coroutine unity -->
```tiny
link IVector3 spawnPoint
link IColor tint
link Transform self

self.Position = spawnPoint               // a state converts to its value
tint = (1, 0.5, 0)                       // and assigning sets it
wait until change spawnPoint
self.Position = spawnPoint
```
