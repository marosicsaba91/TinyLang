using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Tiny.Samples.Tests
{
    public class SampleTests
    {
        [Test]
        public void SampleComponentCompiles()
        {
            GameObject go = new("Samples");
            try
            {
                TinySamples samples = go.AddComponent<TinySamples>();
                foreach (FieldInfo fi in typeof(TinySamples).GetFields())
                {
                    if (fi.GetValue(samples) is not TinyScriptField field) continue;
                    field.SyncRows(fi);
                    AssertCompiles(field, fi.Name);
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        static void AssertCompiles(TinyScriptField field, string name)
        {
            bool compiled = field.GetCompiled() != null;
            string problems = field.SignatureError ?? string.Join("\n", field.LastCompileResult?.Diagnostics.Select(d => d.ToString()) ?? new string[0]);
            Assert.That(compiled, Is.True, name + ": " + problems);
        }
    }
}
