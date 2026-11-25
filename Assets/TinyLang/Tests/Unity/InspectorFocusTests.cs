using System;
using System.Reflection;
using NUnit.Framework;
using Tiny.Editor;
using Tiny.Runtime;
using Tiny.Samples;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tiny.Unity.Tests
{
    /// <summary>
    /// The code box keeps the keyboard focus while its code becomes broken and valid again (with a
    /// paused run, whose value cells turn into editable fields). Drawn in a throwaway window.
    /// </summary>
    public class InspectorFocusTests
    {
        class Host : EditorWindow
        {
            [System.NonSerialized] public SerializedObject Target;
            public Exception Error;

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
            for (int i = 0; i < 3; i++)
            {
                repaintNow?.Invoke(host, null);
                host.SendEvent(new Event { type = EventType.Layout });
                host.SendEvent(new Event { type = EventType.Repaint });
            }
        }

        [Test]
        public void AnErrorWhileTypingKeepsTheFocus()
        {
            var go = new GameObject("Focus test");
            var stats = ScriptableObject.CreateInstance<StatsAsset>();
            Host host = null;
            try
            {
                var combat = go.AddComponent<EnemyCombat>();
                combat.damageFormula.uniRefs.Add(new TinyUniRef { name = "stats", value = stats, typeName = "IStats" });
                host = ScriptableObject.CreateInstance<Host>();
                host.Target = new SerializedObject(combat);
                host.Show();
                Draw(host);

                // A paused Inspector run: the row and value cells are editable fields now.
                CompiledScript script = combat.damageFormula.GetRunnable();
                Execution run = combat.damageFormula.GetExecution(script);
                run.Start(combat.damageFormula.EditorInputs(script));
                run.Step();

                string name = "TinyCode_" + combat.GetEntityId() + "_damageFormula";
                TinyScriptFieldDrawer.FocusRequest = name;
                Draw(host);
                if (TinyScriptFieldDrawer.LastRepaintFocus != name)
                    Assert.Inconclusive("The window didn't draw the code box focused: " + TinyScriptFieldDrawer.LastRepaintFocus);

                string good = combat.damageFormula.Code;
                combat.damageFormula.Code = good + "\ndamage = ";   // broken, as in the middle of typing
                host.Target.Update();
                Draw(host);
                Assert.That(host.Error, Is.Null, host.Error?.ToString());
                Assert.That(TinyScriptFieldDrawer.LastRepaintFocus, Is.EqualTo(name), "the error took the focus away");
                Assert.That(run.Status, Is.EqualTo(ExecutionStatus.Running), "the last good version keeps the run");

                combat.damageFormula.Code = good + "\ndamage = 1";
                host.Target.Update();
                Draw(host);
                Assert.That(TinyScriptFieldDrawer.LastRepaintFocus, Is.EqualTo(name), "fixing the error took the focus away");
                Assert.That(combat.damageFormula.LastRun.Program, Is.SameAs(combat.damageFormula.GetCompiled()), "the run follows the fixed code");
            }
            finally
            {
                if (host != null) host.Close();
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(stats);
            }
        }
    }
}
