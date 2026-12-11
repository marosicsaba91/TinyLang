using System;
using Tiny.Runtime;

namespace Tiny.Compiler.Tests
{
    /// <summary>The tests' engine-free Vector2: an ordinary registered value type (see <see cref="TestVectors"/>).</summary>
    public readonly struct TinyVector2 : IEquatable<TinyVector2>
    {
        public readonly float x;
        public readonly float y;

        public TinyVector2(float x, float y)
        {
            this.x = x;
            this.y = y;
        }

        public bool Equals(TinyVector2 o) => x == o.x && y == o.y;
        public override bool Equals(object obj) => obj is TinyVector2 o && Equals(o);
        public override int GetHashCode() => x.GetHashCode() * 397 ^ y.GetHashCode();
        public override string ToString() => "(" + ValueText.Float(x) + ", " + ValueText.Float(y) + ")";
    }

    /// <summary>The tests' engine-free Vector3.</summary>
    public readonly struct TinyVector3 : IEquatable<TinyVector3>
    {
        public readonly float x;
        public readonly float y;
        public readonly float z;

        public TinyVector3(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public bool Equals(TinyVector3 o) => x == o.x && y == o.y && z == o.z;
        public override bool Equals(object obj) => obj is TinyVector3 o && Equals(o);
        public override int GetHashCode() => (x.GetHashCode() * 397 ^ y.GetHashCode()) * 397 ^ z.GetHashCode();
        public override string ToString() => "(" + ValueText.Float(x) + ", " + ValueText.Float(y) + ", " + ValueText.Float(z) + ")";
    }

    /// <summary>Registers Vector2 / Vector3 on a bare schema, the way a language registers any value type.</summary>
    static class TestVectors
    {
        public static LanguageSchema AddVectors(LanguageSchema s)
        {
            TinyType f = TinyType.@float;
            TinyType v2 = s.AddValueType("Vector2", typeof(TinyVector2));
            v2.defaultValue = default(TinyVector2);
            s.AddConstructor(v2, f, f).Implement(a => new TinyVector2((float)a[0], (float)a[1]));
            TinyType v3 = s.AddValueType("Vector3", typeof(TinyVector3));
            v3.defaultValue = default(TinyVector3);
            s.AddConstructor(v3, f, f, f).Implement(a => new TinyVector3((float)a[0], (float)a[1], (float)a[2]));
            return s;
        }
    }
}
