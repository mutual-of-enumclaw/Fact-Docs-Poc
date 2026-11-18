"""Convert the in-use WIP / interactive forms (wip-forms-in-use.csv) into designer templates, and score each one.

    python tools/convert_wip_forms.py --emit <FapPdfTools.Demo.exe> --designer http://localhost:5299
        [--work DIR] [--only CODE ...] [--limit N] [--force] [--skip-import] [--skip-verify]

Per form edition, its FORM.DAT images in order:
  1. emit-html every image (fact-pdf-tools), combined into one multi-page HTML (each @font-face once).
  2. The designer imports it (Import Legacy Form, in a headless browser) and saves draft "{code}-{edition}" with its title,
     form code and edition: fields typed in on the WIP form become inputs, DocProd's hard-coded values the form's own text,
     and the fields DocProd fills from the policy are left to map to the model. An existing template is left alone
     unless --force (which adds a draft).
  3. Verify: the saved template, rendered blank by the designer, against Documaker's own render of the same images
     (FAP2PDF; the fact-pdf-tools parity metric: ink IoU, unmatched ink, page shift), and against the emit-html render
     (what the import changed).
Heavy files go to --work (default %TEMP%/wipbatch); the report to output/wip-forms/conversion.csv and conversion.md.
Requires playwright, pymupdf and numpy; Chrome is used as installed (no browser download).
"""
from __future__ import annotations

import argparse
import csv
import json
import os
import re
import shutil
import subprocess
import sys
import time
import urllib.request
from collections import OrderedDict

import fitz
import numpy as np

POC = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(POC, "fact-pdf-tools", "tools"))
import parity  # noqa: E402  (raster / pad_to / dilate / best_shift)

MSTRRES = r"C:\src\FaCT-DocProd-Development\mstrres"
FORMS = os.path.join(MSTRRES, "MOEC0", "FORMS")
FORM_DAT = os.path.join(MSTRRES, "MOEC0", "DEFLIB", "FORM.DAT")
FXR = os.path.join(MSTRRES, "MOEC0", "DEFLIB", "REL103.FXR")
FSISYS = os.path.join(MSTRRES, "MOEC0", "FSISYS.INI")
TTF_DIR = os.path.join(MSTRRES, "Fmres", "deflib")
FAP2PDF = r"C:\src\FaCT-DocProd-Development\Dll\FAP2PDF.EXE"
CHROME = next((p for p in [r"C:\Program Files\Google\Chrome\Application\chrome.exe",
                           r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"] if os.path.exists(p)), None)
IN_USE = os.path.join(POC, "wip-forms-in-use.csv")
REPORT_DIR = os.path.join(POC, "output", "wip-forms")


def norm(s):
    return re.sub(r"[^0-9A-Z]", "", (s or "").upper())


def form_dat_images():
    """(code, edition) -> images in FORM.DAT order (first line's order; other lines of business add theirs)."""
    order = {}
    with open(FORM_DAT, encoding="latin-1") as fh:
        for line in fh:
            p = line.rstrip("\r\n").split(";")
            if len(p) < 8 or not p[3].split():
                continue
            parts = p[3].split()
            key = (norm(parts[0]), parts[1] if len(parts) > 1 else "")
            images = order.setdefault(key, [])
            for i in p[7].split("/"):
                name = i.split("|")[0].strip().upper()
                if name and name not in images:
                    images.append(name)
    return order


def spaced_code(code):
    """CA0238 -> CA 02 38 (ISO style); other codes as they are."""
    m = re.match(r"^([A-Z]{2})(\d{2})(\d{2})([A-Z]?)$", code)
    return f"{m.group(1)} {m.group(2)} {m.group(3)}{m.group(4)}" if m else code


def editions(only, limit):
    order = form_dat_images()
    rows = []
    with open(IN_USE, encoding="utf-8") as fh:
        for r in csv.DictReader(fh):
            if only and r["FormCode"] not in only and not any(o in r["ListCode"].split() for o in only):
                continue
            faps = r["FAPs"].split()
            images = [i for i in order.get((r["FormCode"], r["Edition"]), []) if i in faps] or faps
            images = [i for i in images if os.path.exists(os.path.join(FORMS, i + ".FAP"))]
            rows.append({**r, "Images": images, "Name": f"{r['FormCode']}-{r['Edition']}"})
    return rows[:limit] if limit else rows


# ---- 1. emit-html, combined per edition -------------------------------------------------------------------------------

def emit(exe, image, work):
    out = os.path.join(work, "html", image + ".html")
    if not os.path.exists(out):
        os.makedirs(os.path.dirname(out), exist_ok=True)
        r = subprocess.run([exe, "emit-html", image, out], capture_output=True, text=True, timeout=600)
        if r.returncode or not os.path.exists(out):
            raise RuntimeError(f"emit-html {image}: {(r.stderr or r.stdout)[-300:]}")
    return out


FACE = re.compile(r"@font-face\{font-family:'([^']+)';font-weight:(\w+);font-style:(\w+);src:[^}]*\}")


def combine(paths, out):
    """One HTML with every page of the images in order; each @font-face once; the page rules of the first image."""
    faces, rules, sections, sizes = OrderedDict(), None, [], []
    for path in paths:
        text = open(path, encoding="utf-8").read()
        style = re.search(r"<style>\n?(.*?)</style>", text, re.S).group(1)
        for m in FACE.finditer(style):
            faces.setdefault(m.group(1, 2, 3), m.group(0))
        if rules is None:
            rules = FACE.sub("", style)
        size = re.search(r"@page\{size:([\d.]+)pt ([\d.]+)pt", style)
        sizes.append((float(size.group(1)), float(size.group(2))) if size else (612.0, 792.0))
        sections += re.findall(r'<section class="form-page".*?</section>', text, re.S)
    with open(out, "w", encoding="utf-8") as fh:
        fh.write("<!doctype html>\n<html><head><meta charset=\"utf-8\">\n<style>\n" + "\n".join(faces.values()) + "\n"
                 + (rules or "") + "</style></head><body>\n" + "\n".join(sections) + "\n</body></html>\n")
    return sizes, len(sections)


# ---- 2. import and save with the designer -----------------------------------------------------------------------------

def get_json(url):
    with urllib.request.urlopen(url, timeout=120) as r:
        return json.loads(r.read())


def post_pdf(url, body):
    req = urllib.request.Request(url, data=json.dumps(body).encode(), headers={"Content-Type": "application/json"}, method="POST")
    with urllib.request.urlopen(req, timeout=600) as r:
        return r.read()


WAIT_STATUS = """([prefix, other]) => { const s = document.getElementById('status');
    return s.textContent.startsWith(prefix) || s.textContent.startsWith(other) || s.classList.contains('error'); }"""


class Designer:
    def __init__(self, url):
        from playwright.sync_api import sync_playwright
        self.url = url.rstrip("/")
        self._pw = sync_playwright().start()
        self._browser = self._pw.chromium.launch(executable_path=CHROME, headless=True)
        self.page = None
        self.count = 0

    def _open(self):
        if self.page:
            self.page.close()
        self.page = self._browser.new_page(viewport={"width": 1600, "height": 1000})
        self.page.on("dialog", lambda d: d.accept())
        self.page.goto(self.url + "/", wait_until="networkidle", timeout=120000)
        self.page.wait_for_function("() => window.grapesjs && grapesjs.editors.length > 0 && "
                                    "document.getElementById('status').textContent.length > 0", timeout=120000)

    def _status(self, prefix, other="\u0000", timeout=600000):
        self.page.wait_for_function(WAIT_STATUS, arg=[prefix, other], timeout=timeout)
        text = self.page.evaluate("document.getElementById('status').textContent")
        if self.page.evaluate("document.getElementById('status').classList.contains('error')") or not (
                text.startswith(prefix) or text.startswith(other)):
            raise RuntimeError(text)
        return text

    def save(self, html_path, details):
        # a fresh page now and then: the canvas holds every page of the last form
        if self.page is None or self.count % 15 == 0:
            self._open()
        self.count += 1
        page = self.page
        page.evaluate("document.getElementById('status').textContent = ''; document.getElementById('legacyFile').value = ''")
        page.set_input_files("#legacyFile", html_path)
        imported = self._status("Imported")
        page.evaluate("""d => { for (const [id, v] of Object.entries(d)) { const el = document.getElementById(id);
            el.value = v; el.dispatchEvent(new Event(el.tagName === 'SELECT' ? 'change' : 'input')); } }""", details)
        fields = page.evaluate("""() => { const f = grapesjs.editors[0].getWrapper().findType('legacy-field');
            return { manual: f.filter(c => c.get('entry')).length, toMap: f.filter(c => !c.get('field')).length }; }""")
        page.evaluate("document.getElementById('status').textContent = ''; document.getElementById('btnSave').click()")
        saved = self._status("Saved", "Not saved")
        return imported, saved, fields

    def close(self):
        self._browser.close()
        self._pw.stop()


# ---- 3. verify against Documaker --------------------------------------------------------------------------------------

def legacy_pdf(image, work):
    folder = os.path.join(work, "legacy")
    pdf = os.path.join(folder, image + ".PDF")
    if os.path.exists(pdf) and os.path.getsize(pdf) > 0:
        return pdf
    os.makedirs(folder, exist_ok=True)
    # FAP2PDF reads its settings and fonts from the working directory (see fact-pdf-tools tools/sweep.py)
    if not os.path.exists(os.path.join(folder, "FSISYS.INI")):
        shutil.copy(FSISYS, os.path.join(folder, "FSISYS.INI"))
        for ttf in os.listdir(TTF_DIR):
            if ttf.upper().endswith(".TTF"):
                shutil.copy(os.path.join(TTF_DIR, ttf), os.path.join(folder, ttf))
    shutil.copy(os.path.join(FORMS, image + ".FAP"), os.path.join(folder, image + ".FAP"))
    subprocess.run([FAP2PDF, f"-I={image}.FAP", f"-X={FXR}"], cwd=folder, capture_output=True, timeout=300)
    return pdf if os.path.exists(pdf) and os.path.getsize(pdf) > 0 else None


def chrome_pdf(html, pdf):
    if not os.path.exists(pdf):
        subprocess.run([CHROME, "--headless=new", "--disable-gpu", "--no-pdf-header-footer", f"--print-to-pdf={pdf}",
                        "file:///" + html.replace("\\", "/")], capture_output=True, timeout=600)
    return pdf if os.path.exists(pdf) else None


def score(ref_pdf, our_pdf):
    """The fact-pdf-tools sweep metric: ink IoU, legacy ink we miss, ink we add (both after a 1px dilation), page shift."""
    nref, nour = fitz.open(ref_pdf).page_count, fitz.open(our_pdf).page_count
    ious, legacy_un, ours_un, shifts = [], [], [], []
    for p in range(max(nref, nour)):
        ra, _ = parity.raster(ref_pdf, p)
        oa, _ = parity.raster(our_pdf, p)
        if ra is None or oa is None:
            ious.append(0.0)
            continue
        h, w = max(ra.shape[0], oa.shape[0]), max(ra.shape[1], oa.shape[1])
        ra, oa = parity.pad_to(ra, h, w), parity.pad_to(oa, h, w)
        rb, ob = ra <= parity.INK, oa <= parity.INK
        union = np.logical_or(rb, ob).sum()
        ious.append(float(np.logical_and(rb, ob).sum() / union) if union else 1.0)
        rd, od = parity.dilate(rb), parity.dilate(ob)
        ours_un.append(100 * np.logical_and(ob, ~rd).sum() / max(1, ob.sum()))
        legacy_un.append(100 * np.logical_and(rb, ~od).sum() / max(1, rb.sum()))
        shifts.append(parity.best_shift(rb, ob))
    return {"legacy_pages": nref, "our_pages": nour,
            "iou": round(float(np.mean(ious)), 3) if ious else 0.0,
            "legacy_unmatched_pct": round(float(np.mean(legacy_un)), 2) if legacy_un else None,
            "ours_unmatched_pct": round(float(np.mean(ours_un)), 2) if ours_un else None,
            "max_shift_px": max((abs(dy) + abs(dx) for dy, dx in shifts), default=0)}


def pixel_diff(a_pdf, b_pdf):
    """Share of ink that differs between two renders of the same thing (worst page), %."""
    a, b = fitz.open(a_pdf), fitz.open(b_pdf)
    if a.page_count != b.page_count:
        return 100.0
    worst = 0.0
    for i in range(a.page_count):
        pa, _ = parity.raster(a_pdf, i)
        pb, _ = parity.raster(b_pdf, i)
        h, w = max(pa.shape[0], pb.shape[0]), max(pa.shape[1], pb.shape[1])
        pa, pb = parity.pad_to(pa, h, w).astype(int), parity.pad_to(pb, h, w).astype(int)
        worst = max(worst, 100.0 * (np.abs(pa - pb) > 64).sum() / max(1, (pa < 128).sum()))
    return round(worst, 3)


def verify(row, work, designer_url):
    ed = os.path.join(work, "editions")
    refs = [legacy_pdf(i, work) for i in row["Images"]]
    if not all(refs):
        return {"verify": "FAP2PDF failed for " + " ".join(i for i, r in zip(row["Images"], refs) if not r)}
    ref = os.path.join(ed, row["Name"] + "-legacy.pdf")
    doc = fitz.open()
    for r in refs:
        doc.insert_pdf(fitz.open(r))
    doc.save(ref)
    emitted = chrome_pdf(os.path.join(ed, row["Name"] + ".html"), os.path.join(ed, row["Name"] + "-emit.pdf"))
    versions = get_json(f"{designer_url}/api/templates/{row['Name']}/versions")
    latest = get_json(f"{designer_url}/api/templates/{row['Name']}/versions/{versions[-1]['version']}")
    ours = os.path.join(ed, row["Name"] + "-designer.pdf")
    with open(ours, "wb") as fh:
        fh.write(post_pdf(f"{designer_url}/api/render", {"html": latest["html"], "css": latest["css"],
                                                         "data": {"interactive": False, "entry": {}}}))
    result = score(ref, ours)
    # the emit-html file carries the first image's page size, so a form mixing portrait and landscape can't be compared
    mixed = len({s for s in row.get("PageSizes", "").split() if s}) > 1
    result["import_diff_pct"] = pixel_diff(emitted, ours) if emitted and not mixed else None
    result["verify"] = "ok"
    return result


# ---- report -----------------------------------------------------------------------------------------------------------

COLUMNS = ["Name", "FormCode", "Edition", "Description", "Images", "Pages", "PageSizes", "Status", "Manual", "ToMap",
           "iou", "legacy_unmatched_pct", "ours_unmatched_pct", "max_shift_px", "legacy_pages", "our_pages",
           "import_diff_pct", "verify", "Seconds", "Detail"]


def write_report(results):
    os.makedirs(REPORT_DIR, exist_ok=True)
    with open(os.path.join(REPORT_DIR, "conversion.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=COLUMNS, extrasaction="ignore")
        w.writeheader()
        for r in results:
            w.writerow({**r, "Images": " ".join(r.get("Images", []))})
    saved = [r for r in results if r.get("Status") in ("saved", "exists")]
    scored = [r for r in saved if isinstance(r.get("iou"), float)]
    def count(pred):
        return sum(1 for r in scored if pred(r))
    lines = [
        "# WIP / interactive forms converted to designer templates", "",
        f"Editions in use: **{len(results)}** · saved to the designer library: **{len(saved)}** · "
        f"scored against Documaker (FAP2PDF): **{len(scored)}**", "",
        "Measured blank, at 150 DPI, as in fact-pdf-tools tools/sweep.py. Legacy ink missed = Documaker ink with none of ours "
        "within 1px; ink added = the reverse. Strict ink IoU is low for any text render that is a pixel off (the "
        "1,000-form fact-pdf-tools sweep: mean IoU 0.52-0.61, median legacy ink missed 2.1-6.9%).", "",
        "| measure | editions |", "|---|---|",
        f"| legacy ink missed < 5% | {count(lambda r: r['legacy_unmatched_pct'] < 5)} |",
        f"| legacy ink missed 5-10% | {count(lambda r: 5 <= r['legacy_unmatched_pct'] < 10)} |",
        f"| legacy ink missed 10-15% | {count(lambda r: 10 <= r['legacy_unmatched_pct'] < 15)} |",
        f"| legacy ink missed >= 15% | {count(lambda r: r['legacy_unmatched_pct'] >= 15)} |",
        f"| median ink IoU | {sorted(r['iou'] for r in scored)[len(scored) // 2] if scored else '-'} |",
        f"| page count differs from Documaker | {count(lambda r: r['legacy_pages'] != r['our_pages'])} |",
        f"| designer import changed the render (> 0.5% of ink) | {count(lambda r: (r.get('import_diff_pct') or 0) > 0.5)} |",
        "", "Not converted:", ""]
    lines += [f"- {r['Name']}: {r.get('Status')} {r.get('Detail', '')}".rstrip() for r in results if r.get("Status") not in ("saved", "exists")] or ["- none"]
    lines += ["", "Most legacy ink missed:", "", "| edition | IoU | legacy ink missed % | ink added % | pages (legacy/ours) |", "|---|---|---|---|---|"]
    lines += [f"| {r['Name']} | {r['iou']} | {r['legacy_unmatched_pct']} | {r['ours_unmatched_pct']} | {r['legacy_pages']}/{r['our_pages']} |"
              for r in sorted(scored, key=lambda r: -r["legacy_unmatched_pct"])[:25]]
    with open(os.path.join(REPORT_DIR, "conversion.md"), "w", encoding="utf-8") as fh:
        fh.write("\n".join(lines) + "\n")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--emit", required=True, help="FapPdfTools.Demo.exe (fact-pdf-tools demo build)")
    ap.add_argument("--designer", default="http://localhost:5217")
    ap.add_argument("--work", default=os.path.join(os.environ.get("TEMP", "."), "wipbatch"))
    ap.add_argument("--only", nargs="*")
    ap.add_argument("--limit", type=int)
    ap.add_argument("--force", action="store_true", help="import even when the template exists (adds a draft)")
    ap.add_argument("--skip-import", action="store_true")
    ap.add_argument("--skip-verify", action="store_true")
    args = ap.parse_args()

    os.makedirs(os.path.join(args.work, "editions"), exist_ok=True)
    rows = editions(args.only, args.limit)
    designer = None if args.skip_import else Designer(args.designer)
    results = []
    try:
        for n, row in enumerate(rows, 1):
            start = time.time()
            result = dict(row)
            try:
                if not row["Images"]:
                    result.update(Status="no FAP", Detail="no Documaker images (a GhostDraft form: convert with tools/gd2designer.py)")
                    results.append(result)
                    continue
                html = os.path.join(args.work, "editions", row["Name"] + ".html")
                sizes, pages = combine([emit(args.emit, i, args.work) for i in row["Images"]], html)
                result["Pages"] = pages
                result["PageSizes"] = " ".join(sorted({f"{w:g}x{h:g}" for w, h in sizes}))
                row["PageSizes"] = result["PageSizes"]
                exists = bool(get_json(f"{args.designer}/api/templates/{row['Name']}/versions"))
                if designer and (args.force or not exists):
                    details = {"tdTitle": (row["Description"].split(" | ")[0] or row["Name"])[:120],
                               "tdFormCode": spaced_code(row["FormCode"]),
                               "tdEdition": row["Edition"][:2] + "/" + row["Edition"][2:] if len(row["Edition"]) == 4 else ""}
                    imported, saved, fields = designer.save(html, details)
                    result.update(Status="saved" if saved.startswith("Saved") else "not saved", Manual=fields["manual"],
                                  ToMap=fields["toMap"], Detail=saved)
                else:
                    result["Status"] = "exists" if exists else "not imported"
                if not args.skip_verify and result["Status"] in ("saved", "exists"):
                    result.update(verify(row, args.work, args.designer))
            except Exception as exc:  # one form must not stop the batch
                result.update(Status=result.get("Status") or "error", Detail=f"{type(exc).__name__}: {exc}"[:300])
            result["Seconds"] = round(time.time() - start, 1)
            results.append(result)
            print(f"[{n}/{len(rows)}] {row['Name']:<16} {result.get('Status', ''):<10} pages={result.get('Pages', '-')} "
                  f"manual={result.get('Manual', '-')} toMap={result.get('ToMap', '-')} iou={result.get('iou', '-')} "
                  f"importDiff={result.get('import_diff_pct', '-')} {result['Seconds']}s {result.get('Detail', '') if result.get('Status') not in ('saved', 'exists') else ''}",
                  flush=True)
            if n % 10 == 0:
                write_report(results)
    finally:
        if designer:
            designer.close()
        write_report(results)


if __name__ == "__main__":
    main()
