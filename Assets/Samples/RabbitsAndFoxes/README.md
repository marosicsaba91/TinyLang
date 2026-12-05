# Rabbits and Foxes

Open `RabbitsAndFoxes.unity` and press Play.

## What it shows

Many small method calls driving a simulation. The world is a grid that wraps around at its edges.
Each cell holds at most one plant and at most one animal:

- **Grass** grows back after grazing and now and then seeds a bare cell next to it.
- **Rabbits** eat grass, hop towards greener cells, run from foxes and have young when they have
  energy to spare. A rabbit dies when its energy reaches 0.
- **Foxes** hunt the rabbits next to them, wander, have cubs, and starve without food.

Each species' behaviour is one `UniMethod` on the **Ecosystem** object, called once per creature per
tick. All creatures decide first, looking at the same world; then C# applies the decisions one by one,
in an order shuffled with the seeded random. So the same seed and scripts always play out the same
way. The ticks run in `FixedUpdate`, at the **Ticks / s** rate.

The panel shows the tick, how many script calls the last tick made and how long it took, the
populations, and a graph of the last 400 ticks (rabbits and foxes share a scale, the grass energy has
its own). Below it are the controls: Start / Pause, Step (one tick), Reset with a seed, and the grid
size and start populations that Reset uses. With the default scripts the populations rise and fall in
turn: rabbits boom, foxes follow, rabbits crash, foxes starve, and again.

## The language

`SimLang : UniLang` (`Scripts/SimLang.cs`) holds only what one creature needs. It has no access to the
grid as a whole: a creature senses its own cell and the four next to it.

- `Grass(dir)` the grass energy in that cell (0 when bare); `Rabbit(dir)`, `Fox(dir)`, `Empty(dir)`
  (no animal there)
- `Random()` (0 to 1) and `RandomDir()`, from the simulation's seeded random
- Directions `Here`, `North`, `East`, `South`, `West`, and actions `Stay`, `Move`, `Eat`, `Reproduce`
- The math basics (`TinyLibrary.AddMathBasics`): `Abs`, `Sign`, `Min`, `Max`, `Clamp`, `Clamp01`, `Round`,
  `Sin`, `Cos`, `Tan`, `Pow`, `Sqrt`, `Lerp`, `Remap` and `PI`

The signature is
`UniMethod<SimLang, (float energy, int age), (int action, int dir, float energyChange)>`:

| Row | Meaning |
|---|---|
| `[In] float energy` | the creature's energy |
| `[In] int age` | ticks since it was born |
| `[Out] int action` | `Stay`, `Move` (to an empty cell), `Eat` (a rabbit eats the grass there, a fox the rabbit there, and steps into the cell) or `Reproduce` (the young gets half the energy) |
| `[Out] int dir` | where to do it: `Here` or a neighbour |
| `[Out] float energyChange` | added to the energy after the action: the cost of living, or the grass's growth |

The numbers that are not up to the scripts (start energies, the size of a rabbit's bite, the grass
roots a rabbit can't eat, what a fox gets from a rabbit) are in **Rules** on the Ecosystem object.

Run from the Inspector's ▶, a script senses an empty world: there is no creature to look from.

## Scripts

| File | Purpose |
|---|---|
| `SimLang.cs` | The language |
| `Senses.cs` | What the deciding creature can sense; SimLang's functions read it |
| `DefaultScripts.cs` | The starting Grass, Rabbit and Fox scripts |
| `Ecosystem.cs` | The grid world in plain C#: deciding, then applying, the rules |
| `EcosystemSim.cs` | The component: ticks in FixedUpdate, draws the grid and the graph, the controls |

## Live edits to try

1. Make foxes greedy: in the Fox script change `energy < 20` to `energy < 40`. Foxes boom, eat
   nearly every rabbit, then starve. Change it back and press Reset.
2. Make rabbits braver: in the Rabbit script, delete the `if (fox > 0)` block (or change it to
   `if (fox > 0 & energy < 5)`). The foxes climb much higher, and the swings get wild enough to
   nearly wipe both out.
3. Slow the grass down: in the Grass script, change `Min(0.3, 5 - energy)` to `Min(0.1, 5 - energy)`.
   The rabbits settle at a fraction of their number, and the swings calm down.

The world keeps going while you type; a compile error pauses it until the script compiles again.
