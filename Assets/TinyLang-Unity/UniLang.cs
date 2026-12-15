using System;
using System.Collections; 

namespace Tiny
{
    public class UniLang : TinyLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            TinyLibrary.AddMathBasics(b);
            TinyLibrary_Unity.AddVectors(b);
            TinyLibrary_Unity.AddIntVectors(b);
            TinyLibrary_Unity.AddUnityTime(b);
            TinyLibrary_Unity.AddLogging(b);
        }

        public override void Log(string text) => UnityEngine.Debug.Log(text);

        public override object ToRuntime(object host) =>
	        host is UnityEngine.Object o && o == null ? null : base.ToRuntime(host);

        public override object ToHost(object runtime, Type target) =>
            runtime is UnityEngine.Object o && o == null ? null : base.ToHost(runtime, target);

        protected override IEnumerator AdaptCoroutine(IEnumerator routine) =>
	        TinyRunner.Adapt(routine);
    }
}
