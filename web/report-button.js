/*
 * LomboShelf: "Report a problem" on a movie's, series', season's or episode's details page.
 *
 * Off unless window.LomboShelfConfig.features.report is true (plugin setting "Report a problem", on only when the admin
 * stored a webhook). A small button opens a dialog: pick what is wrong, add an optional note (300 characters), Send. It
 * POSTs {itemId, reason, note} to /LomboShelf/report with the signed-in person's own token; the server builds the title,
 * cleans the note and posts it to the admin's webhook, which this script never sees. Everything is set as text, never as
 * HTML. Hidden in the TV layout (typing with a remote is no fun). Any error leaves the page as it was.
 */
(function () {
  "use strict";
  if (window.__lomboShelfReport) return;
  window.__lomboShelfReport = true;
  var conf = window.LomboShelfConfig || {};
  if (!(conf.features && conf.features.report)) return;

  var REASONS = [
    ["audio", "Wrong audio language"],
    ["sync", "Audio out of sync"],
    ["subs", "No subtitles, or wrong ones"],
    ["buffering", "Buffering or won't play"],
    ["version", "Wrong version or bad quality"],
    ["other", "Something else"]
  ];
  var KINDS = { Movie: 1, Series: 1, Season: 1, Episode: 1 };
  var shown = "";   // the id the button is shown for
  var asking = "";

  function ui() { return window.__lomboShelfUI; }

  function el(tag, cls, text) {
    var e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text != null) e.textContent = text;
    return e;
  }

  function slot() {
    var u = ui();
    return (u && u.detailsSlot()) || document.querySelector(".itemDetailPage:not(.hide) .detailPagePrimaryContent");
  }

  function toast(text) {
    var t = el("div", "lshelf-toast", text);
    t.setAttribute("role", "status");
    document.body.appendChild(t);
    setTimeout(function () { t.remove(); }, 4500);
  }

  function message(r) {
    if (r.status === 204) return "";
    if (r.status === 429) return "You reported this a moment ago. Try again later.";
    if (r.status === 404) return "This title cannot be reported.";
    return "Could not send the report. Try again in a minute.";
  }

  function openDialog(id, opener) {
    if (document.getElementById("lshelf-report-dialog")) return;
    var wrap = el("div", "lshelf-dialog lshelf-report-dialog");
    wrap.id = "lshelf-report-dialog";
    var box = el("div", "lshelf-dialog-box lshelf-dialog-body");
    box.setAttribute("role", "dialog");
    box.setAttribute("aria-modal", "true");
    box.setAttribute("aria-labelledby", "lshelf-report-title");
    var h = el("h2", "lshelf-dialog-title", "Report a problem");
    h.id = "lshelf-report-title";
    var form = el("form");
    var set = el("fieldset", "lshelf-report-reasons");
    set.appendChild(el("legend", "lshelf-dialog-text", "What is wrong with this title?"));
    var chosen = "";
    REASONS.forEach(function (r) {
      var label = el("label", "lshelf-report-opt");
      var input = document.createElement("input");
      input.type = "radio";
      input.name = "lshelf-report-reason";
      input.value = r[0];
      input.addEventListener("change", function () { chosen = r[0]; send.disabled = false; });
      label.append(input, el("span", "", r[1]));
      set.appendChild(label);
    });
    var noteLabel = el("label", "lshelf-report-note-label", "Anything else? (optional)");
    noteLabel.htmlFor = "lshelf-report-note";
    var note = document.createElement("textarea");
    note.id = "lshelf-report-note";
    note.className = "lshelf-report-note";
    note.maxLength = 300;
    note.rows = 3;
    note.placeholder = "For example: which episode or minute";
    var err = el("p", "lshelf-report-err");
    err.setAttribute("role", "alert");
    err.hidden = true;
    var btns = el("div", "lshelf-dialog-btns");
    var cancel = el("button", "lshelf-btn", "Cancel");
    cancel.type = "button";
    var send = el("button", "lshelf-btn accent", "Send report");
    send.type = "submit";
    send.disabled = true;
    btns.append(cancel, send);
    form.append(set, noteLabel, note, err, btns);
    box.append(h, form);
    wrap.appendChild(box);
    document.body.appendChild(wrap);
    set.querySelector("input").focus();

    var busy = false;
    function close() {
      wrap.remove();
      document.removeEventListener("keydown", onKey, true);
      if (opener && opener.isConnected) opener.focus();
    }
    function onKey(e) {
      if (e.key === "Escape") { e.preventDefault(); if (!busy) close(); return; }
      if (e.key !== "Tab") return;
      var f = [].filter.call(box.querySelectorAll("input,textarea,button"), function (x) { return !x.disabled; });
      var first = f[0], last = f[f.length - 1];
      var a = document.activeElement;
      // Shift+Tab from any reason leaves the radio group backwards, so it counts as the first control.
      if (e.shiftKey && (a === first || (a && a.type === "radio" && box.contains(a)))) { e.preventDefault(); last.focus(); }
      else if (!e.shiftKey && a === last) { e.preventDefault(); first.focus(); }
    }
    document.addEventListener("keydown", onKey, true);
    wrap.addEventListener("mousedown", function (e) { if (e.target === wrap && !busy) close(); });
    cancel.addEventListener("click", function () { if (!busy) close(); });
    form.addEventListener("submit", async function (e) {
      e.preventDefault();
      if (busy || !chosen) return;
      busy = true;
      send.disabled = true;
      send.textContent = "Sending...";
      err.hidden = true;
      var text;
      try {
        text = message(await ui().own("LomboShelf/report", { method: "POST", headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ itemId: id, reason: chosen, note: note.value.slice(0, 300) }) }));
      } catch (x) {
        text = message({ status: 0 });
      }
      busy = false;
      if (!text) { close(); toast("Thanks, the admin has been told."); return; }
      err.textContent = text;
      err.hidden = false;
      send.disabled = false;
      send.textContent = "Send report";
    });
  }

  function render(id) {
    var old = document.getElementById("lshelf-report");
    var at = slot();
    if (old && (old.dataset.id !== id || !at || !at.contains(old))) old.remove();
    if (!at || document.getElementById("lshelf-report")) return;
    var box = el("div", "lshelf-report");
    box.id = "lshelf-report";
    box.dataset.id = id;
    var b = el("button", "lshelf-report-open", "Report a problem");
    b.type = "button";
    b.setAttribute("aria-haspopup", "dialog");
    b.addEventListener("click", function () { openDialog(id, b); });
    box.appendChild(b);
    at.appendChild(box);
  }

  async function mount() {
    try {
      var u = ui();
      if (!u || !u.ready() || u.isTV()) return;
      var id = u.detailsId();
      if (!id) { shown = ""; var old = document.getElementById("lshelf-report"); if (old) old.remove(); return; }
      if (shown === id) { render(id); return; }
      if (asking === id) return;
      asking = id;
      var item = await u.jf("Users/" + u.uid() + "/Items/" + id);
      asking = "";
      if (u.detailsId() !== id) return;
      if (!item || !KINDS[item.Type]) { shown = ""; return; }
      shown = id;
      render(id);
    } catch (e) {
      asking = "";
    }
  }

  document.addEventListener("viewshow", function () { setTimeout(mount, 0); }, true);
  window.addEventListener("hashchange", function () { setTimeout(mount, 50); });
  setTimeout(mount, 0);
})();
