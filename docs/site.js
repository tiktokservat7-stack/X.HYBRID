// X.HYBRID — petite amélioration progressive du site.
// Les boutons et les textes fonctionnent sans JavaScript ; si l'API GitHub
// répond, on affiche la vraie dernière version, les tailles et les liens exacts
// des fichiers de la dernière release.
(function () {
  var REPO = "tiktokservat7-stack/X.HYBRID";
  var api = "https://api.github.com/repos/" + REPO + "/releases/latest";

  function mo(bytes) {
    return "~" + (bytes / 1048576).toFixed(1).replace(".", ",") + " Mo";
  }

  function setAll(selector, fn) {
    var nodes = document.querySelectorAll(selector);
    for (var i = 0; i < nodes.length; i++) fn(nodes[i]);
  }

  if (!window.fetch) return;

  fetch(api, { headers: { Accept: "application/vnd.github+json" } })
    .then(function (r) { if (!r.ok) throw new Error("http " + r.status); return r.json(); })
    .then(function (rel) {
      if (!rel || !rel.tag_name) return;

      var version = String(rel.tag_name).replace(/^v/i, "V");
      setAll("[data-version]", function (el) { el.textContent = version; });

      var assets = Array.isArray(rel.assets) ? rel.assets : [];
      var exe = null, apk = null;
      for (var i = 0; i < assets.length; i++) {
        var a = assets[i];
        var n = String(a.name || "").toLowerCase();
        if (!exe && /\.exe$/.test(n) && n.indexOf("x.hybrid") >= 0) exe = a;
        if (!apk && /\.apk$/.test(n)) apk = a;
      }

      function wire(sel, asset, key) {
        if (!asset || !asset.browser_download_url) return;
        setAll(sel, function (el) { el.href = asset.browser_download_url; });
        if (asset.size) setAll('[data-size="' + key + '"]', function (el) { el.textContent = mo(asset.size); });
      }

      wire(".js-dl-pc", exe, "exe");
      wire(".js-dl-android", apk, "apk");
    })
    .catch(function () { /* hors ligne ou API bloquée : les liens statiques restent valables */ });
})();
