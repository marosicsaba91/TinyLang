using System;
using System.Collections;
using Tiny.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tiny
{
    /// <summary>
    /// The ready-made TinyLang for Unity: every library set (TinyLibrary.AddMathBasics,
    /// TinyLibrary_Unity.AddVectors, AddUnityTime and AddLogging), plus the conversions a Unity language
    /// needs: UnityEngine.Object references (a destroyed one is none) and Unity yield
    /// instructions in coroutines. Derive from it to add your own types and functions (register
    /// UnityEngine.Object types with AddClass or AddObjectType); a derived language that doesn't call
    /// base.Define starts empty and picks its own sets.
    /// </summary>
    public class UniLang : TinyLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            TinyLibrary.AddMathBasics(b);
            TinyLibrary_Unity.AddVectors(b);
            TinyLibrary_Unity.AddUnityTime(b);
            TinyLibrary_Unity.AddLogging(b);
        }

        /// <summary>A destroyed UnityEngine.Object becomes null (none).</summary>
        public override object ToRuntime(object host) => host is Object o && o == null ? null : base.ToRuntime(host);

        /// <summary>A destroyed UnityEngine.Object becomes a real null.</summary>
        public override object ToHost(object runtime, Type target) =>
            runtime is Object o && o == null ? null : base.ToHost(runtime, target);

        /// <summary>Unity yield instructions (WaitForSeconds, AsyncOperation...) in registered coroutines.</summary>
        protected override IEnumerator AdaptCoroutine(IEnumerator routine) => TinyRunner.Adapt(routine);
    }

    public static class UniLangBuilderExtensions
    {
        /// <summary>A UnityEngine.Object type (a component, a ScriptableObject...) as an opaque handle, usable with @Ref.</summary>
        public static TinyLangBuilder AddObjectType<T>(this TinyLangBuilder b) where T : Object => b.AddClass<T>();
    }
}
