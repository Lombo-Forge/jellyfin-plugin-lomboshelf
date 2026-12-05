"""Headless Chromium logs in and checks the Home page. Run by run.sh inside the Playwright image."""

import json
import sys

from playwright.sync_api import sync_playwright

base = sys.argv[1]
out = sys.argv[2]
bad = False
with sync_playwright() as p:
    browser = p.chromium.launch()
    for name, size in (
        ("desktop", {"width": 1280, "height": 800}),
        ("phone", {"width": 390, "height": 800}),
    ):
        page = browser.new_context(viewport=size).new_page()
        page.goto(base + "/web/index.html", wait_until="networkidle", timeout=60000)
        page.wait_for_selector("#txtManualName", timeout=30000)
        page.fill("#txtManualName", "admin")
        page.fill("#txtManualPassword", "lf-test-pass")
        page.click("button[type=submit]")
        for _ in range(
            30
        ):  # the rows are built after several requests: wait for them, up to 30 s
            page.wait_for_timeout(1000)
            rows = page.evaluate(
                "[...document.querySelectorAll('.lshelf-row h2, .lshelf-row .lshelf-title')].map(e => e.textContent.trim())"
            )
            if rows == ["New this week", "Leaving soon"]:
                break
        accent = page.evaluate(
            "getComputedStyle(document.documentElement).getPropertyValue('--lshelf-accent')"
        ).strip()
        ok = rows == ["New this week", "Leaving soon"] and accent == "#e50914"
        print(
            ("[ ok ] " if ok else "[FAIL] ")
            + f"{name}: rows {rows}, accent {accent or 'none'}"
        )
        bad = bad or not ok
        page.screenshot(path=f"{out}/home-{name}.png")

        # Report a problem, with the keyboard only: open, pick "Audio out of sync", type a note, send.
        title = "Space Test" if name == "desktop" else "Ocean Test"
        mid = page.evaluate(
            "async (n) => (await ApiClient.getItems(ApiClient.getCurrentUserId(), {IncludeItemTypes: 'Movie', Recursive: true}))"
            ".Items.find((i) => i.Name.startsWith(n)).Id",
            title,
        )
        page.goto(base + "/web/index.html#/details?id=" + mid)
        opener = page.wait_for_selector(
            ".itemDetailPage:not(.hide) #lshelf-report button", timeout=30000
        )
        page.screenshot(path=f"{out}/report-page-{name}.png")
        opener.focus()
        page.keyboard.press("Enter")
        page.wait_for_selector("#lshelf-report-dialog [role=dialog]")
        page.keyboard.press(
            "ArrowDown"
        )  # the second reason, as a keyboard user picks it
        page.keyboard.press("Tab")
        page.keyboard.type(f"Browser test {name} @everyone, minute 12")
        box = page.eval_on_selector(
            "#lshelf-report-dialog [role=dialog]",
            "e => { const r = e.getBoundingClientRect(); return [r.left, r.right, r.top, r.bottom]; }",
        )
        fits = (
            box[0] >= 0
            and box[1] <= size["width"]
            and box[2] >= 0
            and box[3] <= size["height"]
        )
        page.screenshot(path=f"{out}/report-dialog-{name}.png")
        page.keyboard.press("Tab")  # Cancel
        page.keyboard.press("Tab")  # Send report
        page.keyboard.press("Enter")
        toast = page.wait_for_selector(".lshelf-toast", timeout=15000).text_content()
        page.screenshot(path=f"{out}/report-sent-{name}.png")
        with open("/stub/seen.jsonl") as f:
            hooks = [json.loads(x) for x in f if x.strip()]
        hooks = [h for h in hooks if h["service"] == "webhook"]
        text = hooks[-1]["body"]["content"] if hooks else ""
        got = (
            text.startswith("**Problem reported:** " + title)
            and ": Audio out of sync. From admin.\n> Browser test "
            + name
            + " @\u200beveryone, minute 12"
            in text
        )
        ok = fits and toast == "Thanks, the admin has been told." and got
        print(
            ("[ ok ] " if ok else "[FAIL] ")
            + f"{name}: report dialog fits {fits}, toast {toast!r}, webhook got {text!r}"
        )
        bad = bad or not ok
    browser.close()
sys.exit(1 if bad else 0)
