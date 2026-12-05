namespace Tiny.Samples.RabbitsAndFoxes
{
    /// <summary>
    /// The Rabbits and Foxes language: what one creature needs to decide its next move, and nothing
    /// about the rest of the grid. It doesn't call base.Define, so the list below is the whole language.
    /// <list type="bullet">
    /// <item>Grass(dir), Rabbit(dir), Fox(dir), Empty(dir): the creature's own cell (Here) and the four next to it</item>
    /// <item>Random() (0..1) and RandomDir(), seeded by the simulation</item>
    /// <item>The directions Here, North, East, South, West and the actions Stay, Move, Eat, Reproduce</item>
    /// <item>The math basics: Abs, Sign, Min, Max, Clamp, Clamp01, Round, Sin, Cos, Tan, Pow, Sqrt, Lerp, Remap, PI</item>
    /// </list>
    /// Its own energy and age come in as [In] rows; the decision goes out as [Out] rows.
    /// </summary>
    public class SimLang : UniLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            TinyLibrary.AddMathBasics(b);

            b.AddGlobal("Here", () => Dir.Here);
            b.AddGlobal("North", () => Dir.North);
            b.AddGlobal("East", () => Dir.East);
            b.AddGlobal("South", () => Dir.South);
            b.AddGlobal("West", () => Dir.West);

            b.AddGlobal("Stay", () => Act.Stay);
            b.AddGlobal("Move", () => Act.Move);
            b.AddGlobal("Eat", () => Act.Eat);
            b.AddGlobal("Reproduce", () => Act.Reproduce);

            b.AddFunction("Grass", (int dir) => Senses.Grass(dir));
            b.AddFunction("Rabbit", (int dir) => Senses.Rabbit(dir));
            b.AddFunction("Fox", (int dir) => Senses.Fox(dir));
            b.AddFunction("Empty", (int dir) => Senses.Empty(dir));
            b.AddFunction("Random", () => Senses.Random());
            b.AddFunction("RandomDir", () => Senses.RandomDir());
        }
    }
}
