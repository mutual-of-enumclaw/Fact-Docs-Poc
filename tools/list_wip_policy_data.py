"""List the policy data DocProd prints on the WIP / interactive forms, and propose a model for it.

    python tools/list_wip_policy_data.py

For every converted WIP edition (output/wip-forms/conversion.csv) and every field on its images that DocProd fills from the
policy -- not typed in (powtype) and not a literal hard-coded value (mk_hard) -- reads the field's DDT rule: method, source
table and column, filter (e.g. the coverage code), DAL function, format, length. Each field gets a proposed model path from
the rules in CONCEPTS below (by DocProd source first, field name second); a row in a repeating schedule (PREMNO3, LIMIT10)
gets its row number. Writes to output/wip-forms:
  policy-fields.csv             one row per field per edition
  policy-data-dictionary.csv    one row per proposed model path (or unclassified source): sources, forms, field names
  policy-model.sample.json      the proposed model as a sample message (a draft for review)
  policy-data.md                summary
"""
import csv
import json
import os
import re
from collections import OrderedDict, defaultdict

POC = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MSTRRES = r"C:\src\FaCT-DocProd-Development\mstrres\MOEC0"
OUT = os.path.join(POC, "output", "wip-forms")

# Columns of the unit coverage table (ASBYCPL1) and what they hold.
COVERAGE_COLUMNS = {
    "BYBRNB": "premisesNumber", "BYEGNB": "buildingNumber", "BYAGVA": "limit", "BYA5VA": "limit", "BYUSVA4": "limit",
    "BYUSCD5": "limit", "BYA3VA": "premium", "BYAYPC": "rate", "BYB5PC": "rate", "BYPNTX": "deductible",
    "BYA5DT": "fromDate", "BYA6DT": "toDate", "BYAMCD": "causeOfLoss", "BYAKCD": "coinsurance", "BYKKTX": "classDescription",
    "BYNDTX": "classCode", "BYAOTX": "coverageCode", "BYC0NB": "coverageSequence", "BYANCD": "numberOfDays",
    "BYUSNB3": "exposure", "BBUSVA5": "limit",
}

# (test, path, description): first match wins. A test sees the field's table, column, method, DAL function, name and source.
CONCEPTS = [
    (lambda f: f["dal"] == "AGENT_POLNUM", "policy.agentPolicyNumber", "The agency's policy number"),
    (lambda f: f["table"] == "PMSP0200" and f["method"] == "concat" or re.match(r"^(POLNUM\d?|POL ?NUM|POLICY ?NUM(BER)?)$", f["name"]),
     "policy.number", "Policy number (symbol + number + module)"),
    (lambda f: f["table"] == "PMSP0200" and f["column"] == "EFF0YR", "policy.effectiveDate", "Policy effective date"),
    (lambda f: f["table"] == "PMSP0200" and f["column"] == "EXP0YR", "policy.expirationDate", "Policy expiration date"),
    (lambda f: f["table"] == "PMSP0200" and f["column"] == "AMEND0NUM", "transaction.changeNumber", "Number of the change (amendment)"),
    (lambda f: f["dal"] == "ENDT_EFF_DATE" or f["table"] == "PMSP0000" and f["column"] == "ERROR014",
     "transaction.effectiveDate", "Effective date of the change (endorsement) being issued"),
    (lambda f: f["table"] == "PMSP020A" and f["column"] == "XTOT0AG0PRM", "transaction.premiumChange",
     "Additional / return premium of the change"),
    (lambda f: f["dal"] in ("Insured_Address_LongName", "Insured_Name_30") or f["table"] == "PMSP0200" and f["column"] == "ADD0LINE01"
     or re.match(r"^(INSNAME1?|INSURED NAME( 1)?|NAMED INSURED)$", f["name"]), "insured.name", "Named insured"),
    (lambda f: f["table"] == "PMSP0200" and f["column"] == "FILLR3" or f["name"] in ("INSNAME2",), "insured.nameLine2",
     "Second line of the insured's name"),
    (lambda f: f["table"] == "BASCLTJ001" and f["column"] == "DBA" or re.match(r"^DBA\d?$|^INSURED NAME 2$", f["name"]), "insured.dba", "Doing business as"),
    (lambda f: f["table"] == "PMSP0200" and f["column"] in ("ADD0LINE02", "ADD0LINE03") or re.match(r"^INSURED ADDR\d$", f["name"]),
     "insured.addressLines[]", "Insured's mailing address, a line at a time"),
    (lambda f: f["table"] == "PMSP0200" and f["column"] == "ADD0LINE04", "insured.cityState", "Insured's city and state"),
    (lambda f: f["table"] == "PMSP0200" and f["column"] == "ZIP0POST", "insured.zip", "Insured's ZIP code"),
    (lambda f: f["table"] == "PMSP0200" and f["column"] == "NAME" or f["name"] == "COMPANY", "policy.company.name", "Issuing company"),
    (lambda f: f["table"] == "PMSPAG00" or re.match(r"^AGENT ?NUM", f["name"]), "agent.number", "Agent number"),
    (lambda f: re.match(r"^(AGENT NAME|AGTNAME)$", f["name"]), "agent.name", "Agent name"),
    (lambda f: re.match(r"^(AGENT ADDR\d|AGTADDR\d)$", f["name"]), "agent.addressLines[]", "Agent's address, a line at a time"),
    (lambda f: f["table"] == "MOE12AT" and f["column"] in ("", "DESC0LINE1") and f["method"].lower() in ("cussetaddr",),
     "additionalInterests[].addressLines[]", "Additional interest / loss payee name and address"),
    (lambda f: f["table"] == "MOE12AT" and f["column"] == "RLOCNUM", "additionalInterests[].premisesNumber", "Premises the interest applies to"),
    (lambda f: f["table"] == "MOE12AT" and f["column"] == "RSUBLOCNUM", "additionalInterests[].buildingNumber", "Building the interest applies to"),
    (lambda f: f["table"] == "MOE12AT" and f["column"] == "USE0CODE" or f["column"] == "USE0CODE" and f["name"].startswith("APPL CLAUSE"),
     "additionalInterests[].useCode", "Kind of interest (loss payee, mortgagee...)"),
    (lambda f: f["table"] == "MOE12AT" and f["column"] == "ENDTIND", "additionalInterests[].endorsementIndicator", "Endorsement indicator"),
    (lambda f: f["table"] == "MOE12AT", "additionalInterests[]", "Additional interest"),
    (lambda f: f["table"] == "ASBYCPL1" and f["column"] in COVERAGE_COLUMNS, None, "Coverage row (unit coverage table, by coverage code)"),
    (lambda f: f["table"] == "ASBYCPL1", "coverages[].other", "Coverage row, other column"),
    (lambda f: f["table"] == "ASBBCPL1", "coverages[].other", "Coverage row (ASBBCPL1)"),
    (lambda f: f["table"] == "ASBECPL1" and f["column"] == "BEBRNB" or f["table"] == "ASBUCPL1" and f["column"] == "BUBRNB" or f["name"] == "LOCNBR",
     "locations[].premisesNumber", "Premises number"),
    (lambda f: f["table"] == "ASBECPL1" and f["column"] == "BEEGNB", "locations[].buildingNumber", "Building number"),
    (lambda f: f["name"] in ("REPORTING BASIS", "NONREPORTING BASIS", "QUARTERLY", "MONTHLY"), "coverages[].reportingBasis",
     "Reporting basis (marked X by DocProd)"),
    (lambda f: f["table"] in ("ASBZCPL1", "ASBVCPL1"), "coveredProperty[].description", "Covered property description"),
    (lambda f: f["table"] == "ASBLCPL1", "drivers[].name", "Driver (e.g. excluded driver)"),
    (lambda f: f["table"] == "BASPEZCP", "ezCapture[].text", "Text captured earlier with EZ data capture (stored entry)"),
    (lambda f: f["table"] == "PMSP1200", "additionalInterests[].addressLines[]", "Additional interest address (PMSP1200)"),
]

FIELD_RULE = re.compile(r"^;")


def norm_name(name):
    """'EFFDATE #002' -> 'EFFDATE' (the same field printed again)."""
    return re.sub(r"\s*#\d+$", "", name.strip()).upper()


def row_index(name):
    """A row of a repeating schedule: PREMNO3 -> 3, '> Prem12' -> 12, LIMIT10 -> 10."""
    m = re.search(r"(\d+)[A-Z]?$", name.strip())
    return int(m.group(1)) if m else None


def parse_ddt(image):
    path = os.path.join(MSTRRES, "DDTLIB", image + ".DDT")
    fap = os.path.join(MSTRRES, "FORMS", image + ".FAP")
    if not os.path.exists(path) or not os.path.exists(fap):
        return []
    on_fap = {}
    with open(fap, encoding="latin-1") as fh:
        page = 0
        for line in fh:
            s = line.strip()
            if s.upper().startswith("H,"):
                page += 1
            elif s.upper().startswith("F,"):
                on_fap.setdefault(s.rsplit(",", 1)[-1].upper(), max(1, page))
    rules, override = [], False
    with open(path, encoding="latin-1") as fh:
        for line in fh:
            s = line.strip()
            if s.lower().startswith("<image field rules override>"):
                override = True
                continue
            if not override or not FIELD_RULE.match(s):
                continue
            x = s.split(";")
            if len(x) < 12 or x[6].strip().upper() not in on_fap:
                continue
            rules.append({"name": x[6].strip(), "page": on_fap[x[6].strip().upper()], "column": x[3].strip(),
                          "length": x[8].strip(), "format": x[9].strip(), "method": x[10].strip(), "source": x[11].strip()})
    return rules


def classify(rule):
    method = rule["method"].lower()
    if method == "powtype":
        return None
    literal = method == "mk_hard" and rule["source"] and "<<" not in rule["source"] and "{" not in rule["source"]
    if literal:
        return None
    src = rule["source"]
    table = re.search(r"TBLOFF,([A-Z0-9]+)", src)
    dal = re.search(r'CALL\("([^"]+)"\)', src)
    f = {"name": norm_name(rule["name"]), "table": table.group(1) if table else "", "column": rule["column"].upper(),
         "method": rule["method"], "dal": dal.group(1) if dal else "", "source": src}
    filt = re.sub(r"^.*?TBLOFF,[A-Z0-9]+,?", "", src).split(" ")[0] if table else ""
    coverage = ""
    m = re.search(r"BYAOTX,(\([^)]*\)|[^,]+)", src)
    if m:
        coverage = m.group(1).strip("()")
    path, description = "", ""
    for test, p, d in CONCEPTS:
        if test(f):
            path = p if p is not None else "coverages[]." + COVERAGE_COLUMNS[f["column"]]
            description = d
            break
    if not path:
        if f["name"].startswith(">") or method == "var":
            path, description = "(intermediate)", "A DocProd variable that feeds a composed field"
        elif method == "mk_hard" or method == "dal" and not f["dal"]:
            path, description = "(composed)", "Composed from other fields: " + src
        elif ".PAGE.NUM" in f["column"]:
            path, description = "(page numbering)", "Page numbers"
        elif method.lower() in ("cussetaddr", "wordwrap") or rule["format"] in ("N",):
            path, description = "(continuation)", "Continues the field before it (an address / wrapped line)"
    return {**f, "filter": filt, "coverageCode": coverage, "path": path, "description": description,
            "row": row_index(rule["name"]) if "[]" in path or re.search(r"\d+$", f["name"]) and "GETRECSUSED" in src else None}


def set_path(model, path, value):
    """Puts a sample value at a path like 'coverages[].premium' (lists get one sample item)."""
    parts = path.split(".")
    node = model
    for i, part in enumerate(parts):
        last = i == len(parts) - 1
        if part.endswith("[]"):
            key = part[:-2]
            node.setdefault(key, [] if last else [{}])
            if last:
                if not node[key]:
                    node[key].append(value)
                return
            node = node[key][0]
        elif last:
            node.setdefault(part, value)
        else:
            node = node.setdefault(part, OrderedDict())


SAMPLES = {"number": "CPP 0123456 00", "agentPolicyNumber": "A-778812", "effectiveDate": "2027-01-01", "premiumChange": 125.00,
           "name": "Acme Trucking LLC", "nameLine2": "", "dba": "Acme Logistics", "addressLines": "1460 Wells Street",
           "cityState": "Enumclaw, WA", "zip": "98022", "premisesNumber": 1, "buildingNumber": 1, "limit": 100000, "premium": 250.00,
           "rate": 1.25, "deductible": 500, "fromDate": "2027-01-01", "toDate": "2027-12-31", "causeOfLoss": "SPECIAL",
           "coinsurance": 80, "classDescription": "Warehouses", "classCode": "1234", "coverageCode": "REPO", "coverageSequence": 1,
           "numberOfDays": 30, "exposure": 5, "useCode": "1A", "endorsementIndicator": "Y", "description": "Building contents",
           "text": "Text captured with EZ data capture", "other": "", "expirationDate": "2028-01-01", "changeNumber": "003",
           "reportingBasis": "X"}
# where the last part of the path alone would give the wrong kind of sample
PATH_SAMPLES = {"policy.company.name": "Mutual of Enumclaw Insurance Company", "agent.number": "0412", "agent.name": "Northwest Insurance Agency",
                "agent.addressLines[]": "200 Main Street", "drivers[].name": "Pat Doe", "additionalInterests[].addressLines[]": "First Bank, PO Box 100"}


def main():
    editions = [r for r in csv.DictReader(open(os.path.join(OUT, "conversion.csv"), encoding="utf-8")) if r["Images"]]
    cache, fields = {}, []
    for ed in editions:
        for image in ed["Images"].split():
            if image not in cache:
                cache[image] = [(r, classify(r)) for r in parse_ddt(image)]
                # rows 2..n of a schedule have no rule of their own (DocProd fills them from row 1's): same path as row 1
                stems = {re.sub(r"\d+", "#", r["name"].upper()): c["path"] for r, c in cache[image] if c and c["path"]}
                for r, c in cache[image]:
                    if c and not c["path"] and not r["source"]:
                        c["path"] = stems.get(re.sub(r"\d+", "#", norm_name(r["name"])), "")
                        c["row"] = row_index(r["name"]) if c["path"] else None
            for rule, c in cache[image]:
                if c is None:
                    continue
                fields.append({"Edition": ed["Name"], "FormCode": ed["FormCode"], "Image": image, "Page": rule["page"],
                               "Field": rule["name"], "Length": rule["length"], "ProposedPath": c["path"], "Row": c["row"] or "",
                               "Method": rule["method"], "Table": c["table"], "Column": c["column"], "Filter": c["filter"],
                               "CoverageCode": c["coverageCode"], "DalFunction": c["dal"], "Format": rule["format"],
                               "Source": rule["source"]})
    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(OUT, "policy-fields.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=list(fields[0]))
        w.writeheader()
        w.writerows(fields)

    # data dictionary: one row per proposed path, or per raw source for what no rule names
    groups = defaultdict(lambda: {"fields": 0, "editions": set(), "names": set(), "sources": set(), "coverage": set(), "description": ""})
    for f in fields:
        key = f["ProposedPath"] or f"(unclassified) {f['Table'] or '-'}.{f['Column'] or '-'} {f['Method']}"
        g = groups[key]
        g["fields"] += 1
        g["editions"].add(f["Edition"])
        g["names"].add(re.sub(r"\d+$", "#", f["Field"]))
        g["sources"].add(f"DAL {f['DalFunction']}" if f["DalFunction"] else f"{f['Table'] or '-'}.{f['Column'] or '-'} ({f['Method']})")
        if f["CoverageCode"]:
            g["coverage"].add(f["CoverageCode"])
    descriptions = {}
    for ed in editions:
        for image in ed["Images"].split():
            for rule, c in cache.get(image, []):
                if c and c["path"]:
                    descriptions.setdefault(c["path"], c["description"])
    dictionary = []
    for key, g in sorted(groups.items(), key=lambda kv: (kv[0].startswith("("), -len(kv[1]["editions"]), kv[0])):
        dictionary.append({"ProposedPath": key, "Description": descriptions.get(key, ""), "Editions": len(g["editions"]),
                           "Fields": g["fields"], "FieldNames": " | ".join(sorted(g["names"]))[:400],
                           "DocProdSources": " | ".join(sorted(g["sources"]))[:600], "CoverageCodes": " ".join(sorted(g["coverage"]))[:300]})
    with open(os.path.join(OUT, "policy-data-dictionary.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=list(dictionary[0]))
        w.writeheader()
        w.writerows(dictionary)

    model = OrderedDict()
    for d in dictionary:
        path = d["ProposedPath"]
        if path.startswith("("):
            continue
        set_path(model, path, PATH_SAMPLES.get(path, SAMPLES.get(path.rstrip("[]").split(".")[-1], "")))
    with open(os.path.join(OUT, "policy-model.sample.json"), "w", encoding="utf-8") as fh:
        json.dump(model, fh, indent=2)

    classified = [f for f in fields if f["ProposedPath"] and not f["ProposedPath"].startswith("(")]
    with_data = {f["Edition"] for f in fields}
    lines = [
        "# Policy data on the WIP / interactive forms", "",
        f"Editions: **{len(editions)}** · with policy data: **{len(with_data)}** · policy fields: **{len(fields)}** "
        f"(named by a proposed model path: {len(classified)}; DocProd intermediates / composed / continuation lines: "
        f"{sum(1 for f in fields if f['ProposedPath'].startswith('('))}; unclassified: {sum(1 for f in fields if not f['ProposedPath'])})", "",
        "Source: each field's DocProd DDT rule (method, table, column, filter, DAL function). Typed-in fields (powtype) and literal",
        "hard-coded values are not listed. The model paths are a PROPOSAL grouped from the DocProd sources; review before use.", "",
        "| proposed model path | editions | fields | DocProd sources |", "|---|---:|---:|---|"]
    lines += [f"| {d['ProposedPath']} | {d['Editions']} | {d['Fields']} | {d['DocProdSources'][:160]} |" for d in dictionary]
    lines += ["", "Files: policy-fields.csv (every field, every edition), policy-data-dictionary.csv, policy-model.sample.json (draft model)."]
    with open(os.path.join(OUT, "policy-data.md"), "w", encoding="utf-8") as fh:
        fh.write("\n".join(lines) + "\n")
    print(f"{len(fields)} policy fields on {len(with_data)} of {len(editions)} editions; {len(dictionary)} dictionary rows -> {OUT}")


if __name__ == "__main__":
    main()
