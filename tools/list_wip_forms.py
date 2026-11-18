"""List the WIP / interactive forms that are in use, one row per form edition, for conversion to designer
(Liquid + CSS) templates.

WIP / interactive = fact-docgen's own lists (its migration sets IsInteractive from them):
  KnownDocProdWIPFormCodes, KnownAutoInteractiveFormCodes
  src/MoE.Commercial.Documents.Generation.DocProd.Migration/KnownDocProdWIPFormCodes.cs
Some entries are FAP image names (BP7618) or drop FORM.DAT's line prefix (CP0409 = FORM.DAT FP0409, image P0409A);
those match the FORM.DAT editions whose images start with the entry.

In use = an edition is triggered by either system:
  setrcptb.dat    ;MOE; lines only (;xMOE; is switched off), as in StaticFormsAnalysis. A code may carry a one-letter
                  variant suffix (BP0401W, BP0401Z = EZ data capture).
  fact-docgen     an enabled rule (Rules/**/*.json)

Per edition: FORM.DAT images, which are WIP (fields + DDT ;powtype;, FormFileClient.ClassifyFormAsync), processed in
2025 (StaticFormsAnalysis "2025 Forms.csv"), GhostDraft template / gd2designer conversion / golden snapshot / designer
library, and the pixel reference to convert against (FAP2PDF when the edition has FAPs, else GhostDraft).

Output (next to this script's parent folder):
  wip-forms.csv          one row per list code: every code, in use or not
  wip-forms-in-use.csv   one row per in-use form edition
"""
import csv
import glob
import json
import os
import re
from collections import defaultdict

POC = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DOCGEN = r"C:\src\fact-docgen\src"
KNOWN = os.path.join(DOCGEN, "MoE.Commercial.Documents.Generation.DocProd.Migration", "KnownDocProdWIPFormCodes.cs")
RULES = os.path.join(DOCGEN, "MoE.Commercial.Documents.Generation.Core", "Rules")
SNAPSHOTS = os.path.join(DOCGEN, "Moe.Commercial.Documents.Generation.Integration.Tests", "TestData", "Snapshots")
DOCPROD = r"C:\src\FaCT-DocProd-Development"
MSTRRES = os.path.join(DOCPROD, "mstrres", "MOEC0")
FORM_DAT = os.path.join(MSTRRES, "DEFLIB", "FORM.DAT")
SETRCPTB = os.path.join(MSTRRES, "DEFLIB", "setrcptb.dat")
FORMS_2025 = os.path.join(DOCPROD, "StaticFormsAnalysis", "static", "2025 Forms.csv")
FORMS_DIR = os.path.join(MSTRRES, "FORMS")
DDT_DIR = os.path.join(MSTRRES, "DDTLIB")
GD_PACKAGES = r"C:\src\fact-pdf-tools\output\iso-packages\*\Templates"
BATCH = os.path.join(POC, "output", "ghostdraft", "batch")
LIBRARY = os.path.join(POC, "FaCT.DocDesigner.POC", "App_Data", "templates")
OUT_CODES = os.path.join(POC, "wip-forms.csv")
OUT_IN_USE = os.path.join(POC, "wip-forms-in-use.csv")


def norm(s):
    return re.sub(r"[^0-9A-Z]", "", (s or "").upper())


def known_codes():
    text = open(KNOWN, encoding="utf-8-sig").read()
    return {name: list(dict.fromkeys(norm(c) for c in re.findall(r'"([^"]+)"', body)))
            for name, body in re.findall(r"class\s+(\w+)\s*\{.*?\{(.*?)\}", text, re.S)}


def files_by_stem(folder, ext):
    return {os.path.splitext(f)[0].upper(): os.path.join(folder, f)
            for f in os.listdir(folder) if f.upper().endswith(ext)} if os.path.isdir(folder) else {}


def form_key(field):
    """'CA0238    1013' -> ('CA0238', '1013')"""
    parts = field.split()
    return (norm(parts[0]), parts[1] if len(parts) > 1 else "") if parts else None


def read_dat(path):
    with open(path, encoding="latin-1") as fh:
        for line in fh:
            p = line.rstrip("\r\n").split(";")
            if len(p) > 4 and form_key(p[3]):
                yield p


def write_csv(path, rows):
    with open(path, "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=list(rows[0]))
        w.writeheader()
        w.writerows(rows)


def main():
    lists = known_codes()
    wip_list = lists.get("KnownDocProdWIPFormCodes", [])
    auto_list = lists.get("KnownAutoInteractiveFormCodes", [])
    codes = list(dict.fromkeys(wip_list + auto_list))

    faps, ddts = files_by_stem(FORMS_DIR, ".FAP"), files_by_stem(DDT_DIR, ".DDT")
    wip_cache = {}

    def is_wip(image):
        """FormFileClient.ClassifyFormAsync: fields on the FAP (not just POLNUM) and ;powtype; in the DDT."""
        if image not in wip_cache:
            result = False
            if image in faps and image in ddts:
                with open(faps[image], encoding="latin-1") as fh:
                    fields = [l.strip() for l in fh if l.lstrip().upper().startswith("F,")]
                if fields and not (len(fields) == 1 and fields[0].upper().endswith(",POLNUM")):
                    with open(ddts[image], encoding="latin-1") as fh:
                        result = ";powtype;" in fh.read().lower()
            wip_cache[image] = result
        return wip_cache[image]

    # ---- FORM.DAT: (code, edition) -> images, description, LOBs ----
    form_dat = defaultdict(lambda: {"images": set(), "desc": set(), "lobs": set()})
    for p in read_dat(FORM_DAT):
        e = form_dat[form_key(p[3])]
        e["lobs"].add(p[2])
        if p[4].strip():
            e["desc"].add(p[4].strip())
        if len(p) > 7:
            e["images"] |= {i.split("|")[0].strip().upper() for i in p[7].split("/") if i.split("|")[0].strip()}

    # ---- setrcptb.dat: active (;MOE;) triggers ----
    setrcptb = defaultdict(lambda: {"lobs": set(), "recipients": set(), "txn": set()})
    for p in read_dat(SETRCPTB):
        if p[1] != "MOE":
            continue
        e = setrcptb[form_key(p[3])]
        e["lobs"].add(p[2])
        e["txn"] |= {t for t in p[5].split(",") if t} if len(p) > 5 else set()
        e["recipients"] |= {r for r in p[6].split(",") if r} if len(p) > 6 else set()

    processed_2025 = set()
    if os.path.exists(FORMS_2025):
        with open(FORMS_2025, encoding="utf-8-sig") as fh:
            processed_2025 = {(norm(r["FormCode"]), r["FormEdition"].strip()) for r in csv.DictReader(fh)}

    # ---- fact-docgen rules: (code, MMYY) ----
    rules = defaultdict(lambda: {"enabled": 0, "disabled": 0, "interactive": set(), "gd": set(), "names": set(),
                                 "recipients": set()})
    docgen_interactive = []
    for path in glob.glob(os.path.join(RULES, "**", "*.json"), recursive=True):
        with open(path, encoding="utf-8-sig") as fh:
            r = json.load(fh)
        d = (r.get("formEditionDate") or "")[:10]
        e = rules[(norm(r.get("formCode")), d[5:7] + d[2:4] if len(d) == 10 else "")]
        e["enabled" if r.get("enabled") else "disabled"] += 1
        e["interactive"].add(bool(r.get("isInteractive")))
        if r.get("enabled") and r.get("isInteractive"):
            docgen_interactive.append(norm(r.get("formCode")))
        for x in r.get("recipients") or []:
            e["recipients"].add(str(x.get("recipientType") or x.get("type") or "") if isinstance(x, dict) else str(x))
        if r.get("formName"):
            e["names"].add(r["formName"])
        if r.get("ghostDraftFormName"):
            e["gd"].add(r["ghostDraftFormName"])

    # ---- GhostDraft templates, conversions, golden snapshots, designer library ----
    gd_stems = sorted({os.path.splitext(os.path.basename(p))[0] for p in glob.glob(os.path.join(GD_PACKAGES, "*.gd"))})
    converted = {}
    for path in glob.glob(os.path.join(BATCH, "*.json")):
        with open(path, encoding="utf-8-sig") as fh:
            src = json.load(fh).get("source")
        if src:
            converted[os.path.splitext(src)[0].upper()] = os.path.basename(path)
    snapshots = sorted(os.listdir(SNAPSHOTS)) if os.path.isdir(SNAPSHOTS) else []
    library = sorted(os.path.splitext(f)[0] for f in os.listdir(LIBRARY) if f.endswith(".json")) if os.path.isdir(LIBRARY) else []

    known_form_codes = {k[0] for k in form_dat} | {k[0] for k in rules}
    docgen_list = list(dict.fromkeys(c for c in docgen_interactive if c not in codes))
    codes += docgen_list
    list_names = (("DocProdWIP", wip_list), ("AutoInteractive", auto_list), ("DocGenIsInteractive", docgen_list))

    def variant(form_code, code):
        return form_code == code or (form_code.startswith(code) and len(form_code) == len(code) + 1 and form_code[-1].isalpha())

    def matches(code, key):
        """Does a (form code, edition) belong to list entry `code`? By code (plus variant letter), else by image."""
        if variant(key[0], code):
            return True
        if any(variant(fc, code) for fc in known_form_codes):
            return False
        prefixes = (code, code[1:]) if code.startswith("C") else (code,)
        return any(i.startswith(prefixes) for i in form_dat.get(key, {}).get("images", ()))

    # ---- one row per in-use form edition ----
    in_use = []
    by_code = defaultdict(list)
    for key in sorted(set(setrcptb) | {k for k, v in rules.items() if v["enabled"]}):
        owners = [c for c in codes if matches(c, key)]
        if not owners:
            continue
        code, edition = key
        fd, st, rl = form_dat.get(key), setrcptb.get(key), rules.get(key)
        images = sorted(fd["images"]) if fd else []
        notes = []
        if st and not fd:
            images = sorted(f for f in faps if f.startswith(code))
            notes.append("triggered by setrcptb but not in FORM.DAT" + ("; FAP on disk matched by name" if images else ""))
        wip_images = [i for i in images if is_wip(i)]
        if code.endswith("Z") and images and not wip_images:
            notes.append("EZ data capture variant (pre-filled)")
        elif images and not wip_images:
            notes.append("no FAP image classifies as WIP")
        ce = code + edition
        gd = sorted((rl["gd"] if rl else set()) | {s for s in gd_stems if norm(s).startswith(ce)})
        conversions = sorted({converted[g.upper()] for g in gd if g.upper() in converted})
        gd_on_disk = {s.upper() for s in gd_stems}
        gd = [g if g.upper() in gd_on_disk else g + " (package not on disk)" for g in gd]
        lib = [t for t in library if norm(t).startswith(ce)]
        golden = [s for s in snapshots if s.upper() == f"{code}_{edition}" or s.upper().startswith(f"{code}_{edition}_")]
        if lib:
            status = "In designer library"
        elif conversions:
            status = "Converted (gd2designer)"
        elif gd:
            status = "GhostDraft template, not converted"
        else:
            status = "Legacy FAP only" if images else "No source"
        row = {
            "ListCode": " ".join(owners),
            "List": "+".join(n for n, l in list_names if any(o in l for o in owners)),
            "FormCode": code,
            "Edition": edition,
            "Description": " | ".join(sorted((fd["desc"] if fd else set()) | (rl["names"] if rl else set())))[:100],
            "InSetrcptb": "Y" if st else "",
            "SetrcptbLOBs": " ".join(sorted(st["lobs"])) if st else "",
            "Transactions": " ".join(sorted(st["txn"])) if st else "",
            "Recipients": " ".join(sorted(x for x in (st["recipients"] if st else set()) | (rl["recipients"] if rl else set()) if x)),
            "DocGenEnabledRules": rl["enabled"] if rl else 0,
            "DocGenInteractive": "/".join(str(v) for v in sorted(rl["interactive"])) if rl else "",
            "Processed2025": "Y" if key in processed_2025 else "",
            "FAPs": " ".join(images),
            "WipFAPs": " ".join(wip_images),
            "PixelReference": "FAP2PDF" if any(i in faps for i in images) else ("GhostDraft" if gd else ""),
            "GhostDraftTemplate": " | ".join(gd),
            "Conversion": " ".join(conversions),
            "GoldenSnapshots": " ".join(golden),
            "DesignerTemplate": " ".join(lib),
            "Status": status,
            "Notes": "; ".join(notes),
        }
        in_use.append(row)
        for o in owners:
            by_code[o].append(row)

    # ---- one row per list code ----
    code_rows = []
    for code in codes:
        rows = by_code.get(code, [])
        code_rows.append({
            "ListCode": code,
            "List": "+".join(n for n, l in list_names if code in l),
            "InUse": "Y" if rows else "",
            "InUseEditions": " ".join(f"{r['FormCode']} {r['Edition']}" for r in rows),
            "Description": next((r["Description"] for r in rows if r["Description"]), ""),
            "Status": " / ".join(sorted({r["Status"] for r in rows})),
        })

    write_csv(OUT_CODES, code_rows)
    write_csv(OUT_IN_USE, in_use)

    used = sum(1 for r in code_rows if r["InUse"])
    print(f"{len(codes)} list codes ({len(wip_list)} DocProdWIP, {len(auto_list)} AutoInteractive, "
          f"{len(docgen_list)} more DocGenIsInteractive): {used} in use, {len(codes) - used} not -> {OUT_CODES}")
    print(f"{len(in_use)} in-use form editions -> {OUT_IN_USE}")
    for label, test in (("setrcptb only", lambda r: r["InSetrcptb"] and not r["DocGenEnabledRules"]),
                        ("fact-docgen only", lambda r: not r["InSetrcptb"] and r["DocGenEnabledRules"]),
                        ("both", lambda r: r["InSetrcptb"] and r["DocGenEnabledRules"]),
                        ("processed in 2025", lambda r: r["Processed2025"])):
        print(f"  {sum(1 for r in in_use if test(r)):4}  {label}")
    counts = defaultdict(int)
    for r in in_use:
        counts[r["Status"]] += 1
    for k, v in sorted(counts.items(), key=lambda kv: -kv[1]):
        print(f"  {v:4}  {k}")


if __name__ == "__main__":
    main()
