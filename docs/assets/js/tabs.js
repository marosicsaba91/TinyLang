// Turns <div class="tabs"> with <div class="tab" data-tab="Name"> children into a tab bar that shows one at a time.
// Without script every tab simply shows, one after the other.
(function () {
	document.querySelectorAll("div.tabs").forEach(function (box) {
		var tabs = Array.prototype.filter.call(box.children, function (c) { return c.classList.contains("tab"); });
		if (tabs.length === 0) return;
		var bar = document.createElement("div");
		bar.className = "tab-bar";
		bar.setAttribute("role", "tablist");
		var buttons = tabs.map(function (tab, i) {
			var b = document.createElement("button");
			b.type = "button";
			b.textContent = tab.dataset.tab;
			b.setAttribute("role", "tab");
			b.addEventListener("click", function () { show(i); });
			bar.appendChild(b);
			return b;
		});
		function show(i) {
			tabs.forEach(function (t, k) { t.hidden = k !== i; });
			buttons.forEach(function (b, k) { b.classList.toggle("on", k === i); b.setAttribute("aria-selected", k === i); });
		}
		box.insertBefore(bar, box.firstChild);
		show(0);
	});
})();
