namespace Tiny.Samples.RabbitsAndFoxes
{
    /// <summary>The starting behaviour of each species. Every script gets the same rows.</summary>
    public static class DefaultScripts
    {
        const string Rows =
            "[In] float energy = 10\n" +
            "[In] int age = 0\n" +
            "[Out] int action = Stay\n" +
            "[Out] int dir = Here\n";

        public const string Grass =
            Rows +
            "// Grows back, up to 5\n" +
            "[Out] float energyChange = Min(0.3, 5 - energy)\n" +
            "// A full plant now and then seeds a bare cell next to it\n" +
            "if (energy >= 4 & Random() < 0.1)\n" +
            "\tint side = RandomDir()\n" +
            "\tif (Grass(side) == 0)\n" +
            "\t\taction = Reproduce\n" +
            "\t\tdir = side\n";

        public const string Rabbit =
            Rows +
            "[Out] float energyChange = -0.5\n" +
            "// Is a fox next to us?\n" +
            "int fox = 0\n" +
            "for (int d = North; d <= West; d++)\n" +
            "\tif (Fox(d))\n" +
            "\t\tfox = d\n" +
            "if (fox > 0)\n" +
            "\t// Run the other way (North <-> South, East <-> West)\n" +
            "\tint away = (fox + 1) % 4 + 1\n" +
            "\tif (Empty(away))\n" +
            "\t\taction = Move\n" +
            "\t\tdir = away\n" +
            "else if (energy >= 14)\n" +
            "\tint side = RandomDir()\n" +
            "\tif (Empty(side))\n" +
            "\t\taction = Reproduce\n" +
            "\t\tdir = side\n" +
            "else if (Grass(Here) >= 1)\n" +
            "\taction = Eat\n" +
            "else\n" +
            "\t// Hop to the greenest free cell next to us\n" +
            "\tfloat best = 0\n" +
            "\tfor (int d = North; d <= West; d++)\n" +
            "\t\tif (Empty(d) & Grass(d) > best)\n" +
            "\t\t\tbest = Grass(d)\n" +
            "\t\t\tdir = d\n" +
            "\tif (best == 0)\n" +
            "\t\tdir = RandomDir()\n" +
            "\taction = Move\n";

        public const string Fox =
            Rows +
            "[Out] float energyChange = -0.6\n" +
            "// Is a rabbit next to us?\n" +
            "int prey = 0\n" +
            "for (int d = North; d <= West; d++)\n" +
            "\tif (Rabbit(d))\n" +
            "\t\tprey = d\n" +
            "// Hunt only when hungry, and have few cubs: greedy foxes eat every rabbit, then starve\n" +
            "if (prey > 0 & energy < 20)\n" +
            "\taction = Eat\n" +
            "\tdir = prey\n" +
            "else if (energy >= 30 & Random() < 0.2)\n" +
            "\tint side = RandomDir()\n" +
            "\tif (Empty(side))\n" +
            "\t\taction = Reproduce\n" +
            "\t\tdir = side\n" +
            "else\n" +
            "\taction = Move\n" +
            "\tdir = RandomDir()\n";
    }
}
