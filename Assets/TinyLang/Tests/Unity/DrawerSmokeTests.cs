using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Tiny.Runtime;
using Tiny.Samples;
using UnityEditor;
using UnityEngine;

namespace Tiny.Unity.Tests
{
    /// <summary>
    /// Draws the sample component's TinyLang fields through the real property drawer in a throwaway
    /// window, so layout or drawing exceptions fail the test. (It checks that drawing works, not how it looks.)
    /// </summary>
    public class DrawerSmokeTests
    {
        class Host : EditorWindow
        {
            [System.NonSerialized] public SerializedObject Target;
            public Exception Error;
            public int Draws;

            void OnGUI()
            {
                if (Target == null) return;
                try
                {
                    Target.Update();
                    SerializedProperty it = Target.GetIterator();
                    it.NextVisible(true);
                    while (it.NextVisible(false))
                    {
                        it.isExpanded = true;
                        EditorGUILayout.PropertyField(it, true);
                    }
                    Target.ApplyModifiedProperties();
                    Draws++;
                }
                catch (ExitGUIException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    Error = e;
                }
            }
        }

        static void Draw(Host host)
        {
            MethodInfo repaintNow = typeof(EditorWindow).GetMethod("RepaintImmediately", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (repaintNow != null) repaintNow.Invoke(host, null);
            host.SendEvent(new Event { type = EventType.Layout });
            host.SendEvent(new Event { type = EventType.Repaint });
        }

        [Test]
        public void SampleComponentDrawsWithoutErrors()
        {
            var go = new GameObject("Drawer smoke test");
            var stats = ScriptableObject.CreateInstance<StatsAsset>();
            Host host = null;
            try
            {
                var combat = go.AddComponent<EnemyCombat>();
                combat.damageFormula.uniRefs.Add(new TinyUniRef { name = "stats", value = stats, typeName = "IStats" });
                // An orphan, a compile error and a finished run, so the panel and value column have content.
                combat.isEven.uniRefs.Add(new TinyUniRef { name = "old", value = stats, typeName = "IStats" });
                combat.log.Code = "Log(name, count)\nint x = \"oops\"";

                host = ScriptableObject.CreateInstance<Host>();
                host.Target = new SerializedObject(combat);
                host.Show();
                Draw(host);
                Assert.That(host.Error, Is.Null, host.Error?.ToString());

                // The drawer gave the rows the field's tuple names.
                Assert.That(combat.damageFormula.Inputs.Select(r => r.name), Is.EqualTo(new[] { "hitDir", "isCrit" }));
                Assert.That(combat.damageFormula.Outputs.Single().name, Is.EqualTo("damage"));

                // Run it, then draw again with runtime values in the value column.
                float damage = combat.damageFormula.Run((Vector2.right, true), combat);
                Assert.That(damage, Is.EqualTo(40 * 1.5f * 2.5f - 8));
                Execution paused = combat.sumUp.GetExecution(combat.sumUp.GetCompiled());
                paused.Start();
                paused.Step();
                paused.Step();
                Draw(host);
                Assert.That(host.Error, Is.Null, host.Error?.ToString());
                if (host.Draws == 0) Assert.Inconclusive("The window did not draw in this editor (unfocused?)");
            }
            finally
            {
                if (host != null) host.Close();
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(stats);
            }
        }
    }
}
