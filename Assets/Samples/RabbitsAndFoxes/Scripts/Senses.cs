using Unity.Scripting.LifecycleManagement;

namespace Tiny.Samples.RabbitsAndFoxes;

/// <summary>
/// What the creature that is deciding right now can sense: its own cell and the four cells next
/// to it, nothing further. The simulation points it at a creature before calling that creature's
/// script. Outside a simulation (a run from the Inspector) it senses an empty world.
/// </summary>
public static partial class Senses
{
	// Empty again on every entry to Play mode.
	[AutoStaticsCleanup]
	static Ecosystem _world;
	[AutoStaticsCleanup]
	static Creature _self;
	[NoAutoStaticsCleanup]
	static readonly System.Random _fallback = new();

	public static void Look(Ecosystem ecosystem, Creature creature)
	{
		_world = ecosystem;
		_self = creature;
	}

	public static void Clear() => Look(null, null);

	static bool Ready => _world != null && _self != null;

	public static float Grass(int dir) => Ready ? _world.GrassAt(_self.x, _self.y, dir) : 0;

	public static bool Rabbit(int dir) => Ready && _world.AnimalAt(_self.x, _self.y, dir) is { species: Species.Rabbit } c && c != _self;

	public static bool Fox(int dir) => Ready && _world.AnimalAt(_self.x, _self.y, dir) is { species: Species.Fox } c && c != _self;

	/// <summary>No animal in that cell (an animal's own cell counts as empty).</summary>
	public static bool Empty(int dir)
	{
		if (!Ready) return true;
		Creature c = _world.AnimalAt(_self.x, _self.y, dir);
		return c == null || c == _self;
	}

	/// <summary>0 up to (not including) 1, from the world's seeded random.</summary>
	public static float Random() => (float)(_world != null ? _world.random.NextDouble() : _fallback.NextDouble());

	/// <summary>North, East, South or West, at random.</summary>
	public static int RandomDir() => 1 + (_world != null ? _world.random.Next(4) : _fallback.Next(4));
}