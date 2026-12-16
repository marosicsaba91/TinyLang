[Home](../index.md) › **Examples**

# Examples in the project

Three sample scenes in `Assets/Samples`. Each has its own small language, so you can see how a language is cut to its
task. Open a scene, press Play, select an object with a TinyLang field and change its code in the Inspector while it
runs.

| Scene | Shows | Language |
|---|---|---|
| [Tiny Samples](#tiny-samples) | All four entry points, side by side, with shared states from UI controls | `SampleLang` |
| [FPS Training](#fps-training) | One long coroutine that runs a whole tutorial | `TrainingLang` |
| [Function Plotter](#function-plotter) | A method called thousands of times per frame | `PlotLang` |

## Tiny Samples

`Assets/Samples/Tiny Samples/TinySamples.unity`

<div class="placeholder">IMAGE PLACEHOLDER: the Tiny Samples scene with the sidebar showing a script</div>

The sidebar on the left picks an example and one of its scripts, and shows the script's code (a `TinyScriptView`).
The panels of each example hold sliders, toggles and buttons that are shared states themselves (`SliderState`,
`ToggleState`, `ButtonEvent`), linked into the scripts.

| Example | Entry point | What happens |
|---|---|---|
| Methods | `TinyUnityMethod<SampleLang, Unit, None>` | Clicking a unit runs its method with the unit as input: damage with a critical chance, healing in a range, a power times focus hit. |
| Functions | `TinyUnityMethod` with outputs | Temperature conversions, a score grade (size, color and letter at once), and the prime factors of a number (a `list<int>` output). |
| Observable | `TinyUnityObservable<SampleLang, (float size, Color color, string message)>` | Three balls whose look is computed from the UI: health, two levers, a lamp with power and brightness. |
| Event | `TinyUnityEvent<SampleLang, string>` | A pressure crossing a limit, both levers down or a button press, and five clicks within one second. |
| Coroutine | `TinyUnityCoroutine<SampleLang, None, None>` | A wanderer, a follower and a group of avoiders, each a `loop` with `wait Frame()`. |
| Snakes | `TinyUnityMethod<SampleLang, float, Vector3>` | Path functions: the head goes where the path is now, the trail where it was. |
| Sorting | `TinyUnityMethod<SampleLang, SortState, bool>` | Bubble, insertion and selection sort, one step per call, at a speed set by a slider. |

The fast-clicks event (Event › Yellow): a timer and a counter race, and whichever ends first ends the pass.

<!-- check: event unity -->
```tiny
link IEvent hit
out string message
int count = 0

wait Raised(hit)
count++
float start = time
task timer = fork wait Seconds(1)
task counter = fork loop
	wait Raised(hit)
	count++
	if (count >= 5)
		float t = time - start
		message = alloc "Time: " + t + " seconds"
		invoke
		stop fork

wait any timer, counter
stop timer, counter
```

The two-lever ball (Observable › Blue): it runs again whenever a lever changes.

<!-- check: observable unity -->
```tiny
link IBool leverA
link IBool leverB
bool open = leverA & leverB
out float size = open ? 1.3 : 0.8
out Color color = open ? (0.3, 1, 0.4) : (0.4, 0.4, 0.4)
out string message = open ? "Open" : "Closed"
```

The wanderer (Coroutine › Wanderer): a fork picks a new goal now and then, the main loop glides towards it.

<!-- check: coroutine unity -->
```tiny
link Transform self
float smoothTime = 0.3
float boundX = 5
float boundY = 3

Vector3 velocity
Vector3 goal

fork loop
	float waitTime = Random(0.1, 1)
	float x = Random(-boundX, boundX)
	float y = Random(-boundY, boundY)
	goal = (x, y, 0)
	wait Seconds(waitTime)

loop
	(self.Position, velocity) =
		SmoothDamp(self.Position, goal, velocity, smoothTime)
	wait Frame()
```

The prime factors (Functions › Prime Factors):

<!-- check: method unity -->
```tiny
in int number = 360
out list<int> factors = alloc []
int rest = number
int divisor = 2
while (divisor * divisor <= rest)
	if (rest % divisor == 0)
		factors.Add(divisor)
		rest = rest / divisor
	else
		divisor++
if (rest > 1)
	factors.Add(rest)
```

## FPS Training

`Assets/Samples/FPSTraining/FPSTraining.unity`

<div class="placeholder">IMAGE PLACEHOLDER: the FPS Training scene, first person view with the instruction text and the progress bar</div>

A first-person training course: look around, a timed run, a hurdle lane, floor buttons in order, parkour, carrying
boxes, a computer screen, a coin rush. The whole course is one `TinyUnityCoroutine<TrainingLang, None, None>` on the
`FPSTraining` object, about 200 lines. The C# side only moves the player, the boxes and the UI, and exposes everything
as shared states (`turned`, `inStart`, `jumped`, `buttons`, `boxes`, `coins`...). The script's `prog` drives the
progress bar; `onEnd` shows the completion panel.

`TrainingLang` has only what a UI training needs: the shared states, time, math, vectors and logging. A designer can
reorder the steps, change the limits or write new ones in the Inspector, during Play.

The timed run, step 2: a fork per way the attempt can end.

<!-- check: coroutine unity -->
```tiny
link IString instruction
link IString message
link IBool inStart
link IBool inMarker
float runLimit = 5

bool inTime = false
while (!inTime)
	instruction = "Stand on the green start pad"
	wait until inStart
	instruction = alloc "Run to the blue marker in " +
		runLimit + " seconds. The clock starts when you leave the pad"
	wait until !inStart
	float start = time
	task reach = fork wait until inMarker
	task limit = fork wait Seconds(runLimit)
	task clock = fork loop
		message = alloc "Time: " + Round(time - start, 1)
		wait Frame()
	wait any reach, limit
	stop reach, limit, clock
	inTime = inMarker
	if (inTime)
		float t = Round(time - start, 1)
		message = alloc "Made it in " + t + " seconds"
	else
		message = "Too slow! Try again"
```

## Function Plotter

`Assets/Samples/FunctionPlotter/FunctionPlotter.unity`

<div class="placeholder">IMAGE PLACEHOLDER: the Function Plotter scene with two curves and the timing panel</div>

Each plotter calls its `TinyUnityMethod<PlotLang, float, Vector3>` once per sample (1000 by default, up to 5000) with
`t` from 0 to 1, every frame, and draws the points with a LineRenderer. An edit shows on the next frame, and curves
that read `time` move on their own. A follower object rides along one curve. Each plotter has a C# twin
(`CSharpCurvePlotter`) computing the same curve, and the panel shows both timings per frame: the price of the
flexibility, measured.

`PlotLang` derives from `UniLang` but doesn't call `base.Define`: it registers only the math basics, vectors, time
and logging.

<!-- check: method unity -->
```tiny
in float t

float radiusMin = 0.2
float radiusMax = 1.5
float curved = 1
float leaves = 5

float an = 2 * PI * t
float leaveR = Abs(Sin(an * leaves / 2)) ^ 0.35
float r = Lerp(radiusMin, radiusMax, leaveR)

float y =
	Pow(leaveR, 1.8) * curved *
	Remap(Sin(time * 3 + t * 10),
	-1, 1, 0.5, 1)

float x = r * Cos(an)
float z = r * Sin(an)

out Vector3 point = (x, y, z)
```

Things to try: change `leaves` to 8; make the radius breathe with `float radiusMax = 1.5 + 0.5 * Sin(time * 2)`; raise
**Sample Count** and watch the milliseconds grow.
