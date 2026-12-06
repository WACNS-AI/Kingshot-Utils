// Q1 mockups: the only script. Three small jobs, all optional (every page reads fine without it).
// 1. Inside a phone frame (an iframe of the same page), hide the mockup chrome so the frame shows the page as a phone would.
// 2. The theme picker in the mockup bar switches data-theme on <html> (the real themes of 02-themes.css).
// 3. Mock tabs: a link with data-mock-tab="id" shows the panel with that id and hides its siblings in the same group.
(function () {
  var root = document.documentElement;
  var framed = false;
  try { framed = window.self !== window.top; } catch (e) { framed = true; }
  if (framed) root.classList.add("mock-framed");

  var picker = document.querySelector("[data-mock-theme]");
  var saved = null;
  try { saved = window.localStorage.getItem("mock.theme"); } catch (e) { /* file:// may refuse storage */ }
  if (saved) root.setAttribute("data-theme", saved);
  if (picker) {
    picker.value = root.getAttribute("data-theme");
    picker.addEventListener("change", function () {
      root.setAttribute("data-theme", picker.value);
      try { window.localStorage.setItem("mock.theme", picker.value); } catch (e) { /* ignore */ }
      document.querySelectorAll(".mock-phone iframe").forEach(function (f) {
        try { f.contentDocument.documentElement.setAttribute("data-theme", picker.value); } catch (e) { /* cross-origin on file:// */ }
      });
    });
  }

  document.addEventListener("click", function (ev) {
    var link = ev.target.closest("[data-mock-tab]");
    if (!link) return;
    var panel = document.getElementById(link.getAttribute("data-mock-tab"));
    if (!panel) return;
    ev.preventDefault();
    var group = link.closest("[data-mock-tabs]");
    group.querySelectorAll("[data-mock-tab]").forEach(function (l) {
      var on = l === link;
      l.classList.toggle("is-active", on);
      if (on) l.setAttribute("aria-current", "page"); else l.removeAttribute("aria-current");
      var p = document.getElementById(l.getAttribute("data-mock-tab"));
      if (p) p.hidden = !on;
    });
  });
})();
