using System.Collections.Generic;
using System.Diagnostics;
using Tiny.Runtime;
using UnityEngine;

namespace Tiny.Samples.RabbitsAndFoxes
{
    /// <summary>
    /// Runs the Rabbits and Foxes world. Each species' behaviour is a TinyLang method, called once per
    /// creature per tick: it gets the creature's energy and age (and senses the cells next to it
    /// through SimLang), and returns an action, a direction and an energy change. The
    /// <see cref="Ecosystem"/> applies all decisions after everyone has decided. Ticks run in
    /// FixedUpdate at an adjustable rate. Everything is drawn with IMGUI: the grid, the population
    /// counts, a population graph and the controls.
    /// </summary>
    public class EcosystemSim : MonoBehaviour
    {
        [Header("Behaviour: called once per creature per tick")]
        public UniMethod<SimLang, (float energy, int age), (int action, int dir, float energyChange)> grass = new() { Code = DefaultScripts.Grass };
        public UniMethod<SimLang, (float energy, int age), (int action, int dir, float energyChange)> rabbit = new() { Code = DefaultScripts.Rabbit };
        public UniMethod<SimLang, (float energy, int age), (int action, int dir, float energyChange)> fox = new() { Code = DefaultScripts.Fox };

        [Header("World (used by Reset)")]
        public int seed = 1;
        [Range(10, 100)] public int gridSize = 40;
        [Range(0, 1)] public float grassCover = 0.5f;
        [Range(0, 1000)] public int startRabbits = 80;
        [Range(0, 500)] public int startFoxes = 20;
        public EcosystemRules rules = new();

        [Header("Running")]
        [Range(1, 50)] public float ticksPerSecond = 10;
        public bool running = true;

        const int HistoryLength = 400;
        const int GraphWidth = 400;
        const int GraphHeight = 140;
        const float GrassFull = 5;

        static readonly Color32 SoilColor = new(45, 35, 25, 255);
        static readonly Color32 GrassColor = new(70, 170, 60, 255);
        static readonly Color32 RabbitColor = new(240, 240, 230, 255);
        static readonly Color32 FoxColor = new(245, 120, 30, 255);
        static readonly Color32 GraphBackground = new(20, 22, 28, 255);

        Ecosystem world;
        Texture2D gridTexture;
        Color32[] gridPixels;
        Texture2D graphTexture;
        Color32[] graphPixels;
        readonly List<int> rabbitHistory = new();
        readonly List<int> foxHistory = new();
        readonly List<float> grassHistory = new();
        readonly Stopwatch stopwatch = new();
        float accumulator;
        float msLastTick;
        int callsLastTick;
        string problem;
        string seedText;

        public Ecosystem World => world;

        void Start()
        {
            seedText = seed.ToString();
            ResetWorld();
        }

        /// <summary>A new world from the seed, grid size and start populations.</summary>
        public void ResetWorld()
        {
            world = new Ecosystem(gridSize, gridSize, seed, rules);
            world.Populate(grassCover, startRabbits, startFoxes);
            rabbitHistory.Clear();
            foxHistory.Clear();
            grassHistory.Clear();
            accumulator = 0;
            problem = null;
            Record();
            Draw();
        }

        void FixedUpdate()
        {
            if (!running || world == null) return;
            accumulator += Time.fixedDeltaTime;
            float interval = 1f / ticksPerSecond;
            if (accumulator < interval) return;
            // At most one tick per FixedUpdate: a slow tick doesn't snowball into catch-up ticks.
            accumulator = Mathf.Min(accumulator - interval, interval);
            TickOnce();
        }

        /// <summary>One tick of the world. Returns false (and pauses) when a script can't run.</summary>
        public bool TickOnce()
        {
            if (!ScriptsReady()) return false;

            problem = null;
            callsLastTick = 0;
            stopwatch.Restart();
            bool ok = world.Step(Decide);
            stopwatch.Stop();
            Senses.Clear();
            msLastTick = (float)stopwatch.Elapsed.TotalMilliseconds;

            if (!ok)
            {
                running = false;
                return false;
            }
            Record();
            Draw();
            return true;
        }

        UniMethod<SimLang, (float energy, int age), (int action, int dir, float energyChange)> MethodOf(Species species) =>
            species == Species.Grass ? grass : species == Species.Rabbit ? rabbit : fox;

        bool ScriptsReady()
        {
            for (Species s = Species.Grass; s <= Species.Fox; s++)
            {
                UniMethod<SimLang, (float energy, int age), (int action, int dir, float energyChange)> method = MethodOf(s);
                if (method.GetCompiled() == null)
                {
                    problem = $"The {s} script has a compile error: see the Inspector.";
                    return false;
                }
                // Paused in the Inspector (a breakpoint, or stepping): a call from here would restart that run.
                Execution run = method.LastRun;
                if (run != null && run.Status == ExecutionStatus.Running && run.IsPaused)
                {
                    problem = $"The {s} script is paused in the Inspector.";
                    return false;
                }
            }
            return true;
        }

        Decision? Decide(Creature c)
        {
            UniMethod<SimLang, (float energy, int age), (int action, int dir, float energyChange)> method = MethodOf(c.species);
            Senses.Look(world, c);
            (int action, int dir, float energyChange) result = method.Run((c.energy, c.age), this);
            callsLastTick++;
            if (method.LastRun.Status != ExecutionStatus.Finished)
            {
                problem = $"The {c.species} script failed: see the Console.";
                return null;
            }
            return new Decision { action = result.action, dir = result.dir, energyChange = result.energyChange };
        }

        // ---- Statistics ----------------------------------------------------------------------

        void Record()
        {
            int rabbits = 0;
            int foxes = 0;
            float grassEnergy = 0;
            foreach (Creature c in world.Creatures)
            {
                if (!c.alive) continue;
                if (c.species == Species.Rabbit) rabbits++;
                else if (c.species == Species.Fox) foxes++;
                else grassEnergy += c.energy;
            }
            rabbitHistory.Add(rabbits);
            foxHistory.Add(foxes);
            grassHistory.Add(grassEnergy);
            if (rabbitHistory.Count > HistoryLength)
            {
                rabbitHistory.RemoveAt(0);
                foxHistory.RemoveAt(0);
                grassHistory.RemoveAt(0);
            }
        }

        // ---- Drawing -------------------------------------------------------------------------

        void Draw()
        {
            DrawGrid();
            DrawGraph();
        }

        void DrawGrid()
        {
            if (gridTexture == null || gridTexture.width != world.Width || gridTexture.height != world.Height)
            {
                if (gridTexture != null) Destroy(gridTexture);
                gridTexture = new Texture2D(world.Width, world.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                gridPixels = new Color32[world.Width * world.Height];
            }
            for (int y = 0; y < world.Height; y++)
            for (int x = 0; x < world.Width; x++)
            {
                Color32 color = SoilColor;
                Creature animal = world.AnimalAt(x, y);
                Creature plant = world.PlantAt(x, y);
                if (animal != null) color = animal.species == Species.Fox ? FoxColor : RabbitColor;
                else if (plant != null) color = Color32.Lerp(SoilColor, GrassColor, 0.25f + 0.75f * Mathf.Clamp01(plant.energy / GrassFull));
                gridPixels[y * world.Width + x] = color;
            }
            gridTexture.SetPixels32(gridPixels);
            gridTexture.Apply();
        }

        void DrawGraph()
        {
            if (graphTexture == null)
            {
                graphTexture = new Texture2D(GraphWidth, GraphHeight, TextureFormat.RGBA32, false);
                graphPixels = new Color32[GraphWidth * GraphHeight];
            }
            for (int i = 0; i < graphPixels.Length; i++) graphPixels[i] = GraphBackground;

            // Rabbits and foxes share one scale; the grass has its own.
            float animalMax = 10;
            float grassMax = 1;
            for (int i = 0; i < rabbitHistory.Count; i++)
            {
                animalMax = Mathf.Max(animalMax, rabbitHistory[i], foxHistory[i]);
                grassMax = Mathf.Max(grassMax, grassHistory[i]);
            }
            Color32 dimGrass = Color32.Lerp(GraphBackground, GrassColor, 0.6f);
            for (int i = 1; i < rabbitHistory.Count; i++)
            {
                int x0 = (i - 1) * (GraphWidth - 1) / (HistoryLength - 1);
                int x1 = i * (GraphWidth - 1) / (HistoryLength - 1);
                Line(x0, Y(grassHistory[i - 1], grassMax), x1, Y(grassHistory[i], grassMax), dimGrass);
                Line(x0, Y(rabbitHistory[i - 1], animalMax), x1, Y(rabbitHistory[i], animalMax), RabbitColor);
                Line(x0, Y(foxHistory[i - 1], animalMax), x1, Y(foxHistory[i], animalMax), FoxColor);
            }
            graphTexture.SetPixels32(graphPixels);
            graphTexture.Apply();
        }

        static int Y(float value, float max) => Mathf.RoundToInt(value / max * (GraphHeight - 3)) + 1;

        void Line(int x0, int y0, int x1, int y1, Color32 color)
        {
            // Bresenham.
            int dx = Mathf.Abs(x1 - x0);
            int dy = -Mathf.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1;
            int sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            while (true)
            {
                if (x0 >= 0 && x0 < GraphWidth && y0 >= 0 && y0 < GraphHeight) graphPixels[y0 * GraphWidth + x0] = color;
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        void OnDestroy()
        {
            Senses.Clear();
            if (gridTexture != null) Destroy(gridTexture);
            if (graphTexture != null) Destroy(graphTexture);
        }

        // ---- Controls ------------------------------------------------------------------------

        void OnGUI()
        {
            if (world == null) return;
            const float panelWidth = 300;

            GUILayout.BeginArea(new Rect(10, 10, panelWidth, Screen.height - 20));
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label($"Tick {world.Tick}   {callsLastTick} calls, {msLastTick:0.0} ms");
            int last = rabbitHistory.Count - 1;
            ColoredLabel($"Rabbits {rabbitHistory[last]}", RabbitColor);
            ColoredLabel($"Foxes {foxHistory[last]}", FoxColor);
            ColoredLabel($"Grass {world.Count(Species.Grass)} plants, {grassHistory[last]:0} energy", GrassColor);
            GUILayout.Box(graphTexture, GUILayout.Width(panelWidth - 10), GUILayout.Height(GraphHeight * (panelWidth - 10) / GraphWidth));

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(running ? "Pause" : "Start")) running = !running;
            if (GUILayout.Button("Step"))
            {
                running = false;
                TickOnce();
            }
            if (GUILayout.Button("Reset")) ResetWorld();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Seed", GUILayout.Width(80));
            seedText = GUILayout.TextField(seedText);
            if (int.TryParse(seedText, out int parsed)) seed = parsed;
            GUILayout.EndHorizontal();
            gridSize = Mathf.RoundToInt(Slider("Grid size", gridSize, 10, 100));
            grassCover = Slider("Grass cover", grassCover, 0, 1, "0.00");
            startRabbits = Mathf.RoundToInt(Slider("Rabbits", startRabbits, 0, 1000));
            startFoxes = Mathf.RoundToInt(Slider("Foxes", startFoxes, 0, 500));
            GUILayout.Label("(the four above apply on Reset)");
            ticksPerSecond = Slider("Ticks / s", ticksPerSecond, 1, 50, "0");

            if (problem != null)
            {
                Color previous = GUI.color;
                GUI.color = new Color(1f, 0.5f, 0.45f);
                GUILayout.Label(problem);
                GUI.color = previous;
            }
            GUILayout.EndVertical();
            GUILayout.EndArea();

            // The grid fills the rest of the screen, square.
            float size = Mathf.Max(50, Mathf.Min(Screen.width - panelWidth - 30, Screen.height - 20));
            GUI.DrawTexture(new Rect(panelWidth + 20, 10, size, size), gridTexture);
        }

        static void ColoredLabel(string text, Color32 color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUILayout.Label(text);
            GUI.color = previous;
        }

        static float Slider(string label, float value, float min, float max, string format = "0")
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{label} {value.ToString(format)}", GUILayout.Width(120));
            value = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.EndHorizontal();
            return value;
        }
    }
}
