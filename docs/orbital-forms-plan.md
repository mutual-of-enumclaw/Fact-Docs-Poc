# Insurance forms from the Orbital schema: diagram and plan

Proposal: fill insurance forms (starting with the Washington commercial auto dec pages) from data in the **Orbital schema**, and render them with
the DocDesigner templates through DocGen's Chrome renderer, retiring **GhostDraft** and the **Commercial API CDM** for forms.

This page shows how forms are filled today, how they would be filled under the proposal, what the repos show about the data that's already in
place, and a phased plan. Findings are from `fact-docgen`, `fact-commercial-api` and `orbital-services` (`main`, Oct 21 2026).

## Today

```mermaid
flowchart LR
    DB2[("POINT / DB2<br/>PMSP0200, ASBxCPP, BASCLT…")]
    subgraph CAPI["fact-commercial-api"]
        REPO["PointRepository<br/>(SQL per entity)"]
        MAP["Data.Provider mappers<br/>Mapping/Db2/*"]
        CDM["CDM Policy<br/>MoE.CommonDataModel 1.2.33"]
        EP["GET api/policy/{n}/Complete"]
    end
    subgraph DG["fact-docgen"]
        SNAP["Policy snapshot<br/>(CDMPolicyView)"]
        BLD["~16 ServerXmlBuilders<br/>one per GhostDraft package/version"]
        GD["GhostDraft<br/>(.gd templates)"]
        BLEND["DocumentBlender → OnBase"]
    end
    DB2 --> REPO --> MAP --> CDM --> EP --> SNAP --> BLD -- "Server XML" --> GD -- "PDF per form" --> BLEND

    subgraph ORB["orbital-services (quoting)"]
        QS["Quote schema v1<br/>JSON Schema, 15 lines"]
        PACK["point-mapping-pack.json<br/>3,368 rows (generated)"]
        RATE["RatingResult<br/>PremiumSummary: line / unit / coverage"]
    end
    QS <-- "OrbitalToCommercialApiMapper /<br/>PointToOrbitalMapper" --> PACK
    PACK <-- "api/quotes, api/quotes/{id}" --> CAPI
```

- **Forms are filled from GhostDraft Server XML.** DocGen fetches the CDM policy from the Commercial API, and one builder per GhostDraft
  package turns it into that package's XML. The builders hold the presentation logic (wording choices, "is provided" flags, totals, formats
  such as `$63,000/ 5`).
- **The CDM → GhostDraft mapping lives in `fact-docgen`** (`MoE.Commercial.Documents.Generation.GhostDraft/Components/Serialization`). The
  Commercial API's `MoE.Commercial.GhostDraftDataModel` has no source left (only `bin`/`obj`).
- **Orbital never reads DB2.** It reads and writes POINT through the Commercial API's **quote** endpoints, mapped by the generated
  `Orbital.Pas.CommercialApi/Mapping/point-mapping-pack.json` (ADR-13: all POINT code is in `Orbital.Pas.CommercialApi`, to be deleted with
  POINT).
- The DocDesigner dec templates (`fact-docgen/templates/DA*-1224`) currently read the **GhostDraft Server XML as JSON**: 143 distinct fields
  across the six forms, under `Policy`, `Insured` and `MOEPolicyDecInfo`.

## Proposed

```mermaid
flowchart LR
    DB2[("POINT / DB2")]
    CAPI["fact-commercial-api<br/>(existing DB2 access)"]
    subgraph ORB["orbital-services"]
        MAPR["POINT → Orbital mapper<br/>(existing for quotes; extend to policies)"]
        DOC["Orbital policy document<br/>Quote schema v1 + premiums + policy/transaction envelope + forms schedule"]
        API["GET policy document<br/>by policy number / term / transaction (new)"]
    end
    subgraph FORMS["Forms (DocDesigner)"]
        FMAP["Form field mapping<br/>Orbital path → template field"]
        TPL["Templates: HTML + Liquid<br/>(bundles in custom-document-templates)"]
    end
    subgraph DG["fact-docgen"]
        RULES["Rule files<br/>formSystem: Html (new)"]
        CHR["ChromiumPdfRenderer + FormPagePrinter"]
        BLEND["DocumentBlender → OnBase<br/>(unchanged)"]
    end
    DB2 --> CAPI --> MAPR --> DOC --> API
    API --> CHR
    RULES --> CHR
    FMAP --> TPL --> CHR -- "PDF per form" --> BLEND
```

- One data model for every form: the Orbital schema, read once per policy transaction.
- The forms carry the mapping (template fields bound to Orbital paths) and their own layout, margins and page numbers.
- GhostDraft, the ServerXml builders and the CDM drop out of document generation. DocGen keeps choosing forms (rule files), rendering and
  assembling the packet.

## What's in place, and what isn't

The proposal assumes the form data and the DB2 connections are already in place. The repos show that most of the **risk data** is, but not
everything a dec page prints:

| Needed by forms | In place? | Where / evidence |
| --- | --- | --- |
| DB2 → Orbital connection | Yes, for **quotes** | Commercial API quote endpoints + `point-mapping-pack.json` (both directions) |
| Insured, agency, locations, vehicles (VIN, year, make, class, territory, cost new, garaging), drivers, coverages, limits, deductibles, symbols | Yes | `Orbital.Schemas/schemas/common/*`, `commercial-auto.schema.json` (also hired / non-owned basis and cost of hire) |
| Premiums by line, vehicle and coverage | Yes, but **beside** the quote | `Orbital.Domain/Rating/RatingResult` → `PremiumSummary` / `UnitPremiumSummary` / `CoveragePremiumSummary` |
| **Read a policy** by policy number / term / transaction | **No** | `QuotesController` reads quotes by GUID only; `Orbital.Pas` is "where Orbital's own policy service lands when it exists" |
| Policy number, transaction type and date (NB / RB / EN) | **No** | No such properties in the quote schema |
| Forms schedule (forms and editions attached) | **No** | Not in the quote schema; Orbital's product catalog has `cdm_forms` metadata only |
| Fees, taxes, surcharges, endorsement premium changes | **No** | Not in the quote schema |
| Field-by-field completeness for each form | **Unknown** | To be measured (phase 1) |

**Two different "CDMs":** in `fact-commercial-api`, the CDM is the policy data model (`MoE.CommonDataModel`). In `orbital-services`
(`docs/reference/MOE_Common_Data_Model_Reference.md`), "CDM" is a **product metadata catalog** (products, coverages, forms, rating
factors). The plan retires the first; the second may help (it lists forms).

## Plan

### Phase 0: Agree the forms contract (1 week)

**Status: drafted Oct 22 2026.** Decisions so far:

- **Orbital is the data source for forms.** GhostDraft and the Commercial API's CDM go away for documents.
- **The forms contract is the [Orbital policy document](../models/orbital-policy/orbital-policy.schema.json)**: the Orbital quote
  (`quote`, unchanged), Orbital's rating premium summary (`rating.premiumSummary`, unchanged), and an envelope for what Orbital doesn't carry
  yet. Every part is tagged with its source (`x-source`: `orbital:quote`, `orbital:rating`, `requested:ORB-n`, `config`).
- **The missing data is requested from the Orbital team:** [orbital-data-request.md](orbital-data-request.md), ORB-1 … ORB-10 (P1 for the WA
  dec pages: policy read and number, transaction, agency details, covered auto symbols, derived vehicle values, hired auto rates).
- **The POC uses mock data** in the contract's shape: [orbital-policy.sample.json](../models/orbital-policy/orbital-policy.sample.json), the
  WA test policy CPP 1039223 01 (validates against the contract and Orbital's commercial auto schema; premiums add up). When Orbital supplies
  the data, only the source changes.
- **Presentation logic lives in the templates** (Liquid filters and small calculated fields), not in a new builder.
- The earlier one-form model `models/commercial-auto-dec` (Oct 8) is superseded by the general contract.

Still open: the Orbital team's answers to the questions in the data request (policy service, stable ids, schema home).

### Phase 1: Map the dec page fields (1–2 weeks)

**Status: mapping complete Oct 22 2026; waiting on the Orbital team and the forms owner.** [wa-dec-pages-field-map.md](wa-dec-pages-field-map.md),
generated from [wa-dec-pages.map.json](../models/orbital-policy/mappings/wa-dec-pages.map.json):

- All 143 fields of the six WA dec pages are mapped (68 entries; every template path exactly once; none unmapped): 18 from the Orbital quote,
  24 from the rating premium summary, 6 derived, 17 waiting on requested data (ORB-1, ORB-4, ORB-5, ORB-9, ORB-10), 3 constant.
- Confidence: 56 high, 12 medium, 0 low. 12 entries are open: 8 for the Orbital / POINT team (mainly which coverages POINT adds into the dec
  premium totals), 4 for the forms owner (towing limit, split-limit wording, the hired auto factor).
- Checked three ways: the mock policy document reproduces all 37 printed values that have a value; every quote path was measured on Orbital's
  15 real auto quotes (228 vehicles); DocGen's 20 no_units variants match on symbols and limits.
- Settled from code: POINT coverage codes (incl. hyphenated drive-other-car codes `DOC-L`, `DOC-MP`, `DOC-UM`, `DOC-UN`), the PIP "or policy"
  switch (Oregon), garaging state, partner count, UIM limit attributes, drive-other-car limit fallbacks.
- New gaps found: hired auto rates (ORB-9) and form of business (ORB-10).
- Not covered by any test case yet: PIP, specified causes, hired auto physical damage, additional endorsements, several owned autos, stated
  value, and real POINT premium totals beyond the base policy.

### Phase 2: Close the data gaps in Orbital (Orbital team)

- Policy read: fetch by policy number, term and transaction through the Commercial API (it already serves `policy/{n}/Complete` from DB2), and
  map it into the Orbital schema by extending `PointToOrbitalMapper` / the mapping pack.
- Add the envelope (policy number, transaction, forms schedule, fees and taxes) and attach the premium summary.

### Phase 3: Re-point the templates (DocDesigner)

**Status: DA 01 93 done Oct 22 2026; DA 00 93, DA 02 93 and the farm forms next.** `DA0193-1224-orbital` reads the Orbital policy document
and prints exactly what the GhostDraft-model `DA0193-1224` prints for CPP 1039223 01: identical text and pixels in the designer, and identical
text in DocGen (integration test `OrbitalBoundDa0193RendersLikeTheGhostDraftModelSnapshot`).

- Two shared Liquid filters, the same code in the designer (`Rendering/PolicyFilters.cs`) and DocGen (`CustomDocuments/Html/PolicyFilters.cs`),
  and calculated-field functions for them:
  - `premium`: `{{ rating.premiumSummary | premium: "CA", vehicle.vehicleId, "UM,UN,UMPD,UNPD" }}`, the total of coverage codes on a unit;
    `""` = the line's own coverages, `"*"` = everything; codes `"*"` = the rated total. Nothing when no such coverage is written.
  - `lookup`: `{{ vehicleDetails | lookup: "vehicleId", vehicle.vehicleId, "ageGroup" }}`, a property of the item with that id.
- Re-binding is a script over the conversion, driven by the mapping ([tools/orbital_rebind.py](../tools/orbital_rebind.py); output
  [output/orbital/DA0193-1224-orbital.json](../output/orbital/DA0193-1224-orbital.json), imported with Import GhostDraft and saved). It
  stops on any binding it doesn't know. All 24 choices, the policy number and the loop moved to Orbital: 9 data fields, 16 calculated fields.
- GhostDraft's "IsProvided / value / wording" pairs become the value alone: the wording is empty when a coverage isn't written, and the
  `premium` filter prints nothing then. Limit: the stated value when there is one, otherwise ACV when the vehicle has comprehensive or
  collision.
- Differences from the GhostDraft rules, none visible on the test policy: UM/UIM written at $0 prints $0 (GhostDraft: blank); ACV for a
  vehicle with only specified causes of loss isn't printed; a non-numeric comprehensive deductible (FULL, FCV) prints as $0. To settle with
  the forms owner with the other review items.
- DocGen has the bundle (`templates/DA0193-1224-orbital/1.0.0`) and the mock as its sample payload.
- Change each dec template's data model to the Orbital policy document and re-bind its fields from the matrix (the designer's field mapping
  suggests matches).
- Formatting moves into the template (`currency`, `dollars`, `shortdate` filters, small calculated fields).
- Verify against the **Chrome golden snapshots** already in `fact-docgen` (`TestData/Snapshots/{case}/ChromeSnapshot.txt`): the text must stay
  the same unless a difference is intended.

### Phase 4: Render from Orbital in DocGen

- New form system value (`Html`) in the rule files. For those forms, DocGen fetches the Orbital policy document instead of the CDM snapshot,
  renders the bundle with `ChromiumPdfRenderer` (form printing from `poc/dec-form-print`), and saves the PDF where GhostDraft PDFs go today, so
  `DocumentBlender` is unchanged.
- Shadow mode for Washington: render both, compare text, and switch the six rule files when they match.

### Phase 5: Expand and retire

- Next forms and lines, using the same matrix approach.
- Retire each ServerXml builder when its package has no forms left; retire GhostDraft and the CDM for documents when the last one goes.

## For the end-of-month POC

- Keep the current dec pages (GhostDraft XML as JSON): they render in DocGen and match GhostDraft.
- Prove the direction with **DA 01 93**: map its 49 fields to Orbital paths and the premium summary, render it from an Orbital quote plus
  rating result for the test vehicle (2015 Jeep, CPP 1039223 01), and list the fields Orbital can't supply yet.
