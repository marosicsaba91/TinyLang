using System;
using Tiny.Runtime;

namespace Tiny.Compiler.Tests
{
    /// <summary>The tests' engine-free Vector2: an ordinary registered value type (see <see cref="TestVectors"/>).</summary>
    public readonly struct TinyVector2 : IEquatable<TinyVector2>
    {
        public readonly float X;
        public readonly float Y;

        public TinyVector2(float x, float y)
        {
            X = x;
            Y = y;
        }

        public bool Equals(TinyVector2 o) => X == o.X && Y == o.Y;
        public override bool Equals(object obj) => obj is TinyVector2 o && Equals(o);
        public override int GetHashCode() => X.GetHashCode() * 397 ^ Y.GetHashCode();
        public override string ToString() => "(" + ValueText.Float(X) + ", " + ValueText.Float(Y) + ")";
    }

    /// <summary>The tests' engine-free Vector3.</summary>
    public readonly struct TinyVector3 : IEquatable<TinyVector3>
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public TinyVector3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public bool Equals(TinyVector3 o) => X == o.X && Y == o.Y && Z == o.Z;
        public override bool Equals(object obj) => obj is TinyVector3 o && Equals(o);
        public override int GetHashCode() => (X.GetHashCode() * 397 ^ Y.GetHashCode()) * 397 ^ Z.GetHashCode();
        public override string ToString() => "(" + ValueText.Float(X) + ", " + ValueText.Float(Y) + ", " + ValueText.Float(Z) + ")";
    }

    /// <summary>Registers Vector2 / Vector3 on a bare schema, the way a language registers any value type.</summary>
    static class TestVectors
    {
        public static LanguageSchema AddVectors(LanguageSchema s)
        {
            TinyType f = TinyType.Float;
            TinyType v2 = s.AddValueType("Vector2", typeof(TinyVector2));
            v2.DefaultValue = default(TinyVector2);
            s.AddConstructor(v2, f, f).Implement(a => new TinyVector2((float)a[0], (float)a[1]));
            TinyType v3 = s.AddValueType("Vector3", typeof(TinyVector3));
            v3.DefaultValue = default(TinyVector3);
            s.AddConstructor(v3, f, f, f).Implement(a => new TinyVector3((float)a[0], (float)a[1], (float)a[2]));
            return s;
        }
    }
}
