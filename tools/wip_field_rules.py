"""Turn the DocProd rules for every WIP form field into resolver rules that read the Common Data Model.

    python tools/wip_field_rules.py

Reads output/wip-forms/policy-fields.csv (tools/list_wip_policy_data.py: one row per policy field with its DocProd DDT rule)
and writes FaCT.DocDesigner.POC/Legacy/wip-field-rules.json: { edition: { field: rule } }. The designer's
LegacyFieldResolver evaluates a rule against a policy's CDM JSON (fact-commercial-api GET api/policy/{number}).

A rule says where the value comes from ("kind") and how DocProd prints it ("fmt"):
  scalar            a policy-level value: policyNumber, effectiveDate, insuredName, agentPolicyNumber, ...
  coverage          row N of the policy's coverages with these codes / lines / filters, one CDM property
  interest          row N of the additional interests with these use codes: an address block or a property
  interestMark      text printed when an interest of row N has a use code (DocProd printif value table)
  building          description of the building (ASBVCPP) of row N of a coverage schedule
  formLocation      premises / building of the Nth attachment of this form (ASBECPP)
  ez                a value keyed in on Point's EZ data capture screen for this form (BASPEZCAP slot)
  template          other fields composed, "<<CLASS1>> - <<DESC1>>" or "{Prem1}"
Hidden DocProd variables (names starting ">") get rules too: templates read them; they never print.

Overflow, as DocProd does it: a field filled through @GETRECSUSED,IMAGE,SYMBOL reads a schedule ("schedule": SYMBOL). Each
edition's "$form" lists its page images in order ({"name": "CP1218A", "pages": 3}) and, when DocProd's SETRCPTB overflows
the form, "overflow": {"per": records per copy, "first": records on the first image, "image": the image that repeats, or
none when the whole form repeats}. The designer counts the schedule's records and prints the copies DocProd would.
Fields whose rule this doesn't model are listed in output/wip-forms/field-rules-unresolved.csv.
"""
import csv
import json
import os
import re
import sys
from collections import Counter, defaultdict

POC = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from wip_cdm_coverage import COVERAGE_COLUMN, COVERAGE_CLASS, EXPIRED  # noqa: E402

FIELDS = os.path.join(POC, "output", "wip-forms", "policy-fields.csv")
CONVERSION = os.path.join(POC, "output", "wip-forms", "conversion.csv")
MSTRRES = r"C:\src\FaCT-DocProd-Development\mstrres\MOEC0"
FORMS = os.path.join(MSTRRES, "FORMS")
SETRCPTB = os.path.join(MSTRRES, "DEFLIB", "setrcptb.dat")
OUT = os.path.join(POC, "FaCT.DocDesigner.POC", "Legacy", "wip-field-rules.json")
UNRESOLVED = os.path.join(POC, "output", "wip-forms", "field-rules-unresolved.csv")

SCALARS = {
    "policy.number": "policyNumber", "policy.effectiveDate": "effectiveDate", "policy.expirationDate": "expirationDate",
    "transaction.effectiveDate": "transactionEffectiveDate", "policy.agentPolicyNumber": "agentPolicyNumber",
    "policy.company.name": "companyName", "insured.name": "insuredName", "insured.nameLine2": "insuredNameLine2",
    "insured.dba": "insuredDba", "insured.cityState": "insuredCityState", "insured.zip": "insuredZip",
    "agent.number": "agentNumber", "agent.name": "agentName", "transaction.changeNumber": "changeNumber",
    "transaction.premiumChange": "premiumChange",
}
DAL_SCALARS = {"Insured_Address_LongName": "insuredName", "Insured_Name_30": "insuredName", "ENDT_EFF_DATE": "transactionEffectiveDate",
               "AGENT_POLNUM": "agentPolicyNumber"}
DATE_KINDS = {"effectiveDate", "expirationDate", "transactionEffectiveDate"}

# ASBYCPL1 columns a DocProd filter can test, and the CDM coverage property holding them
FILTER_COLUMN = {"BYAGTX": "insuranceLineCode", "BYAOTX": "code", "BYBRNB": "riskLocationNumber", "BYEGNB": "riskSubLocationNumber",
                 "BYC0NB": "coverageSequence", "BYNDTX": "classCode", "BYALCD": "specialClassCode", "BYANCD": "ordinaryPayrollLimitationDays",
                 "BYI2TX": "businessIncomeOptionCode", "BYC2ST": "valuationCode", "BYBCCD": "state", "BYUSIN13": "utilityServicesPowerSupply",
                 "BYUSIN14": "utilityServicesWaterSupply", "BYUSIN15": "utilityServicesCommunicationSupply",
                 "BYUSIN18": "utilityServicesWastewaterRemoval"}
BOOL_PROPS = {"utilityServicesPowerSupply", "utilityServicesWaterSupply", "utilityServicesCommunicationSupply", "utilityServicesWastewaterRemoval",
              "utilityServicesPowerOverheadTransmissionLines", "utilityServicesCommunicationOverheadTransmissionLines", "isExcluded"}


def code(value):
    return value.strip().rstrip("_").strip()


def values(raw):
    raw = raw.strip()
    if raw.startswith("(") and raw.endswith(")"):
        return [code(v) for v in raw[1:-1].split(",") if v.strip()]
    return [code(raw)]


def parse_source(source):
    """'@GETRECSUSED,X,OVX/TBLOFF,ASBYCPL1,BYAGTX,CF,BYAOTX,(A,B) data' -> (table, [(column, raw value)], data)."""
    source = source.strip()
    for prefix in ("move_it ", "movenum ", "movedate "):
        if source.startswith(prefix):
            source = source[len(prefix):]
    spec, _, data = source.partition(" ")
    if "/" in spec and spec.startswith("@"):
        spec = spec.split("/", 1)[1]
    spec = spec.split("|")[0]
    tokens = re.findall(r"\([^)]*\)|[^,]+", spec)
    if len(tokens) < 2 or tokens[0] != "TBLOFF":
        return None, [], data.strip()
    pairs = [(tokens[i], tokens[i + 1]) for i in range(2, len(tokens) - 1, 2)]
    return tokens[1], pairs, data.strip()


def number_format(fmt):
    """movenum '9.0,11.0,C,$,L' -> {'decimals': 0, 'commas': True, 'dollar': True}."""
    parts = [p.strip() for p in fmt.split(",")]
    out = {"type": "number", "decimals": 0, "commas": "C" in parts, "dollar": "$" in parts}
    if len(parts) > 1 and "." in parts[1]:
        out["decimals"] = int(parts[1].split(".")[1] or 0)
    return out


def date_format(length):
    length = int(length or 10)
    return {"type": "date", "pattern": "MMMM d, yyyy" if length >= 14 else "MM/dd/yy" if length == 8 else "MM/dd/yyyy"}


def value_format(r):
    if r["Method"].lower() == "movenum" and r["Format"]:
        return number_format(r["Format"])
    if r["Method"].lower() == "movedate" or r["Format"].startswith("3002."):
        return date_format(r["Length"])
    if "U" in [p.strip() for p in r["Format"].split(",")]:
        return {"type": "upper"}
    return None


def printif_table(data):
    """'1A=C.1.:1B=C.3.' -> {'1A': 'C.1.', ...}; a bare 'X' -> {'*': 'X'}."""
    data = data.strip()
    if not data:
        return None
    if "=" not in data:
        return {"*": data}
    out = {}
    for part in data.split(":"):
        key, _, text = part.partition("=")
        if key.strip() or text.strip():
            out[key.strip() or "*"] = text.strip()
    return out


def coverage_rule(r, pairs, data):
    codes, lines, where = [], [], {}
    for col, raw in pairs:
        if "<<" in raw or "{" in raw:
            continue  # correlated to another row's value: row N already is that row
        prop = FILTER_COLUMN.get(col)
        if col == "BYAOTX":
            codes = values(raw)
        elif col == "BYAGTX":
            lines = values(raw)
        elif col == "BYPMTX":
            where["coverageTypeCode|provisionCode"] = values(raw)
        elif prop:
            vals = values(raw)
            negate = raw.startswith("~")
            if prop in BOOL_PROPS:
                where[prop] = [v.lstrip("~").upper() == "Y" for v in vals] if not negate else [False]
            else:
                where[prop] = [v.lstrip("~") for v in vals] if not negate else None
                if negate:
                    where.pop(prop)
        # other columns: DocProd-only filters with no CDM equivalent; the rule is looser
    if not codes and r["CoverageCode"] and not r["CoverageCode"].startswith("<<"):
        codes = values(r["CoverageCode"].split(" ")[0])
    if r["Edition"].startswith("CP1545") and (not codes or any(c.startswith("<<") for c in codes)):
        codes = ["BUSINC", "EXPBI", "EE"]
    cls = next((COVERAGE_CLASS.get(c) for c in codes if COVERAGE_CLASS.get(c)), None)
    column = r["Column"]
    prop = (COVERAGE_COLUMN.get((cls, column)) if cls else None) or COVERAGE_COLUMN.get(column)
    if column == "BYPMTX":
        prop = "provisionCode" if "LPINFO" in codes else "coverageTypeCode"
    if not prop:
        return None
    rule = {"kind": "coverage", "codes": codes, "prop": prop}
    if lines:
        rule["lines"] = lines
    if where:
        rule["where"] = where
    if r["Method"].lower() == "printif":
        table = printif_table(data)
        if table:
            rule["mark"] = table
    return rule


def interest_codes(pairs):
    for col, raw in pairs:
        if col == "USE0CODE" and "<<" not in raw:
            return values(raw)
    return []


def rule_for(r):
    path, method, table, column = r["ProposedPath"], r["Method"].lower(), r["Table"], r["Column"]
    src_table, pairs, data = parse_source(r["Source"])
    dal = r["DalFunction"]

    if dal in DAL_SCALARS:
        return {"kind": "scalar", "value": DAL_SCALARS[dal]}
    if path in SCALARS:
        rule = {"kind": "scalar", "value": SCALARS[path]}
        if SCALARS[path] == "insuredName" and r["Length"] and int(r["Length"]) < 45:
            rule["max"] = int(r["Length"])
        return rule
    if path == "insured.addressLines[]" or (method == "cussetaddr" and src_table in ("PMSP0200", None) and table in ("PMSP0200", "")
                                             and "DESC0LINE1" not in r["Source"]):
        return {"kind": "scalar", "value": "insuredAddressBlock"}
    if path == "agent.addressLines[]":
        return {"kind": "scalar", "value": "agentAddressBlock"}

    if src_table == "ASBBCPL1" and column == "BBUSVA5":
        return {"kind": "coverage", "codes": ["LIAB"], "lines": ["CA", "FA"], "prop": "limit"}

    if path.startswith("coverages[]") and not (method == "concat" and r["CoverageCode"].startswith("LPINFO")) \
            or (src_table == "ASBYCPL1" or table == "ASBYCPL1") and not (method == "concat" and r["CoverageCode"].startswith("LPINFO")):
        return coverage_rule(r, pairs, data)

    if src_table in ("PMSP1200", "MOE12AT", "PMSP12AT") or path.startswith("additionalInterests") or (
            src_table == "ASBYCPL1" and method == "concat" and "BYAL3" in data and r["CoverageCode"].startswith("LPINFO")) or (
            method == "cussetaddr" and "DESC0LINE1" in data):
        codes = interest_codes(pairs)
        if method in ("cussetaddr", "concat") and ("DESC0LINE1" in data or method == "cussetaddr"):
            return {"kind": "interest", "useCodes": codes, "prop": "addressBlock"}
        if method == "printif" and column == "USE0CODE":
            table_ = printif_table(data)
            return {"kind": "interestMark", "useCodes": codes, "mark": table_} if table_ else None
        prop = {"RLOCNUM": "riskLocationNumber", "RSUBLOCNUM": "riskSubLocationNumber", "LOANNUM": "loanNumber",
                "ENDTIND": "isSubjectOfCurrentEndorsement"}.get(column)
        if method == "concat" and "BYAL36TXT" in data:
            prop = "propertyDescriptionLine1"
        elif method == "concat" and "BYAL3WTXT" in data:
            prop = "propertyDescriptionLine2"
        if prop:
            rule = {"kind": "interest", "useCodes": codes, "prop": prop}
            if prop == "isSubjectOfCurrentEndorsement":
                rule["mark"] = {"*": "*"}
            return rule
        return None

    if src_table == "ASBVCPL1" or table == "ASBVCPL1":
        second = r["Source"].split("|")
        codes = []
        if len(second) > 1:
            _, pairs2, _ = parse_source(second[1].replace("@", ""))
            codes = next((values(v) for c, v in pairs2 if c == "BYAOTX"), [])
        if column == "BVEFTX":
            return {"kind": "building", "codes": codes, "prop": "description"}
        if column == "BVEGNB":
            return {"kind": "building", "codes": codes, "prop": "number"}
        return None

    if src_table == "ASBZCPL1" or table == "ASBZCPL1":
        codes = next((values(v) for c, v in pairs if c == "BZAOTX"), [])
        if "PEAK" in codes:
            return {"kind": "coverage", "codes": ["PEAK"], "prop": "coveredPropertyDescription"}
        if "WTRCFT" in codes:
            return {"kind": "coverage", "codes": ["WTRCFT"], "prop": "description"}
        item = next((values(v)[0] for c, v in pairs if c == "BZPBTX"), None)
        if "INSADD" in codes and item:
            return {"kind": "scheduledItem", "codes": ["INSADD"], "itemCode": item,
                    "part": {"BZPCTX": 0, "BZPDTX": 1, "BZR1TX": 2, "BZR2TX": 3}.get(column, 0)}
        return None

    if src_table in ("ASBECPL1", "ASBUCPL1") or table in ("ASBECPL1", "ASBUCPL1", "ASB5CPL1"):
        form = next((values(v)[0] for c, v in pairs if c == "BEB8NB"), r["Edition"].split("-")[0])
        prop = "riskSubLocationNumber" if column.endswith("EGNB") else "riskLocationNumber"
        return {"kind": "formLocation", "formCode": form, "prop": prop}

    if src_table == "BASPEZCP" or table == "BASPEZCP":
        form = next((values(v)[0] for c, v in pairs if c == "EZDATAID"), r["Edition"].split("-")[0])
        slot = column
        meta = {"EZRSKLOC": "riskLocationNumber", "EZSUBLOC": "riskSubLocationNumber", "EZUNIT": "insuredAssetNumber",
                "EZINSLNE": "insuranceLineCode", "EZFORMLN": "formSequenceNumber"}
        return {"kind": "ez", "formCode": form, **({"prop": meta[slot]} if slot in meta else {"slot": slot})}

    if path in ("(composed)",) or method in ("mk_hard", "dal"):
        m = (re.search(r'Return\("([^"]*<<[^"]*)"\)', r["Source"]) or re.search(r"(<<[^ ]*>>.*)$", r["Source"])
             or re.fullmatch(r"\s*(\{[^}]+\}.*)", r["Source"]))
        if m:
            return {"kind": "template", "text": m.group(1)}
    return None


def main():
    rows = [r for r in csv.DictReader(open(FIELDS, encoding="utf-8"))
            if r["Edition"].rsplit("-", 1)[0] not in EXPIRED and r["FormCode"] not in EXPIRED]
    rules = defaultdict(dict)
    unresolved = []
    kinds = Counter()
    group = []  # an address block's fields: the CusSetAddr field and the one-line fields DocProd continues it into
    for r in rows:
        method = r["Method"].lower()
        # CusSetAddr (DocProd POINTLIB PNTDDT.C): format F loads the address and prints its first line, each N field after it
        # prints the next non-blank line; a source on an N field is ignored.
        if method == "cussetaddr" and r["Format"].strip().upper().startswith("N") and group and group[0][0] == (r["Edition"], r["Image"]):
            continuation = dict(group[0][2], line=len(group))
            group.append((r["Edition"], r["Field"], continuation))
            rules[r["Edition"]][r["Field"]] = continuation
            for _, _, rule in group:
                rule["of"] = len(group)
            kinds[continuation["kind"]] += 1
            continue
        group = []
        if r["ProposedPath"] in ("(continuation)", "(page numbering)") and not (method == "cussetaddr" and "DESC0LINE1" in r["Source"]) \
                or not r["Field"]:
            continue
        if re.sub(r"[^A-Z]", "", r["Field"].upper()) == "CONTMSG":
            continue  # reads the record after the page's last row: DocProd prints it only when the schedule overflows
        rule = rule_for(r)
        if rule is None:
            unresolved.append(r)
            continue
        fmt = value_format(r)
        if fmt and "mark" not in rule:
            rule["fmt"] = fmt
        if r["Row"].isdigit():
            rule["row"] = int(r["Row"])
        if r["Length"].isdigit():
            rule["length"] = int(r["Length"])
        if rule.get("prop") == "addressBlock" or rule.get("value") in ("insuredAddressBlock", "agentAddressBlock"):
            rule["line"] = 0
            group = [((r["Edition"], r["Image"]), r["Field"], rule)]
        overflow = re.search(r"@GETRECSUSED,[^,]+,([^/\s]+)/", r["Source"])
        if overflow:
            rule["schedule"] = overflow.group(1)
        kinds[rule["kind"]] += 1
        rules[r["Edition"]][r["Field"]] = rule

    # Rows that read the schedule through variables (<<LOC10>>) belong to it too.
    for fields in rules.values():
        symbols = {rule["schedule"] for rule in fields.values() if rule.get("schedule")}
        if len(symbols) == 1:
            only = next(iter(symbols))
            for rule in fields.values():
                if "row" in rule and "schedule" not in rule and rule["kind"] != "scalar":
                    rule["schedule"] = only

    layouts = form_layouts(rules)

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as fh:
        json.dump({ed: {**({"$form": layouts[ed]} if ed in layouts else {}), **dict(sorted(f.items()))}
                   for ed, f in sorted(rules.items())}, fh, indent=1, sort_keys=False)
        fh.write("\n")
    with open(UNRESOLVED, "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=["Edition", "Field", "ProposedPath", "Method", "Table", "Column", "Source"])
        w.writeheader()
        for r in unresolved:
            w.writerow({k: r[k] for k in w.fieldnames})
    print(f"{sum(kinds.values())} field rules on {len(rules)} editions: {dict(kinds)}")
    overflowing = Counter(("image" if l["overflow"].get("image") else "form") for l in layouts.values() if "overflow" in l)
    print(f"overflow (DocProd SETRCPTB): {dict(overflowing)}; editions with a schedule DocProd never overflows: "
          f"{sorted(ed for ed, f in rules.items() if any(r.get('schedule') for r in f.values()) and 'overflow' not in layouts.get(ed, {}))}")
    print(f"unresolved: {len(unresolved)} -> {os.path.relpath(UNRESOLVED, POC)}")


def form_layouts(rules):
    """Each edition's page images (FORM.DAT order, pages from the FAP's H records) and its DocProd overflow (SETRCPTB)."""
    conversion = {r["Name"]: r for r in csv.DictReader(open(CONVERSION, encoding="utf-8"))}
    faps = {f.lower(): os.path.join(FORMS, f) for f in os.listdir(FORMS)}

    def pages(image):
        path = faps.get(image.lower() + ".fap")
        return sum(1 for line in open(path, encoding="latin-1") if line.startswith("H,")) if path else 0

    # ;MOE;LOB;FORM EDIT;IMAGE;...;SEARCH MASK;OCCURRENCE FLAG;RECORDS PER OVERFLOW;RECORDS ON FIRST IMAGE;COPIES;...
    # An occurrence flag of 1 with a search mask is DocProd overflow: the image (or with no image, the form) repeats for the
    # records the mask counts, so many per copy, after so many on the first image (Documaker rp_book "Using forced overflow").
    overflow = {}
    for line in open(SETRCPTB, encoding="latin-1"):
        c = line.rstrip("\n").split(";")
        if not line.startswith(";MOE;") or len(c) < 12 or not c[7].strip() or c[8].split(",")[0].strip() != "1":
            continue
        edition = re.sub(r"\s+", "-", c[3].strip())
        spec = {"per": int(c[9] or 0), "first": int(c[10] or 0)}
        if c[4].strip():
            spec["image"] = c[4].strip()
        # an image-level entry says more than a form-level one
        if edition not in overflow or ("image" in spec and "image" not in overflow[edition]):
            overflow[edition] = spec

    layouts = {}
    for edition, fields in rules.items():
        images = conversion.get(edition, {}).get("Images", "").split()
        layout = {"images": [{"name": image, "pages": pages(image)} for image in images]}
        if edition in overflow and any(rule.get("schedule") for rule in fields.values()):
            layout["overflow"] = overflow[edition]
        layouts[edition] = layout
    return layouts


if __name__ == "__main__":
    main()
