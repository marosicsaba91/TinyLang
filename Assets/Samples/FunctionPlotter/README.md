# Function Plotter

Open `FunctionPlotter.unity` and press Play.

## What it shows

The **method** runtime: a `UniMethod` runs to completion in one call. Each plotter calls its method
1000 times per frame, once per sample, with `t` going from 0 to 1, and draws the returned points with
a LineRenderer. Because the curve is rebuilt every frame, an edit to the code in the Inspector shows up
on the next frame. The panel in the top left shows, for each plotter, how many samples it computed in
the last frame, how many milliseconds that took, and whether it succeeded.

- **Plotter A** draws a Lissajous curve. Its child **Follower** moves along it at a steady speed and
  turns to face the curve's direction.
- **Plotter B** draws a 3D helix.
- The **Preset** dropdown in the Inspector switches a plotter to another
  script: Circle, Lissajous, Helix, Rose, or Wobble, which reads `time` and so moves on its own.
  Switching replaces the code, so your edits to it are lost.

The plotter also draws in Edit mode. While a compile error is shown, the last good curve stays. While
the script is paused in the Inspector (a breakpoint, or stepping with ⏭), the plotter stops calling it,
so the paused run isn't restarted.

## The language

`PlotLang : UniLang` (`Scripts/PlotLang.cs`) registers only curve math. It doesn't call `base.Define`,
so nothing else from UniLang is visible:

- `Sin`, `Cos`, `Tan`, `Abs`, `Pow`, `Sqrt`, `Lerp`, `Clamp` (all on `float`)
- `PI` and `time` (read-only globals)
- `Vector3` literals: `point = (x, y, z)`

The signature is `UniMethod<PlotLang, float, Vector3>`; the code names its rows `in float t` and
`out Vector3 point`.

## Scripts

| File | Purpose |
|---|---|
| `PlotLang.cs` | The language |
| `CurvePresets.cs` | The five starting scripts |
| `CurvePlotter.cs` | Calls the method once per sample (default 1000) every frame and feeds the LineRenderer |
| `CurveFollower.cs` | Moves along a plotter's curve at an adjustable speed, optionally facing the tangent |
| `CSharpCurvePlotter.cs` | The same curves written in plain C#, timed the same way, for comparison |
| `PlotterHud.cs` | Samples, milliseconds and success per plotter, per frame |

## Live edits to try

1. Select **Plotter A** and change `fx` to `5` and `fy` to `4`: the follower now runs along the new curve.
2. On the Rose preset, set `k` to `3`, then to `7`. Then change `r` to `3 * Abs(Cos(k * a))` to fill in
   the gaps between the petals.
3. On the Helix preset, make the radius grow along the helix with `float radius = Lerp(0.2, 2, t)`, or
   make it breathe with `float radius = 1.5 + 0.5 * Sin(time * 2)`.

Each plotter has a **(C#)** clone behind it that computes the same curve in plain C#; the panel lists
its milliseconds below the TinyLang ones.

Raise **Sample Count** to 5000 and watch the milliseconds per frame grow with it.
