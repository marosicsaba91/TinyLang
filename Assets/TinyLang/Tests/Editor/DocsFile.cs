namespace Tiny.Docs
{
	/// <summary>
	/// The docs' C# examples load their scripts as a game might: <c>File.ReadAllText("xpForLevel.tiny")</c>. In this
	/// namespace that call reads the TinyLang block the docs show as that file (<c>&lt;!-- check: method xpForLevel.tiny --&gt;</c>),
	/// so the C# and the TinyLang shown apart on a page are tested together.
	/// </summary>
	public static class File
	{
		public static string ReadAllText(string name) => DocBlocks.Script(name);
	}
}
