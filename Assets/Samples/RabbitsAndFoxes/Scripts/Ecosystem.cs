using System;
using System.Collections.Generic;

namespace Tiny.Samples.RabbitsAndFoxes
{
    public enum Species
    {
        Grass,
        Rabbit,
        Fox,
    }

    /// <summary>What a creature's script can decide to do. The script reads these as globals.</summary>
    public static class Act
    {
        public const int Stay = 0;
        public const int Move = 1;
        public const int Eat = 2;
        public const int Reproduce = 3;
    }

    /// <summary>The directions a creature can sense and act in. The script reads these as globals.</summary>
    public static class Dir
    {
        public const int Here = 0;
        public const int North = 1;
        public const int East = 2;
        public const int South = 3;
        public const int West = 4;

        public static readonly int[] Dx = { 0, 0, 1, 0, -1 };
        public static readonly int[] Dy = { 0, 1, 0, -1, 0 };
    }

    /// <summary>One creature's choice for this tick, as its script returned it.</summary>
    public struct Decision
    {
        public int action;
        public int dir;
        public float energyChange;
    }

    public sealed class Creature
    {
        public Species species;
        public float energy;
        public int age;
        public int x;
        public int y;
        public bool alive = true;
        public Decision decision;
    }

    /// <summary>The numbers of the world that are not up to the scripts.</summary>
    [Serializable]
    public sealed class EcosystemRules
    {
        public float grassStartEnergy = 3;
        public float rabbitStartEnergy = 10;
        public float foxStartEnergy = 20;
        /// <summary>How much grass energy a rabbit eats with one Eat.</summary>
        public float biteSize = 2;
        /// <summary>The grass energy a rabbit can't eat: grazed grass grows back from it.</summary>
        public float grassRoots = 0.5f;
        /// <summary>How much energy a fox gets from eating a rabbit.</summary>
        public float rabbitMeal = 12;
    }

    /// <summary>
    /// The grid world, in plain C#. Each cell holds at most one plant (grass) and at most one animal
    /// (a rabbit or a fox). The world wraps around at its edges. A tick has two phases: first every
    /// creature decides (its script sees the world as it was at the start of the tick), then the
    /// decisions are applied one by one, in an order shuffled with the world's seeded random, so a run
    /// with the same seed and scripts always plays out the same way.
    /// </summary>
    public sealed class Ecosystem
    {
        public readonly int Width;
        public readonly int Height;
        public readonly EcosystemRules Rules;
        public readonly Random Random;

        readonly Creature[] plants;
        readonly Creature[] animals;
        readonly List<Creature> creatures = new();
        readonly List<Creature> order = new();
        readonly List<Creature> born = new();

        public int Tick { get; private set; }
        public IReadOnlyList<Creature> Creatures => creatures;

        public Ecosystem(int width, int height, int seed, EcosystemRules rules)
        {
            Width = width;
            Height = height;
            Rules = rules;
            Random = new Random(seed);
            plants = new Creature[width * height];
            animals = new Creature[width * height];
        }

        /// <summary>Fills the world: grass on a share of the cells, then the animals on free cells.</summary>
        public void Populate(float grassCover, int rabbits, int foxes)
        {
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if (Random.NextDouble() < grassCover)
                    Add(Species.Grass, x, y, Rules.grassStartEnergy);
            PlaceRandomly(Species.Rabbit, rabbits, Rules.rabbitStartEnergy);
            PlaceRandomly(Species.Fox, foxes, Rules.foxStartEnergy);
        }

        void PlaceRandomly(Species species, int count, float energy)
        {
            for (int i = 0; i < count; i++)
            {
                // Gives up on a full world instead of looping forever.
                for (int attempt = 0; attempt < 100; attempt++)
                {
                    int x = Random.Next(Width);
                    int y = Random.Next(Height);
                    if (animals[Index(x, y)] != null) continue;
                    Add(species, x, y, energy);
                    break;
                }
            }
        }

        Creature Add(Species species, int x, int y, float energy)
        {
            Creature c = new() { species = species, x = x, y = y, energy = energy };
            Layer(species)[Index(x, y)] = c;
            creatures.Add(c);
            return c;
        }

        Creature[] Layer(Species species) => species == Species.Grass ? plants : animals;

        int Index(int x, int y) => y * Width + x;

        int Wrap(int v, int size) => (v % size + size) % size;

        int NeighbourX(int x, int dir) => Wrap(x + Dir.Dx[dir], Width);
        int NeighbourY(int y, int dir) => Wrap(y + Dir.Dy[dir], Height);

        // ---- Senses (what one creature can see: its own cell and the four next to it) --------

        static bool IsDir(int dir) => dir >= Dir.Here && dir <= Dir.West;

        /// <summary>The grass energy in the cell in direction <paramref name="dir"/> from (x, y): 0 when bare.</summary>
        public float GrassAt(int x, int y, int dir)
        {
            if (!IsDir(dir)) return 0;
            Creature plant = plants[Index(NeighbourX(x, dir), NeighbourY(y, dir))];
            return plant != null ? plant.energy : 0;
        }

        /// <summary>The animal in the cell in direction <paramref name="dir"/> from (x, y), or null.</summary>
        public Creature AnimalAt(int x, int y, int dir)
        {
            if (!IsDir(dir)) return null;
            return animals[Index(NeighbourX(x, dir), NeighbourY(y, dir))];
        }

        public Creature PlantAt(int x, int y) => plants[Index(x, y)];
        public Creature AnimalAt(int x, int y) => animals[Index(x, y)];

        // ---- Ticking ------------------------------------------------------------------------

        /// <summary>
        /// One step of the world. <paramref name="decide"/> is called once per living creature, in the
        /// order they were born; it returns false to stop the tick (for example on a script error):
        /// nothing is applied then.
        /// </summary>
        public bool Step(Func<Creature, Decision?> decide)
        {
            // Phase 1: everyone decides, looking at the same world.
            foreach (Creature c in creatures)
            {
                Decision? d = decide(c);
                if (d == null) return false;
                c.decision = d.Value;
            }

            // Phase 2: apply, in a shuffled order. Babies wait for the next tick.
            order.Clear();
            order.AddRange(creatures);
            for (int i = order.Count - 1; i > 0; i--)
            {
                int j = Random.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
            born.Clear();
            foreach (Creature c in order)
                if (c.alive) Apply(c);

            creatures.RemoveAll(c => !c.alive);
            foreach (Creature baby in born)
                if (baby.alive) creatures.Add(baby);
            Tick++;
            return true;
        }

        void Apply(Creature c)
        {
            Decision d = c.decision;
            int dir = IsDir(d.dir) ? d.dir : Dir.Here;
            int tx = NeighbourX(c.x, dir);
            int ty = NeighbourY(c.y, dir);

            switch (d.action)
            {
                case Act.Move:
                    if (c.species != Species.Grass && animals[Index(tx, ty)] == null) MoveTo(c, tx, ty);
                    break;
                case Act.Eat:
                    Eat(c, tx, ty);
                    break;
                case Act.Reproduce:
                    Creature[] layer = Layer(c.species);
                    if (layer[Index(tx, ty)] == null && c.energy > 0)
                    {
                        c.energy /= 2;
                        Creature baby = new() { species = c.species, x = tx, y = ty, energy = c.energy };
                        layer[Index(tx, ty)] = baby;
                        born.Add(baby);
                    }
                    break;
            }

            c.energy += d.energyChange;
            c.age++;
            if (c.energy <= 0) Kill(c);
        }

        /// <summary>A rabbit eats the grass of the target cell, a fox the rabbit in it. Either steps into the cell.</summary>
        void Eat(Creature c, int tx, int ty)
        {
            Creature there = animals[Index(tx, ty)];
            if (c.species == Species.Rabbit)
            {
                if (there != null && there != c) return;
                Creature plant = plants[Index(tx, ty)];
                if (plant == null) return;
                float bite = Math.Min(Rules.biteSize, plant.energy - Rules.grassRoots);
                if (bite <= 0) return;
                plant.energy -= bite;
                c.energy += bite;
                MoveTo(c, tx, ty);
            }
            else if (c.species == Species.Fox)
            {
                if (there == null || there.species != Species.Rabbit) return;
                Kill(there);
                c.energy += Rules.rabbitMeal;
                MoveTo(c, tx, ty);
            }
        }

        void MoveTo(Creature c, int x, int y)
        {
            Creature[] layer = Layer(c.species);
            layer[Index(c.x, c.y)] = null;
            c.x = x;
            c.y = y;
            layer[Index(x, y)] = c;
        }

        void Kill(Creature c)
        {
            c.alive = false;
            Creature[] layer = Layer(c.species);
            if (layer[Index(c.x, c.y)] == c) layer[Index(c.x, c.y)] = null;
        }

        /// <summary>How many creatures of a species are alive.</summary>
        public int Count(Species species)
        {
            int n = 0;
            foreach (Creature c in creatures)
                if (c.alive && c.species == species) n++;
            return n;
        }
    }
}
