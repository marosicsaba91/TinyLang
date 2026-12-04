namespace Tiny.Samples.RabbitsAndFoxes
{
    /// <summary>
    /// What the creature that is deciding right now can sense: its own cell and the four cells next
    /// to it, nothing further. The simulation points it at a creature before calling that creature's
    /// script. Outside a simulation (a run from the Inspector) it senses an empty world.
    /// </summary>
    public static class Senses
    {
        static Ecosystem world;
        static Creature self;
        static readonly System.Random Fallback = new();

        public static void Look(Ecosystem ecosystem, Creature creature)
        {
            world = ecosystem;
            self = creature;
        }

        public static void Clear() => Look(null, null);

        static bool Ready => world != null && self != null;

        public static float Grass(int dir) => Ready ? world.GrassAt(self.x, self.y, dir) : 0;

        public static bool Rabbit(int dir) => Ready && world.AnimalAt(self.x, self.y, dir) is { species: Species.Rabbit } c && c != self;

        public static bool Fox(int dir) => Ready && world.AnimalAt(self.x, self.y, dir) is { species: Species.Fox } c && c != self;

        /// <summary>No animal in that cell (an animal's own cell counts as empty).</summary>
        public static bool Empty(int dir)
        {
            if (!Ready) return true;
            Creature c = world.AnimalAt(self.x, self.y, dir);
            return c == null || c == self;
        }

        /// <summary>0 up to (not including) 1, from the world's seeded random.</summary>
        public static float Random() => (float)(world != null ? world.Random.NextDouble() : Fallback.NextDouble());

        /// <summary>North, East, South or West, at random.</summary>
        public static int RandomDir() => 1 + (world != null ? world.Random.Next(4) : Fallback.Next(4));
    }
}
