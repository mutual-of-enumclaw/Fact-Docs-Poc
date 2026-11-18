# Data request for the Orbital team: what insurance forms need

**From:** Document generation (DocGen / DocDesigner)
**Status:** Draft for discussion, Oct 22 2026

## Why

We're replacing GhostDraft and the Commercial API's CDM for document generation. Insurance forms (dec pages, endorsements, notices) will
be filled from **Orbital data** and rendered by DocGen from DocDesigner templates. The first forms are the Washington commercial auto dec
pages (DA 00 93, DA 01 93, DA 02 93 and the farm DA 40/41/42 93, 12/24 edition).

Forms read one document per policy transaction: the [Orbital policy document](../models/orbital-policy/orbital-policy.schema.json).

- `quote`: the Orbital quote inputs, **unchanged** (quote schema v1).
- `rating.premiumSummary`: Orbital's rating premium summary, **unchanged** (`PremiumSummaryDto`).
- Everything else: data the forms print that Orbital doesn't carry today. That's this request.

Until Orbital supplies it, the POC uses [mock data](../models/orbital-policy/orbital-policy.sample.json) for the WA test policy
CPP 1039223 01 (it validates against the Orbital quote and commercial auto schemas).

## What we already use from Orbital

| Forms print | Orbital |
| --- | --- |
| Named insured and address, policy period, state | `quote.namedInsured`, `quote.effectiveDate` / `expirationDate`, `quote.state` |
| Vehicles: year, make, model, VIN, class, cost new, territory, garaging, deductibles, coverages | `quote.commercialAuto.vehicles[]`, `quote.locations[]` |
| Limits (liability, med pay, UM/UIM), hired / non-owned basis, cost of hire | `quote.commercialAuto.*` |
| Premiums by line, vehicle and coverage | `currentVersion.ratingResult.premiumSummary` |

## What we need

Priority **P1** is needed for the WA dec pages (end-of-month POC uses mock data); **P2** for other forms.

| ID | Data | Forms that print it | Shape we propose (contract path) | Where POINT has it today (fact-commercial-api) | Priority |
| --- | --- | --- | --- | --- | --- |
| ORB-1 | **Read an issued policy**: by policy number + module (and term), with its policy number (symbol, number, module), line of business / program and term months | Every form: "Policy No.", the forms rules (which forms attach) | `policy.number`, `policy.lineOfBusiness`, `policy.term` | `PointRepository.Policy.cs` (PMSP0200), served as `GET api/policy/{n}/Complete` | P1 |
| ORB-2 | **The transaction**: type (NB / RB / EN / CN / RI), effective date, issue date, sequence, description, and the premium change. Keep POINT's **current and new premium** in the summary (today only one premium is kept) | Endorsement and renewal dec pages; the forms rules filter on transaction type | `policy.transaction` | `PointRepository.TransactionProcessor.cs`, `.Amendment.cs`; POINT rating returns `currentPremium` / `newPremium` | P1 |
| ORB-3 | **Agency details**: name, mailing address, phone for `agencyOfRecord.code` | Every dec page (agent block), notices | `agency.name`, `agency.address`, `agency.phone` | `PointRepository.Agency.cs` | P1 |
| ORB-4 | **Covered auto symbols** per coverage, as rated (not only overrides) | DA 00 93 / DA 40 93 ITEM TWO | `coveredAutoSymbols[]` | `PointRepository.AutoSymbol.cs` | P1 |
| ORB-5 | **Vehicle values POINT derives**: auto number on the policy, age group, size class, rated territory, printed description | DA 01 93 / DA 41 93 ITEM THREE ("Cost New/Age Group", "GVW/GCW … Private Passenger") | `vehicleDetails[]` keyed by `vehicleId` | `PointRepository.InsuredAsset.cs` | P1 |
| ORB-6 | **Forms schedule**: forms and editions attached to the policy for the transaction, with the level (policy / line / unit) | Forms schedules ("See Attached Schedule"), and DocGen's choice of which forms to print | `forms[]` | `PointRepository.Form.cs` | P2 |
| ORB-7 | **Additional interests**: loss payees, lienholders, lessors, mortgagees, with the vehicle / location they're on | Loss payable and lessor endorsements, auto ID cards, property mortgagee clauses | `additionalInterests[]` | `PointRepository.AdditionalInterests.cs` | P2 |
| ORB-8 | **Fees, taxes and surcharges** by state | Dec page premium totals where states require them, billing notices | `charges[]` | (to confirm) | P2 |
| ORB-9 | **Rating factors forms print**: the hired auto rate per $100 cost of hire (liability, and collision / comprehensive / specified causes when written) | DA 02 93 / DA 42 93 ITEM FOUR | `ratingFactors[]` | CDM `CommonAutoHIRE*Coverage.EstimatedCostOfHireRatePer100` (POINT rating) | P1 |
| ORB-10 | **Form of business as the policy records it.** Orbital's `namedInsured.entityType` has 5 values and reaches POINT only as an individual yes / no (`cancellationFrm`); POINT keeps 13 (e.g. Limited Liab Corporation, Trust, Joint Venture) | DA 00 93 / DA 40 93 header ("Form of Business") | `insured.formOfBusiness` | `PointRepository.Insured.cs` (CPP `BAH5TX`, FRM `BAPOTX`) | P1 |

## Evidence from Orbital's real quotes

Measured on `point-mapper/round-trip/tst/real-ca-*` and `real-fa-*` (15 real auto quotes, 228 vehicles), as Orbital reads them from POINT:

- `namedInsured.entityType` is never populated: forms can't print the form of business (ORB-10).
- `vehicles[].make` and `model` are never populated (they're not in the POINT mapping pack): forms need POINT's vehicle description (ORB-5).
- `vehicles[].ratingTerritory` is missing on 1 of 97 commercial auto vehicles: forms need the rated territory back (ORB-5).
- `vehicleId` is on every vehicle, so forms can join the premium summary to vehicles (question 2 is about it staying stable).

## Questions for the Orbital team

1. **Policy service:** `Orbital.Pas` is "where Orbital's own policy service lands when it exists". Can ORB-1 and ORB-2 come from there, or
   should they come from the Commercial API through the existing POINT mapper (the same way quote refresh reads `api/quotes/{id}`) until it
   exists?
2. **Stable ids:** forms join the premium summary to vehicles and locations by `vehicleId` / `locationId`. Are these stable across quote
   versions and after bind (the `EntityIdCodec` UUIDs)?
3. **Generated units and coverages:** should forms print units and coverages where `generated: true`?
4. **Schema home:** should the envelope (ORB-1 … ORB-10) be part of the Orbital schema (e.g. a policy schema next to `quote`), or a separate
   documents contract that references it, as drafted here?
5. **Contract tests:** can a sample policy document (like ours) be part of Orbital's samples, so a schema change that breaks forms is caught?
6. **Dec premium totals:** POINT stores the dec's line totals on the line record (`ASBBCPP.BBALWEVAL` liability, `BBALWFVAL` med pay,
   `BBALWGVAL` UM, `BBALWHVAL` UIM, … `BBALWNVAL` endorsements). We rebuild them from the premium summary (e.g. liability = vehicle `LIAB` +
   line `HIRE`, `NONOWN`, `NONEMP`, `NONPAR`, `NONDON`, `NONVOL`, `DOC-L`), which matches the one real test policy ($1,417). Can you confirm
   the coverage codes in each total, or return POINT's stored totals with the premium summary?

## Contacts and next steps

- We'll map every field of the six WA dec pages to Orbital paths and these requests (Phase 1), and send the results with field-level
  examples.
- Until ORB-1 … ORB-5 exist, the POC renders from mock data in the contract's shape, so nothing changes on our side when they arrive.
