// Owner pages with a background job: the search index rebuild (crawler, gift redeem) and the data wipe (start from zero), plus
// the "All" box of the start-from-zero form. The content may be swapped in later, so each part binds once per element.

// Search index rebuild (crawler page): while it runs in the background, show its progress every few seconds and
// reload once it has ended, so the page shows the result and the button again.
function initRebuild(root) {
    var rebuild = root.querySelector('[data-rebuild-status="running"][data-rebuild-url]');
    if (rebuild && rebuild.dataset.ksBound !== "1") {
        rebuild.dataset.ksBound = "1";
        var numbers = new Intl.NumberFormat("en-US");
        var template = rebuild.getAttribute("data-rebuild-template") || "";
        var poll = function () {
            if (!rebuild.isConnected) {
                return; // swapped out: the new element has its own poller
            }
            fetch(rebuild.getAttribute("data-rebuild-url"), { headers: { "Accept": "application/json" }, credentials: "same-origin" })
                .then(function (res) { return res.ok ? res.json() : null; })
                .then(function (s) {
                    if (!s) {
                        return;
                    }
                    if (s.state !== "running") {
                        window.location.reload();
                        return;
                    }
                    var progress = rebuild.querySelector("[data-rebuild-progress]");
                    if (progress && s.total !== null && s.total !== undefined) {
                        progress.textContent = template
                            .replace("{0}", numbers.format(s.processed))
                            .replace("{1}", numbers.format(s.total));
                    }
                    var rate = rebuild.querySelector("[data-rebuild-rate]");
                    if (rate && s.ratePerMinute) {
                        rate.textContent = "· " + (rebuild.getAttribute("data-rebuild-rate-template") || "{0}")
                            .replace("{0}", numbers.format(Math.round(s.ratePerMinute)));
                        rate.hidden = false;
                    }
                    var etaWrap = rebuild.querySelector("[data-rebuild-eta-wrap]");
                    var etaTime = rebuild.querySelector("[data-rebuild-eta]");
                    if (etaWrap && etaTime && s.etaUtc) {
                        var eta = new Date(s.etaUtc);
                        etaTime.setAttribute("datetime", eta.toISOString());
                        etaTime.textContent = eta.toLocaleString();
                        etaWrap.hidden = false;
                    }
                    setTimeout(poll, 3000);
                })
                .catch(function () { setTimeout(poll, 10000); });
        };
        setTimeout(poll, 3000);
}
}

// Start from zero (owner): "All" ticks and unticks the four group boxes, and a group box untick clears "All".
function initReset(root) {
    var resetForm = root.querySelector("[data-reset-form]");
    if (resetForm && resetForm.dataset.ksBound !== "1") {
        resetForm.dataset.ksBound = "1";
        var allBox = resetForm.querySelector("[data-reset-all]");
        var groupBoxes = resetForm.querySelectorAll("[data-reset-group-box]");
        if (allBox) {
            allBox.addEventListener("change", function () {
                groupBoxes.forEach(function (b) { b.checked = allBox.checked; });
            });
            groupBoxes.forEach(function (b) {
                b.addEventListener("change", function () {
                    allBox.checked = Array.prototype.every.call(groupBoxes, function (x) { return x.checked; });
                });
            });
        }
}

// The data wipe (start from zero page): while it runs, show its progress every two seconds and reload when it ends.
var wipe = root.querySelector('[data-reset-status="running"][data-reset-url]');
if (wipe && wipe.dataset.ksBound !== "1") {
    wipe.dataset.ksBound = "1";
    var wipeTemplate = wipe.getAttribute("data-reset-template") || "";
    var wipePoll = function () {
        if (!wipe.isConnected) {
            return;
        }
        fetch(wipe.getAttribute("data-reset-url"), { headers: { "Accept": "application/json" }, credentials: "same-origin" })
            .then(function (res) { return res.ok ? res.json() : null; })
            .then(function (s) {
                if (!s) {
                    return;
                }
                if (s.state !== "running") {
                    window.location.reload();
                    return;
                }
                var progress = wipe.querySelector("[data-reset-progress]");
                if (progress) {
                    progress.textContent = wipeTemplate
                        .replace("{0}", String(s.tablesDone))
                        .replace("{1}", String(s.tablesTotal));
                }
                setTimeout(wipePoll, 2000);
            })
            .catch(function () { setTimeout(wipePoll, 10000); });
    };
    setTimeout(wipePoll, 2000);
}
}

function initOwnerPage(root) {
    initRebuild(root);
    initReset(root);
}
initOwnerPage(document);
document.addEventListener("ks:swapped", function (e) { initOwnerPage(e.detail); });
