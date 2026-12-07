using System.Collections.Generic;
using System.Diagnostics;
using Tiny.Runtime;
using UnityEngine;

namespace Tiny.Samples.RabbitsAndFoxes;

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
	public UniMethod<SimLang, (float energy, int age), (int action, int dir, float energyChange)> grass = new()
	{
		Code = DefaultScripts.grass
	};
	public UniMethod<SimLang, (float energy, int age), (int action, int dir, float energyChange)> rabbit = new()
	{
		Code = DefaultScripts.rabbit
	};
	public UniMethod<SimLang, (float energy, int age), (int action, int dir, float energyChange)> fox = new()
	{
		Code = DefaultScripts.fox
	};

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

	const int _historyLength = 400;
	const int _graphWidth = 400;
	const int _graphHeight = 140;
	const float _grassFull = 5;

	static readonly Color32 _soilColor = new(45, 35, 25, 255);
	static readonly Color32 _grassColor = new(70, 170, 60, 255);
	static readonly Color32 _rabbitColor = new(240, 240, 230, 255);
	static readonly Color32 _foxColor = new(245, 120, 30, 255);
	static readonly Color32 _graphBackground = new(20, 22, 28, 255);

	Ecosystem _world;
	Texture2D _gridTexture;
	Color32[] _gridPixels;
	Texture2D _graphTexture;
	Color32[] _graphPixels;
	readonly List<int> _rabbitHistory = new();
	readonly List<int> _foxHistory = new();
	readonly List<float> _grassHistory = new();
	readonly Stopwatch _stopwatch = new();
	float _accumulator;
	float _msLastTick;
	int _callsLastTick;
	string _problem;
	string _seedText;

	public Ecosystem World => _world;

	void Start()
	{
		_seedText = seed.ToString();
		ResetWorld();
	}

	/// <summary>A new world from the seed, grid size and start populations.</summary>
	public void ResetWorld()
	{
		_world = new(gridSize, gridSize, seed, rules);
		_world.Populate(grassCover, startRabbits, startFoxes);
		_rabbitHistory.Clear();
		_foxHistory.Clear();
		_grassHistory.Clear();
		_accumulator = 0;
		_problem = null;
		Record();
		Draw();
	}

	void FixedUpdate()
	{
		if (!running || _world == null) return;
		_accumulator += Time.fixedDeltaTime;
		float interval = 1f / ticksPerSecond;
		if (_accumulator < interval) return;
		// At most one tick per FixedUpdate: a slow tick doesn't snowball into catch-up ticks.
		_accumulator = Mathf.Min(_accumulator - interval, interval);
		TickOnce();
	}

	/// <summary>One tick of the world. Returns false (and pauses) when a script can't run.</summary>
	public bool TickOnce()
	{
		if (!ScriptsReady()) return false;

		_problem = null;
		_callsLastTick = 0;
		_stopwatch.Restart();
		bool ok = _world.Step(Decide);
		_stopwatch.Stop();
		Senses.Clear();
		_msLastTick = (float)_stopwatch.Elapsed.TotalMilliseconds;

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
				_problem = $"The {s} script has a compile error: see the Inspector.";
				return false;
			}
			// Paused in the Inspector (a breakpoint, or stepping): a call from here would restart that run.
			Execution run = method.LastRun;
			if (run != null && run.Status == ExecutionStatus.Running && run.IsPaused)
			{
				_problem = $"The {s} script is paused in the Inspector.";
				return false;
			}
		}
		return true;
	}

	Decision? Decide(Creature c)
	{
		UniMethod<SimLang, (float energy, int age), (int action, int dir, float energyChange)> method = MethodOf(c.species);
		Senses.Look(_world, c);
		(int action, int dir, float energyChange) result = method.Run((c.energy, c.age), this);
		_callsLastTick++;
		if (method.LastRun.Status != ExecutionStatus.Finished)
		{
			_problem = $"The {c.species} script failed: see the Console.";
			return null;
		}
		return new Decision
		{
			action = result.action,
			dir = result.dir,
			energyChange = result.energyChange
		};
	}

	// ---- Statistics ----------------------------------------------------------------------

	void Record()
	{
		int rabbits = 0;
		int foxes = 0;
		float grassEnergy = 0;
		foreach (Creature c in _world.Creatures)
		{
			if (!c.alive) continue;
			if (c.species == Species.Rabbit) rabbits++;
			else if (c.species == Species.Fox) foxes++;
			else grassEnergy += c.energy;
		}
		_rabbitHistory.Add(rabbits);
		_foxHistory.Add(foxes);
		_grassHistory.Add(grassEnergy);
		if (_rabbitHistory.Count > _historyLength)
		{
			_rabbitHistory.RemoveAt(0);
			_foxHistory.RemoveAt(0);
			_grassHistory.RemoveAt(0);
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
		if (_gridTexture == null || _gridTexture.width != _world.width || _gridTexture.height != _world.height)
		{
			if (_gridTexture != null) Destroy(_gridTexture);
			_gridTexture = new(_world.width, _world.height, TextureFormat.RGBA32, false)
			{
				filterMode = FilterMode.Point
			};
			_gridPixels = new Color32[_world.width * _world.height];
		}
		for (int y = 0; y < _world.height; y++)
			for (int x = 0; x < _world.width; x++)
			{
				Color32 color = _soilColor;
				Creature animal = _world.AnimalAt(x, y);
				Creature plant = _world.PlantAt(x, y);
				if (animal != null) color = animal.species == Species.Fox ? _foxColor : _rabbitColor;
				else if (plant != null) color = Color32.Lerp(_soilColor, _grassColor, 0.25f + 0.75f * Mathf.Clamp01(plant.energy / _grassFull));
				_gridPixels[y * _world.width + x] = color;
			}
		_gridTexture.SetPixels32(_gridPixels);
		_gridTexture.Apply();
	}

	void DrawGraph()
	{
		if (_graphTexture == null)
		{
			_graphTexture = new(_graphWidth, _graphHeight, TextureFormat.RGBA32, false);
			_graphPixels = new Color32[_graphWidth * _graphHeight];
		}
		for (int i = 0; i < _graphPixels.Length; i++) _graphPixels[i] = _graphBackground;

		// Rabbits and foxes share one scale; the grass has its own.
		float animalMax = 10;
		float grassMax = 1;
		for (int i = 0; i < _rabbitHistory.Count; i++)
		{
			animalMax = Mathf.Max(animalMax, _rabbitHistory[i], _foxHistory[i]);
			grassMax = Mathf.Max(grassMax, _grassHistory[i]);
		}
		Color32 dimGrass = Color32.Lerp(_graphBackground, _grassColor, 0.6f);
		for (int i = 1; i < _rabbitHistory.Count; i++)
		{
			int x0 = (i - 1) * (_graphWidth - 1) / (_historyLength - 1);
			int x1 = i * (_graphWidth - 1) / (_historyLength - 1);
			Line(x0, Y(_grassHistory[i - 1], grassMax), x1, Y(_grassHistory[i], grassMax), dimGrass);
			Line(x0, Y(_rabbitHistory[i - 1], animalMax), x1, Y(_rabbitHistory[i], animalMax), _rabbitColor);
			Line(x0, Y(_foxHistory[i - 1], animalMax), x1, Y(_foxHistory[i], animalMax), _foxColor);
		}
		_graphTexture.SetPixels32(_graphPixels);
		_graphTexture.Apply();
	}

	static int Y(float value, float max) => Mathf.RoundToInt(value / max * (_graphHeight - 3)) + 1;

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
			if (x0 >= 0 && x0 < _graphWidth && y0 >= 0 && y0 < _graphHeight) _graphPixels[y0 * _graphWidth + x0] = color;
			if (x0 == x1 && y0 == y1) break;
			int e2 = 2 * err;
			if (e2 >= dy)
			{
				err += dy;
				x0 += sx;
			}
			if (e2 <= dx)
			{
				err += dx;
				y0 += sy;
			}
		}
	}

	void OnDestroy()
	{
		Senses.Clear();
		if (_gridTexture != null) Destroy(_gridTexture);
		if (_graphTexture != null) Destroy(_graphTexture);
	}

	// ---- Controls ------------------------------------------------------------------------

	void OnGUI()
	{
		if (_world == null) return;
		const float panelWidth = 300;

		GUILayout.BeginArea(new(10, 10, panelWidth, Screen.height - 20));
		GUILayout.BeginVertical(GUI.skin.box);
		GUILayout.Label($"Tick {_world.Tick}   {_callsLastTick} calls, {_msLastTick:0.0} ms");
		int last = _rabbitHistory.Count - 1;
		ColoredLabel($"Rabbits {_rabbitHistory[last]}", _rabbitColor);
		ColoredLabel($"Foxes {_foxHistory[last]}", _foxColor);
		ColoredLabel($"Grass {_world.Count(Species.Grass)} plants, {_grassHistory[last]:0} energy", _grassColor);
		GUILayout.Box(_graphTexture, GUILayout.Width(panelWidth - 10), GUILayout.Height(_graphHeight * (panelWidth - 10) / _graphWidth));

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
		_seedText = GUILayout.TextField(_seedText);
		if (int.TryParse(_seedText, out int parsed)) seed = parsed;
		GUILayout.EndHorizontal();
		gridSize = Mathf.RoundToInt(Slider("Grid size", gridSize, 10, 100));
		grassCover = Slider("Grass cover", grassCover, 0, 1, "0.00");
		startRabbits = Mathf.RoundToInt(Slider("Rabbits", startRabbits, 0, 1000));
		startFoxes = Mathf.RoundToInt(Slider("Foxes", startFoxes, 0, 500));
		GUILayout.Label("(the four above apply on Reset)");
		ticksPerSecond = Slider("Ticks / s", ticksPerSecond, 1, 50, "0");

		if (_problem != null)
		{
			Color previous = GUI.color;
			GUI.color = new(1f, 0.5f, 0.45f);
			GUILayout.Label(_problem);
			GUI.color = previous;
		}
		GUILayout.EndVertical();
		GUILayout.EndArea();

		// The grid fills the rest of the screen, square.
		float size = Mathf.Max(50, Mathf.Min(Screen.width - panelWidth - 30, Screen.height - 20));
		GUI.DrawTexture(new(panelWidth + 20, 10, size, size), _gridTexture);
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