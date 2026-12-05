# Function Plotter

Open `FunctionPlotter.unity` and press Play.

## What it shows

The **method** runtime: a `UniMethod` runs to completion in one call. Each plotter calls its method
1000 times per frame, once per sample, with `t` going from 0 to 1, and draws the returned points with
a LineRenderer. Because the curve is rebuilt every frame, an edit to the code in the Inspector shows up
on the next frame. The panel in the top left shows how many calls each plotter made in the last frame
and how many milliseconds they took.

- **Plotter A** draws a Lissajous curve. Its child **Follower** moves along it at a steady speed and
  turns to face the curve's direction.
- **Plotter B** draws a 3D helix.
- The buttons in the panel (or the **Preset** dropdown in the Inspector) switch a plotter to another
  script: Circle, Lissajous, Helix, Rose, or Wobble, which reads `time` and so moves on its own.
  Switching replaces the code, so your edits to it are lost.

The plotter also draws in Edit mode. While a compile error is shown, the last good curve stays. While
the script is paused in the Inspector (a breakpoint, or stepping with ⏭), the plotter stops calling it,
so the paused run isn't restarted.

## The language

`PlotLang : UniLang` (`Scripts/PlotLang.cs`) doesn't call `base.Define`: it picks the library sets it
needs.

- `TinyLibrary.AddMathBasics`: `Sin`, `Cos`, `Tan`, `Pow`, `Sqrt`, `Lerp`, `Remap`, `Abs`, `Sign`, `Min`,
  `Max`, `Clamp`, `Clamp01`, `Round` and the global `PI`
- `TinyLibrary_Unity.AddVectors`: `Vector3` literals (`point = (x, y, z)`), `X`, `Y`, `Z` and vector math
- `TinyLibrary_Unity.AddUnityTime`: the globals `time`, `deltaTime`, `fixedDeltaTime`, `unscaledDeltaTime`
- `TinyLibrary_Unity.AddLogging`: `Log`, `Warning`, `Error`

The signature is `UniMethod<PlotLang, float, Vector3>`; the code names its rows `[In] float t` and
`[Out] Vector3 point`.

## Scripts

| File | Purpose |
|---|---|
| `PlotLang.cs` | The language |
| `CurvePresets.cs` | The five starting scripts |
| `CurvePlotter.cs` | Calls the method once per sample (default 1000) every frame and feeds the LineRenderer |
| `CurveFollower.cs` | Moves along a plotter's curve at an adjustable speed, optionally facing the tangent |
| `PlotterHud.cs` | Calls and milliseconds per frame, and the preset buttons |

## Live edits to try

1. Select **Plotter A** and change `fx` to `5` and `fy` to `4`: the follower now runs along the new curve.
2. On the Rose preset, set `k` to `3`, then to `7`. Then change `r` to `3 * Abs(Cos(k * a))` to fill in
   the gaps between the petals.
3. On the Helix preset, make the radius grow along the helix with `float radius = Lerp(0.2, 2, t)`, or
   make it breathe with `float radius = 1.5 + 0.5 * Sin(time * 2)`.

Raise **Sample Count** to 5000 and watch the milliseconds per frame grow with it.
