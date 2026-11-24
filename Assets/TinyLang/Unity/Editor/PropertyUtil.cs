using System;
using System.Collections;
using System.Reflection;
using UnityEditor;

namespace Tiny.Editor
{
    static class PropertyUtil
    {
        /// <summary>The C# object behind a serialized property (a class-typed field, possibly in arrays or nested classes).</summary>
        public static object GetTargetObject(SerializedProperty property)
        {
            object obj = property.serializedObject.targetObject;
            string path = property.propertyPath.Replace(".Array.data[", "[");
            foreach (string element in path.Split('.'))
            {
                if (obj == null) return null;
                int bracket = element.IndexOf('[');
                if (bracket >= 0)
                {
                    string name = element.Substring(0, bracket);
                    int index = int.Parse(element.Substring(bracket + 1, element.Length - bracket - 2));
                    obj = GetField(obj, name) is IList list && index < list.Count ? list[index] : null;
                }
                else
                {
                    obj = GetField(obj, element);
                }
            }
            return obj;
        }

        static object GetField(object source, string name)
        {
            for (Type t = source.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null) return f.GetValue(source);
            }
            return null;
        }
    }
}
