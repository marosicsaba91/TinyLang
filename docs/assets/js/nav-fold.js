// Makes the sidebar items with sub-pages foldable. The sidebar is a flat list whose items carry a level class
// (level-1 ... level-4, from _data/navigation.yml); an item's children are the items after it with a deeper level.
// The branch of the current page starts open, the others closed; a click toggles, and the choice is remembered.
(function () {
  var items = Array.prototype.slice.call(document.querySelectorAll('.site-nav li'));
  if (!items.length) return;
  var level = function (li) { var m = li.className.match(/level-(\d)/); return m ? +m[1] : 1; };
  var key = function (li) { return 'tl-fold:' + li.querySelector('a').getAttribute('href'); };
  var children = function (i) {
    var out = [];
    for (var j = i + 1; j < items.length && level(items[j]) > level(items[i]); j++) out.push(j);
    return out;
  };
  var current = items.findIndex(function (li) { return li.classList.contains('current'); });
  var open = items.map(function (li, i) {
    var saved = localStorage.getItem(key(li));
    if (saved !== null) return saved === '1';
    return current >= 0 && (i === current || children(i).indexOf(current) >= 0);
  });
  function render() {
    items.forEach(function (li) { li.classList.remove('folded-away'); });
    items.forEach(function (li, i) {
      var btn = li.querySelector('.fold');
      if (!btn) return;
      btn.textContent = open[i] ? '▾' : '▸';
      btn.setAttribute('aria-expanded', open[i]);
      if (!open[i]) children(i).forEach(function (j) { items[j].classList.add('folded-away'); });
    });
  }
  items.forEach(function (li, i) {
    if (!children(i).length) return;
    var btn = document.createElement('button');
    btn.className = 'fold';
    btn.type = 'button';
    btn.title = 'Show or hide the sub-pages';
    btn.addEventListener('click', function () {
      open[i] = !open[i];
      localStorage.setItem(key(li), open[i] ? '1' : '0');
      render();
    });
    li.insertBefore(btn, li.firstChild);
  });
  render();
})();
