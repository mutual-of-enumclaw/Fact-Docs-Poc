"""How far the Common Data Model (MoE.CommonDataModel, fact-commercial-api) can fill the policy data on the WIP forms.

    python tools/wip_cdm_coverage.py [--cdm <MoE.Commercial.CommonDataModel folder>]

Reads output/wip-forms/policy-fields.csv (tools/list_wip_policy_data.py) and maps each proposed model path to where the
CDM holds it (CDM_MAP below: the CDM path in its JSON shape, with "$type" picking a subclass out of a list), or says it
doesn't. Coverage rows (ASBYCPL1) map by coverage code and DocProd column (COVERAGE_CLASS / COVERAGE_COLUMN), or by the
CommonAuto{CODE}Coverage class for the auto coverages the CDM already had. Fields DocProd never fills (noopfunc with no rule)
and the expired forms (EXPIRED) are not CDM gaps. Writes output/wip-forms/cdm-mapping.csv (per model path) and cdm-coverage.csv (per edition), and prints a summary.
"""
import argparse
import csv
import os
import re
from collections import defaultdict

POC = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(POC, "output", "wip-forms")
CDM_ROOT = r"C:\src\fact-commercial-api\MoE.Commercial.CommonDataModel"

# Forms DocProd no longer attaches (effective dates passed or never triggered); their editions are not mapped.
EXPIRED = {"DENTSTDEC", "EF0450", "EF1415", "EF1415A", "FARMMAILERPAGEC4D.3", "FP0428", "FQUOTEPAGE1", "FQUOTEPAGE1.1", "FUNERLDEC",
           "GLDECPAGE4", "GLDECPAGE4.1", "GLDECPAGE5", "GLDECPAGE5.1", "IM7506", "IM7506B", "IM7902", "IM7902A", "IM7902B", "IM7902C",
           "IM7903", "MC1690B", "MCS90B", "MCS90C", "VETDEC"}

INSURED = "parties[$type=InsuredParty]"
AGENCY = "parties[$type=AgencyParty]"
INTEREST = "parties[$type=AdditionalInterestsParty][]"

# proposed model path -> (status, CDM path, note). status: yes / partial / no
CDM_MAP = {
    "policy.number": ("yes", "number", "Check the format: DocProd prints symbol + number + module (e.g. CPP 0123456 00); Policy.Code holds the symbol"),
    "policy.effectiveDate": ("yes", "effectiveDate", ""),
    "policy.expirationDate": ("yes", "expirationDate", ""),
    "policy.company.name": ("yes", "parties[$type=InsuranceCompanyParty].fullName", ""),
    "policy.agentPolicyNumber": ("yes", "agentPolicyNumber", "A + agency code + C/F, as GENERAL.DAL AGENT_POLNUM builds it"),
    "transaction.effectiveDate": ("yes", "transactionEffectiveDate", ""),
    "transaction.changeNumber": ("yes", "amendments[last].number", ""),
    "transaction.premiumChange": ("yes", "amendments[last].netPremium", "Additional vs return is the sign"),
    "insured.name": ("yes", f"{INSURED}.fullName", ""),
    "insured.nameLine2": ("yes", f"{INSURED}.nameLine2", "PMSP0200.FILLR3"),
    "insured.dba": ("yes", f"{INSURED}.dba", "BASCLT0100.DBA (same change as FACT-6013)"),
    "insured.addressLines[]": ("yes", f"{INSURED}.address[0].addressLine / extendedAddressLine", ""),
    "insured.cityState": ("yes", f"{INSURED}.address[0].city + state", ""),
    "insured.zip": ("yes", f"{INSURED}.address[0].zipCode", ""),
    "agent.number": ("yes", f"{AGENCY}.agencyCode", ""),
    "agent.name": ("yes", f"{AGENCY}.fullName", ""),
    "agent.addressLines[]": ("yes", f"{AGENCY}.address[0]", ""),
    "additionalInterests[].addressLines[]": ("yes", f"{INTEREST}.name / address[0]", ""),
    "additionalInterests[].premisesNumber": ("yes", f"{INTEREST}.riskLocationNumber", "PMSP1200AT RLOCNUM"),
    "additionalInterests[].buildingNumber": ("yes", f"{INTEREST}.riskSubLocationNumber", "PMSP1200AT RSUBLOCNUM"),
    "additionalInterests[].useCode": ("yes", f"{INTEREST}.interestCode", "Different code list than MOE12AT USE0CODE (1A, 1B...)"),
    "additionalInterests[].endorsementIndicator": ("yes", f"{INTEREST}.isSubjectOfCurrentEndorsement", "MOEJDT2 EN_Check_* date rule"),
    "additionalInterests[]": ("yes", f"{INTEREST} (name / address[0] / propertyDescriptionLine1-2)", "MOE12AT = PMSP1200 + PMSP12AT + CF LPINFO coverage"),
    "drivers[].name": ("yes", "parties[$type=DriverParty][].fullName", "Excluded drivers: DriverParty.exludedCode"),
    "locations[].premisesNumber": ("yes", "locations[].number", "ASBUCPP"),
    "locations[].buildingNumber": ("yes", "locations[].subLocations[].number", "ASBVCPP"),
    "coveredProperty[].description": ("yes", "locations[].subLocations[].description", "ASBVCPP BVEFTX"),
    "ezCapture[].text": ("yes", "dataCaptureEntries[formCode=...].values[<BASPEZCP column>]", "BASPEZCAP (DocProd extract BASPEZCP)"),
}

# DocProd source (table, column) -> CDM path, where the source says more than the proposed model path does
SOURCE_MAP = {
    ("ASBECPL1", "BEBRNB"): ("yes", "forms[].riskLocationNumber", "Premises the form is attached to"),
    ("ASBECPL1", "BEEGNB"): ("yes", "forms[].riskSubLocationNumber", "Building the form is attached to"),
    ("ASBUCPL1", "BUBRNB"): ("yes", "locations[].number", ""),
    ("ASBVCPL1", "BVEGNB"): ("yes", "locations[].subLocations[].number", ""),
    ("ASBVCPL1", "BVEFTX"): ("yes", "locations[].subLocations[].description", ""),
    ("MOE12AT", "RLOCNUM"): ("yes", f"{INTEREST}.riskLocationNumber", ""),
    ("MOE12AT", "RSUBLOCNUM"): ("yes", f"{INTEREST}.riskSubLocationNumber", ""),
    ("MOE12AT", "ENDTIND"): ("yes", f"{INTEREST}.isSubjectOfCurrentEndorsement", ""),
    ("MOE12AT", "USE0CODE"): ("yes", f"{INTEREST}.interestCode", ""),
    ("", "USE0CODE"): ("yes", f"{INTEREST}.interestCode", "printif on the interest use code"),
    ("ASBBCPL1", "BBUSVA5"): ("yes", "lines[].coverages[$type=CommonAutoLIABCoverage].limit", "Line-level liability limit"),
}

# coverage code -> CDM class holding its schedule (fact-commercial-api feat/cdm-wip-form-data)
COVERAGE_CLASS = {
    "PEAK": "CommercialFirePEAKCoverage", "SPLCLS": "CommercialFireSPLCLSCoverage", "BUSINC": "CommonBusinessIncomeCoverage",
    "EXPBI": "CommonBusinessIncomeCoverage", "EE": "CommonBusinessIncomeCoverage", "PERS": "CommonPropertyCoverage",
    "PPO": "CommonPropertyCoverage", "FIRE-P": "CommonPropertyCoverage", "STOCK": "CommonPropertyCoverage",
    "GLASS": "CommercialFireGLASSCoverage", "BR____": "CommonPropertyCoverage", "LPINFO": "CommercialFireLPINFOCoverage",
    "PREMOP": "CommonPREMOPCoverage", "PRODWD": "GeneralLiabilityPRODWDCoverage", "WTRCFT": "CommonWTRCFTCoverage",
    "REPO": "CommonAutoREPOCoverage", "REPOCM": "CommonAutoREPOCMCoverage", "REPOCO": "CommonAutoREPOCOCoverage",
    "REG-L": "CommonAutoRegistrationPlatesCoverage", "REG-MP": "CommonAutoRegistrationPlatesCoverage",
    "REGPIP": "CommonAutoRegistrationPlatesCoverage", "REG-UM": "CommonAutoRegistrationPlatesCoverage",
    "REG-UN": "CommonAutoRegistrationPlatesCoverage",
}

# ASBYCPL1 column -> CDM coverage property; (class, column) entries override the default for that class
COVERAGE_COLUMN = {
    "BYBRNB": "riskLocationNumber", "BYEGNB": "riskSubLocationNumber", "BYC0NB": "coverageSequence", "BYA3VA": "premium",
    "BYAOTX": "code", "BYAGVA": "limit", "BYAMCD": "causeOfLoss", "BYAKCD": "coinsurance", "BYA5DT": "fromDate", "BYA6DT": "toDate",
    "BYANCD": "ordinaryPayrollLimitationDays", "BYUSVA3": "utilityServicesLimit", "BYUSIN14": "utilityServicesWaterSupply",
    "BYUSIN18": "utilityServicesWastewaterRemoval", "BYNDTX": "classCode", "BYKKTX": "classDescription",
    "BYUSFT8": "participationPercentage", "BYA5VA": "limit", "BYAYPC": "rate", "BYAEPC": "rate", "BYB5PC": "rate",
    "BYPNTX": "deductible", "BYUSFT3": "userFactor3", "BYUSFT4": "userFactor4", "BYUSVA4": "limit", "BYBLNB": "lengthInches",
    "BYUSNB4": "widthInches",
    ("CommercialFireSPLCLSCoverage", "BYALCD"): "specialClassCode",
    ("CommonBusinessIncomeCoverage", "BYUSCD5"): "monthlyLimitOfLossPayment",
    ("CommonBusinessIncomeCoverage", "BYUSIN16"): "utilityServicesPowerOverheadTransmissionLines",
    ("CommonBusinessIncomeCoverage", "BYUSIN17"): "utilityServicesCommunicationOverheadTransmissionLines",
    ("CommercialFireGLASSCoverage", "BYUSIN16"): "glassTypeDescription",
    ("CommercialFireGLASSCoverage", "BYUSIN17"): "isExcluded",
    ("GeneralLiabilityPRODWDCoverage", "BYUSCD5"): "deductible",
    ("CommonAutoREPOCoverage", "BYUSNB3"): "estimatedNumberOfRepossessions",
    ("CommonAutoREPOCoverage", "BYUSVA5"): "minimumPremium",
    ("CommercialFireLPINFOCoverage", ""): "descriptionLine1 / descriptionLine2",
}


def cdm_coverage_classes():
    """CDM coverage class -> its properties ('CommonAutoREPOCoverage' -> {'MinimumPremium', 'Limit', ...})."""
    classes = {}
    for root, _, files in os.walk(CDM_ROOT):
        if re.search(r"\\(bin|obj)\\?", root):
            continue
        for f in files:
            if f.endswith("Coverage.cs"):
                text = open(os.path.join(root, f), encoding="utf-8-sig", errors="replace").read()
                m = re.search(r"class (\w+)\s*:\s*[\w.]*Coverage\b", text)
                if m:
                    classes[m.group(1)] = set(re.findall(r"public [\w?<>]+ (\w+) \{ get", text))
    return classes


def cdm_class_names():
    """Every class declared in the CDM folder."""
    names = set()
    for root, _, files in os.walk(CDM_ROOT):
        if re.search(r"\\(bin|obj)\\?", root):
            continue
        for f in files:
            if f.endswith(".cs"):
                names.update(re.findall(r"class (\w+)", open(os.path.join(root, f), encoding="utf-8-sig", errors="replace").read()))
    return names


# coverage row column (model path leaf) -> CDM coverage property
COVERAGE_PROPS = {"limit": "Limit", "deductible": "Deductible", "premium": "Premium", "premisesNumber": "RiskLocationNumber",
                  "buildingNumber": "RiskSubLocationNumber"}


def coverage_status(path, code, classes, column="", edition="", cdm_classes=frozenset()):
    raw = [c.strip() for c in code.split(" ")[0].split(",") if c.strip()]  # drop the DocProd format text after the code
    if raw and raw[0].startswith("<<") and edition.startswith("CP1545"):
        raw = ["BUSINC", "EXPBI", "EE"]  # CP 15 45 walks the BUSINC / EXPBI / EE rows (P1545G)
    known = [c for c in raw if COVERAGE_CLASS.get(c) in cdm_classes]
    if known:
        cls = COVERAGE_CLASS[known[0]]
        prop = COVERAGE_COLUMN.get((cls, column)) or COVERAGE_COLUMN.get(column)
        if prop:
            return "yes", f"lines[].coverages[$type={cls}].{prop}", ""
    leaf = path.split(".")[-1]
    codes = [c.replace("-", "") for c in raw]
    if not codes:
        return "no", "", "Coverage row without a coverage code: no CDM coverage to read it from"
    found = [c for c in codes if any(k in classes for k in (f"CommonAuto{c}Coverage", f"CommercialAuto{c}Coverage"))]
    if not found:
        return "no", "", f"No CDM coverage class for {', '.join(codes)} (the CDM's coverages are almost all Commercial Auto)"
    prop = COVERAGE_PROPS.get(leaf)
    has = prop and any(prop in classes.get(f"CommonAuto{c}Coverage", set()) | {"Premium", "RiskLocationNumber", "RiskSubLocationNumber"}
                       for c in found)
    target = f"lines[].coverages[$type=CommonAuto{found[0]}Coverage].{prop[0].lower() + prop[1:] if prop else leaf}"
    return ("yes", target, "") if has else ("no", "", f"CommonAuto{found[0]}Coverage has no {leaf}")


def main():
    global CDM_ROOT
    ap = argparse.ArgumentParser()
    ap.add_argument("--cdm", default=CDM_ROOT, help="MoE.Commercial.CommonDataModel folder to check against")
    CDM_ROOT = ap.parse_args().cdm
    fields = [f for f in csv.DictReader(open(os.path.join(OUT, "policy-fields.csv"), encoding="utf-8"))
              if f["Edition"].rsplit("-", 1)[0] not in EXPIRED and f["FormCode"] not in EXPIRED]
    classes = cdm_coverage_classes()
    cdm_classes = frozenset(cdm_class_names())
    per_path = defaultdict(lambda: {"fields": 0, "editions": set(), "status": "", "cdm": "", "note": ""})
    per_edition = defaultdict(lambda: defaultdict(int))
    missing = defaultdict(lambda: {"fields": 0, "editions": set(), "names": set(), "note": ""})
    for f in fields:
        path = f["ProposedPath"]
        source_key = (f["Table"], f["Column"])
        if path.startswith("("):
            status, cdm, note = "n/a", "", "DocProd plumbing: intermediate variable / composed value / continuation line"
        elif f["Method"] == "noopfunc" and not f["Source"].strip() and not f["Table"]:
            status, cdm, note = "n/a", "", "DocProd has no rule for it (noopfunc): printed blank or as overflow of another field"
        elif source_key in SOURCE_MAP and not (f["Table"] == "" and f["Method"] != "printif"):
            status, cdm, note = SOURCE_MAP[source_key]
        elif path.startswith("coverages[]") or f["Table"] == "ASBYCPL1":
            status, cdm, note = coverage_status(path, f["CoverageCode"], classes, f["Column"], f["Edition"], cdm_classes)
        elif path in CDM_MAP:
            status, cdm, note = CDM_MAP[path]
        else:
            status, cdm, note = "no", "", "Not classified" if not path else "Not in the CDM"
        key = (path or f"(unclassified) {f['Table']}.{f['Column']}", status, cdm)
        p = per_path[key]
        p["fields"] += 1
        p["editions"].add(f["Edition"])
        p["note"] = p["note"] or note
        per_edition[f["Edition"]][status] += 1
        if status in ("no", "partial"):
            # one data element the CDM would need: the model path, for which coverage, from which DocProd source
            code = f["CoverageCode"].split(" ")[0] if path.startswith("coverages[]") else ""
            code = "(set per row)" if code.startswith("<<") else code
            element = (status, path or "(unclassified)", code,
                       f"DAL {f['DalFunction']}" if f["DalFunction"] else f"{f['Table'] or '-'}.{f['Column'] or '-'}")
            m = missing[element]
            m["fields"] += 1
            m["editions"].add(f["Edition"])
            m["names"].add(re.sub(r"\d+$", "#", f["Field"]))
            m["note"] = m["note"] or note

    rows = [{"ProposedPath": k[0], "CdmStatus": k[1], "CdmPath": k[2], "Fields": v["fields"], "Editions": len(v["editions"]), "Note": v["note"]}
            for k, v in sorted(per_path.items(), key=lambda kv: ({"yes": 0, "partial": 1, "no": 2, "n/a": 3}[kv[0][1]], -kv[1]["fields"]))]
    with open(os.path.join(OUT, "cdm-mapping.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=list(rows[0]))
        w.writeheader()
        w.writerows(rows)

    ed_rows = []
    for ed, counts in sorted(per_edition.items()):
        data = counts["yes"] + counts["partial"] + counts["no"]
        ed_rows.append({"Edition": ed, "PolicyFields": data, "Yes": counts["yes"], "Partial": counts["partial"], "No": counts["no"],
                        "Plumbing": counts["n/a"], "FullyFromCdm": "Y" if data and counts["no"] == 0 and counts["partial"] == 0 else ""})
    with open(os.path.join(OUT, "cdm-coverage.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=list(ed_rows[0]))
        w.writeheader()
        w.writerows(ed_rows)

    total = defaultdict(int)
    for r in rows:
        total[r["CdmStatus"]] += r["Fields"]

    miss_rows = [{"Status": k[0], "ProposedPath": k[1], "CoverageCode": k[2], "DocProdSource": k[3], "Fields": v["fields"],
                  "Editions": len(v["editions"]), "FieldNames": " | ".join(sorted(v["names"]))[:300],
                  "EditionNames": " ".join(sorted(v["editions"])), "Note": v["note"]}
                 for k, v in sorted(missing.items(), key=lambda kv: (kv[0][0] != "no", kv[0][1], kv[0][2], kv[0][3]))]
    with open(os.path.join(OUT, "cdm-missing.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=["Status", "ProposedPath", "CoverageCode", "DocProdSource", "Fields", "Editions", "FieldNames",
                                           "EditionNames", "Note"])
        w.writeheader()
        w.writerows(miss_rows)
    print("missing data elements:", sum(1 for r in miss_rows if r["Status"] == "no"), "(+", sum(1 for r in miss_rows if r["Status"] == "partial"), "partial)")

    # summary: the data the CDM would need, by area and by coverage code
    no = [r for r in miss_rows if r["Status"] == "no"]
    lines = ["# What the CDM is missing for the WIP forms", "",
             f"Policy fields the CDM can't fill: **{sum(r['Fields'] for r in no)}** on **{len({e for r in no for e in r['EditionNames'].split()})}** editions, "
             f"from **{len(no)}** distinct data elements (model path + coverage code + DocProd source). Partly covered: "
             f"{sum(r['Fields'] for r in miss_rows if r['Status'] == 'partial')} fields. Detail: cdm-missing.csv.", ""]
    areas = defaultdict(list)
    for r in no:
        areas[r["ProposedPath"].split(".")[0].split("[")[0]].append(r)
    for area, items in sorted(areas.items(), key=lambda kv: -sum(r["Fields"] for r in kv[1])):
        lines += [f"## {area} — {sum(r['Fields'] for r in items)} fields, {len(items)} data elements, "
                  f"{len({e for r in items for e in r['EditionNames'].split()})} editions", "",
                  "| model path | coverage code | DocProd source | fields | editions | field names |", "|---|---|---|---:|---:|---|"]
        lines += [f"| {r['ProposedPath']} | {r['CoverageCode']} | {r['DocProdSource']} | {r['Fields']} | {r['Editions']} | {r['FieldNames'][:80]} |"
                  for r in sorted(items, key=lambda r: (-r["Fields"]))]
        lines.append("")
    with open(os.path.join(OUT, "cdm-missing.md"), "w", encoding="utf-8") as fh:
        fh.write("\n".join(lines))
    print("fields by CDM status:", dict(total))
    print("editions fully filled from the CDM:", sum(1 for r in ed_rows if r["FullyFromCdm"]), "of", len(ed_rows))
    print("editions with no CDM gap except partial:", sum(1 for r in ed_rows if r["No"] == 0), "of", len(ed_rows))
    print("editions whose only policy data is the header (policy number / insured / dates) and all in CDM:",
          sum(1 for r in ed_rows if r["FullyFromCdm"] and r["PolicyFields"] <= 4))


if __name__ == "__main__":
    main()
