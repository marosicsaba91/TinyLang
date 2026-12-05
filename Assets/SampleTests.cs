using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tiny.Samples.Tests
{
    public class SampleTests
    {
        const string TinySamplesScene = "Assets/Samples/Tiny Samples/TinySamples.unity";

        [Test]
        public void TinySamplesCompileWithoutWarnings()
        {
            Scene scene = SceneManager.GetSceneByPath(TinySamplesScene);
            bool opened = !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(TinySamplesScene, OpenSceneMode.Additive);
            try
            {
                int count = 0;
                foreach (GameObject root in scene.GetRootGameObjects())
                foreach (MonoBehaviour component in root.GetComponentsInChildren<MonoBehaviour>())
                foreach (FieldInfo fi in component.GetType().GetFields())
                {
                    if (fi.GetValue(component) is not TinyScriptField field) continue;
                    AssertCompilesClean(field, component.name + "." + fi.Name);
                    count++;
                }
                Assert.That(count, Is.GreaterThan(0));
            }
            finally
            {
                if (opened) EditorSceneManager.CloseScene(scene, true);
            }
        }

        static void AssertCompilesClean(TinyScriptField field, string name)
        {
            bool compiled = field.GetCompiled() != null;
            string[] problems = field.LastCompileResult?.Diagnostics.Select(d => d.ToString()).ToArray() ?? new string[0];
            Assert.That(compiled, Is.True, name + ": " + (field.SignatureError ?? string.Join("\n", problems)));
            Assert.That(problems, Is.Empty, name);
        }
    }
}
