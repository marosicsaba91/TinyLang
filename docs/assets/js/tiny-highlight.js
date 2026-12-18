// Syntax highlighting for ```tiny code blocks, in the colors of the Unity editor's
// dark palette (Assets/TinyLang-Unity/CodeHighlight.cs). The editor knows each
// language's types; here they are the types the documentation's languages register.
(function () {
	var KEYWORDS = ["if", "else", "while", "for", "fork", "loop", "stop", "break", "continue",
		"return", "invoke", "wait", "alloc", "reuse", "log"];
	var REFERENCE_TYPES = ["list", "set", "map", "task",
		"Item", "Wallet", "Transform", "Camera", "Renderer", "GameObject",
		"IBool", "IInt", "IFloat", "IString", "INumber", "IEvent", "IVector2", "IVector3", "IColor", "IWeather"];
	var VALUE_TYPES = ["bool", "int", "float", "string", "pair",
		"Vector2", "Vector3", "Vector2Int", "Vector3Int", "Color", "Quaternion",
		"Rarity", "Weather", "Discount"];

	function lex(code) {
		var tokens = [], i = 0, n = code.length, lineStart = true;
		function push(kind, start) {
			tokens.push({ kind: kind, text: code.slice(start, i), lineStart: lineStart });
			if (kind !== "space" && kind !== "comment") lineStart = false;
		}
		while (i < n) {
			var c = code[i], start = i;
			if (c === "\n") { i++; push("space", start); lineStart = true; }
			else if (c === " " || c === "\t" || c === "\r") { while (i < n && /[ \t\r]/.test(code[i])) i++; push("space", start); }
			else if (c === "/" && code[i + 1] === "/") { while (i < n && code[i] !== "\n") i++; push("comment", start); }
			else if (c === "/" && code[i + 1] === "*") {
				var depth = 0;
				while (i < n) {
					if (code[i] === "/" && code[i + 1] === "*") { depth++; i += 2; }
					else if (code[i] === "*" && code[i + 1] === "/") { depth--; i += 2; if (depth === 0) break; }
					else i++;
				}
				push("comment", start);
			}
			else if (c === "\"") {
				i++;
				while (i < n && code[i] !== "\"" && code[i] !== "\n") i += code[i] === "\\" ? 2 : 1;
				if (code[i] === "\"") i++;
				push("string", start);
			}
			else if (/[0-9]/.test(c)) {
				while (i < n && /[0-9]/.test(code[i])) i++;
				if (code[i] === "." && /[0-9]/.test(code[i + 1] || "")) { i++; while (i < n && /[0-9]/.test(code[i])) i++; }
				push("number", start);
			}
			else if (/[A-Za-z_@]/.test(c)) { i++; while (i < n && /[A-Za-z0-9_]/.test(code[i])) i++; push("word", start); }
			else { i++; push("symbol", start); }
		}
		return tokens;
	}

	function colorOf(tokens, t) {
		var tok = tokens[t];
		if (tok.kind !== "word") return tok.kind === "space" || tok.kind === "symbol" ? null : tok.kind;
		var prev = null, next = null, nextSameLine = false, j;
		for (j = t - 1; j >= 0; j--) if (tokens[j].kind !== "space" && tokens[j].kind !== "comment") { prev = tokens[j]; break; }
		for (j = t + 1; j < tokens.length; j++) {
			if (tokens[j].kind === "space" && tokens[j].text === "\n") break;
			if (tokens[j].kind !== "space" && tokens[j].kind !== "comment") { next = tokens[j]; nextSameLine = true; break; }
		}
		var w = tok.text;
		if (KEYWORDS.indexOf(w) >= 0) return "keyword";
		if (w === "true" || w === "false") return "side";
		if (tok.lineStart && next && next.kind === "word") {
			if (w === "link") return "link";
			if (w === "in") return "number";
			if (w === "out") return "string";
		}
		if (w === "prog" || w === "in") return "keyword";
		if (prev && (prev.text === "wait" || prev.text === "until" || prev.text === "change") &&
			(w === "until" || ((w === "seconds" || w === "all" || w === "any" || w === "change") && nextSameLine))) return "keyword";
		if (VALUE_TYPES.indexOf(w) >= 0) return "value-type";
		if (REFERENCE_TYPES.indexOf(w) >= 0) return "type";
		if (next && next.text === "(") return "function";
		return "variable";
	}

	function escape(s) { return s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;"); }

	function highlight(el) {
		var tokens = lex(el.textContent), html = "";
		for (var t = 0; t < tokens.length; t++) {
			var cls = colorOf(tokens, t), text = escape(tokens[t].text);
			html += cls ? "<span class=\"tl-" + cls + "\">" + text + "</span>" : text;
		}
		el.innerHTML = html;
	}

	document.querySelectorAll("code.language-tiny").forEach(highlight);
})();
