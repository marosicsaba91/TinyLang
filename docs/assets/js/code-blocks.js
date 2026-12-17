// Puts every code block in a frame whose header names its language (C# or TinyLang);
// the frame's colors come from .code-block.<language> in assets/css/style.scss.
(function () {
	// A block shown as a file names it in its check comment: <!-- check: method xpForLevel.tiny -->
	function fileName(block) {
		var n = block.previousSibling;
		while (n && n.nodeType === 3 && !n.textContent.trim()) n = n.previousSibling;
		var m = n && n.nodeType === 8 && /(\S+\.tiny)/.exec(n.textContent);
		return m ? " \u00b7 " + m[1] : "";
	}
	function frame(block, lang, label) {
		var box = document.createElement("div");
		box.className = "code-block " + lang;
		var head = document.createElement("div");
		head.className = "code-lang";
		head.textContent = label;
		block.parentNode.insertBefore(box, block);
		box.appendChild(head);
		box.appendChild(block);
	}
	document.querySelectorAll("div.language-csharp").forEach(function (d) { frame(d, "csharp", "C#"); });
	document.querySelectorAll("code.language-tiny").forEach(function (c) { frame(c.parentNode, "tiny", "TinyLang" + fileName(c.parentNode)); });
})();
