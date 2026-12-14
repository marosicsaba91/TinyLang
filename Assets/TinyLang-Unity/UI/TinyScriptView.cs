using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace Tiny.UI
{
	/// <summary>A read-only view of a <see cref="TinyUnityScript"/> field's code in a uGUI scroll view: line numbers and the highlighted code, kept up to date.</summary>
	[RequireComponent(typeof(ScrollRect))]
	public sealed class TinyScriptView : MonoBehaviour
	{
		[SerializeField] Text numbers;
		[SerializeField] Text code;

		TinyUnityScript _script;
		string _shownCode;

		public TinyUnityScript Script
		{
			set
			{
				_script = value;
				_shownCode = null;
				GetComponent<ScrollRect>().content.anchoredPosition = Vector2.zero;
			}
		}

		void Update()
		{
			string source = _script.Code;
			if (source == _shownCode) return;
			_shownCode = source;
			code.text = CodeHighlight.Highlight(source, _script.Script.Language.Schema, CodePalette.Dark).Replace("\t", "  ");
			StringBuilder lines = new("1");
			int line = 1;
			foreach (char c in source)
				if (c == '\n') lines.Append('\n').Append(++line);
			numbers.text = lines.ToString();
		}
	}
}
