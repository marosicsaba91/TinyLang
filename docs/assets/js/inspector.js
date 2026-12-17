// Draws a TinyLang code block as the Unity Inspector's script field: header, toolbar,
// numbered (word-wrapped) code and the State column of values. Mark a ```tiny block with
// an attribute list on the line after its closing fence:
//   {: .inspector data-title="Damage Taken" data-signature="UniLang · Method" data-values="1=10;2=false"}
// data-values gives "line=value" pairs for the State column. Runs after tiny-highlight.js.
(function () {
	var ICONS = {
		play: '<path d="M4 2.5v11l9-5.5z"/>',
		step: '<path d="M3 2.5v11l7.5-5.5z"/><rect x="11" y="2.5" width="2.2" height="11"/>',
		stop: '<rect x="3.5" y="3.5" width="9" height="9"/>',
		reset: '<path d="M8 2.5a5.5 5.5 0 1 1-5.2 3.7" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M1.2 2.6l4.6.4-2.4 3.9z"/>',
		wrap: '<path d="M13 3v5H5" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M6.5 4.8L2.8 8l3.7 3.2z"/>',
		fit: '<path d="M8 1.5l3 3.3H5zM8 14.5l-3-3.3h6z"/><rect x="7.2" y="4" width="1.6" height="8"/>',
		save: '<path d="M2.5 2.5h9l2 2v9h-11z" fill="none" stroke="currentColor" stroke-width="1.4"/><rect x="5" y="2.5" width="5" height="3.5"/><rect x="4.5" y="9" width="7" height="4.5"/>',
		search: '<circle cx="6.5" cy="6.5" r="4" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M9.5 9.5l4.5 4.5" stroke="currentColor" stroke-width="2"/>',
		gear: '<circle cx="8" cy="8" r="2.2" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M8 1.5v2.3M8 12.2v2.3M1.5 8h2.3M12.2 8h2.3M3.4 3.4l1.6 1.6M11 11l1.6 1.6M3.4 12.6L5 11M11 5l1.6-1.6" stroke="currentColor" stroke-width="2"/>'
	};
	function icon(name) { return '<svg viewBox="0 0 16 16" fill="currentColor" aria-hidden="true">' + ICONS[name] + "</svg>"; }
	function button(name, title, on) { return '<span class="ins-btn' + (on ? " on" : "") + '" title="' + title + '">' + icon(name) + "</span>"; }
	function escape(s) { return s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;"); }

	function build(marked) {
		var code = marked.matches("code") ? marked : marked.querySelector("code");
		if (!code) return;
		var block = code.closest("div.highlighter-rouge") || code.closest("pre");
		if (marked !== code && marked.contains(block)) block = marked;
		var data = marked.dataset, values = {};
		(data.values || "").split(";").forEach(function (pair) {
			var at = pair.indexOf("=");
			if (at > 0) values[pair.slice(0, at).trim()] = pair.slice(at + 1).trim();
		});

		var lines = code.innerHTML.replace(/\n$/, "").split("\n"), rows = "";
		for (var i = 0; i < lines.length; i++) {
			var n = String(i + 1), v = values[n];
			rows += '<div class="ins-row"><span class="ins-num">' + n + '</span><span class="ins-code">' + (lines[i].replace(/\t/g, "    ") || " ") +
				'</span><span class="ins-value">' + (v !== undefined ? '<span class="ins-field">' + escape(v) + "</span>" : "") + "</span></div>";
		}

		var frame = document.createElement("div");
		frame.className = "inspector-frame";
		frame.innerHTML =
			'<div class="ins-head"><span class="ins-fold">&#9662;</span><span class="ins-title">' + escape(data.title || "Script") +
			'</span><span class="ins-sig">' + escape(data.signature || "") + "</span></div>" +
			'<div class="ins-bar"><span class="ins-tabs"><span>Code</span><span>State</span><span class="on">Both</span></span>' +
			'<span class="ins-group">' + button("play", "Play") + button("step", "Step") + button("stop", "Stop") + button("reset", "Reset") + "</span>" +
			'<span class="ins-group ins-right">' + button("wrap", "Word wrap", true) + button("fit", "Fit height") + button("save", "Save") +
			button("search", "Find") + "</span>" + button("gear", "Preferences") + "</div>" +
			'<div class="ins-body">' + rows + "</div>";
		block.parentNode.replaceChild(frame, block);
	}

	document.querySelectorAll(".inspector").forEach(build);
})();
