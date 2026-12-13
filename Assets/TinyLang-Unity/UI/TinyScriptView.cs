using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace Tiny.UI
{
	/// <summary>A read-only view of a <see cref="TinyUnityScript"/> field's code in UI Toolkit: line numbers and the highlighted code, kept up to date.</summary>
	[NoAutoStaticsCleanup]
	public sealed class TinyScriptView : VisualElement
	{
		const string _tab = "\u00A0\u00A0";

		static readonly Regex _segment = new("<color=(#[0-9A-Fa-f]+)>(.*?)</color>", RegexOptions.Singleline);

		readonly TinyUnityScript _script;
		readonly VisualElement _lines;
		readonly int _fontSize;
		string _shownCode;
		FontAsset _fontAsset;

		public TinyScriptView(TinyUnityScript script, Font font = null, int fontSize = 14)
		{
			_script = script;
			_fontSize = fontSize;
			style.flexGrow = 1;
			style.backgroundColor = new Color(0.13f, 0.13f, 0.13f);
			style.fontSize = fontSize;
			// The standard generator (no shaping) and a font asset without the font's features: no ligatures such as != or <=.
			style.unityTextGenerator = TextGeneratorType.Standard;
			if (font != null)
			{
				RegisterCallback<AttachToPanelEvent>(_ =>
				{
					_fontAsset = FontAsset.CreateFontAsset(font);
					_fontAsset.getFontFeatures = false;
					style.unityFontDefinition = FontDefinition.FromSDFFont(_fontAsset);
				});
				RegisterCallback<DetachFromPanelEvent>(_ => Object.Destroy(_fontAsset));
			}

			ScrollView scroll = new(ScrollViewMode.VerticalAndHorizontal);
			scroll.style.flexGrow = 1;
			Add(scroll);
			_lines = new VisualElement();
			scroll.Add(_lines);

			Refresh();
			schedule.Execute(Refresh).Every(250);
		}

		void Refresh()
		{
			string code = _script.Code;
			if (code == _shownCode) return;
			_shownCode = code;
			_lines.Clear();
			List<string> lines = RichLines(CodeHighlight.Highlight(code, _script.Script.Language.Schema, CodePalette.Dark).Replace("\t", _tab));
			for (int i = 0; i < lines.Count; i++)
			{
				VisualElement row = new();
				row.style.flexDirection = FlexDirection.Row;
				Label number = new((i + 1).ToString());
				number.style.width = Mathf.Ceil(lines.Count.ToString().Length * _fontSize * 0.62f) + 6;
				number.style.unityTextAlign = TextAnchor.UpperRight;
				number.style.paddingRight = 6;
				number.style.color = new Color(0.55f, 0.55f, 0.55f);
				row.Add(number);
				row.Add(new Label(lines[i].Length > 0 ? lines[i] : " ") { enableRichText = true });
				foreach (VisualElement label in row.Children())
				{
					label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
					label.style.paddingTop = label.style.paddingBottom = label.style.paddingLeft = 0;
				}
				_lines.Add(row);
			}
		}

		/// <summary>The highlighted code split into lines, each closing and reopening its colors.</summary>
		static List<string> RichLines(string rich)
		{
			List<StringBuilder> lines = new() { new() };
			foreach (Match m in _segment.Matches(rich))
			{
				string[] parts = m.Groups[2].Value.Split('\n');
				for (int i = 0; i < parts.Length; i++)
				{
					if (i > 0) lines.Add(new());
					if (parts[i].Length > 0) lines[^1].Append("<color=").Append(m.Groups[1].Value).Append('>').Append(parts[i]).Append("</color>");
				}
			}
			return lines.ConvertAll(sb => sb.ToString());
		}
	}
}
