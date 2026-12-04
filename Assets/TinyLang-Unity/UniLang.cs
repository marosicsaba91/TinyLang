using System;
using System.Collections;
using Tiny.Compiler;
using Tiny.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tiny
{
    /// <summary>
    /// The standard TinyLang for Unity: <see cref="TinyLang"/> plus Vector2 / Vector3 (X, Y, Z,
    /// + - * float and unary minus), Log to the Unity console, the global time, UnityEngine.Object
    /// references and Unity yield instructions in coroutines. Derive from it to add your own types and
    /// functions (register UnityEngine.Object types with AddClass or AddObjectType).
    /// </summary>
    public class UniLang : TinyLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            base.Define(b);
            b.UseVectors<Vector2, Vector3>();

            b.AddFunction("X", (Vector2 v) => v.x);
            b.AddFunction("Y", (Vector2 v) => v.y);
            b.AddOperator(BinaryOperator.Add, (Vector2 x, Vector2 y) => x + y);
            b.AddOperator(BinaryOperator.Subtract, (Vector2 x, Vector2 y) => x - y);
            b.AddOperator(BinaryOperator.Multiply, (Vector2 v, float f) => v * f);
            b.AddOperator(UnaryOperator.Negate, (Vector2 v) => -v);

            b.AddFunction("X", (Vector3 v) => v.x);
            b.AddFunction("Y", (Vector3 v) => v.y);
            b.AddFunction("Z", (Vector3 v) => v.z);
            b.AddOperator(BinaryOperator.Add, (Vector3 x, Vector3 y) => x + y);
            b.AddOperator(BinaryOperator.Subtract, (Vector3 x, Vector3 y) => x - y);
            b.AddOperator(BinaryOperator.Multiply, (Vector3 v, float f) => v * f);
            b.AddOperator(UnaryOperator.Negate, (Vector3 v) => -v);

            b.AddGlobal("time", () => Time.time);
        }

        /// <summary>The scripts' Log goes to the Unity console.</summary>
        protected override void Log(string text) => Debug.Log(text);

        /// <summary>Unity vectors become TinyVector2 / 3; a destroyed UnityEngine.Object becomes null (none).</summary>
        public override object ToRuntime(object host)
        {
            switch (host)
            {
                case Vector2 v: return new TinyVector2(v.x, v.y);
                case Vector3 v: return new TinyVector3(v.x, v.y, v.z);
                case Object o when o == null: return null;
                default: return base.ToRuntime(host);
            }
        }

        /// <summary>TinyVector2 / 3 become Unity vectors; a destroyed UnityEngine.Object becomes a real null.</summary>
        public override object ToHost(object runtime, Type target)
        {
            switch (runtime)
            {
                case TinyVector2 v: return new Vector2(v.X, v.Y);
                case TinyVector3 v: return new Vector3(v.X, v.Y, v.Z);
                case Object o when o == null: return null;
                default: return base.ToHost(runtime, target);
            }
        }

        /// <summary>Unity yield instructions (WaitForSeconds, AsyncOperation...) in registered coroutines.</summary>
        protected override IEnumerator AdaptCoroutine(IEnumerator routine) => TinyRunner.Adapt(routine);
    }

    public static class UniLangBuilderExtensions
    {
        /// <summary>A UnityEngine.Object type (a component, a ScriptableObject...) as an opaque handle, usable with @Ref.</summary>
        public static TinyLangBuilder AddObjectType<T>(this TinyLangBuilder b) where T : Object => b.AddClass<T>();
    }
}
