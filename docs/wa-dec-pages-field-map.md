# WA commercial auto dec pages: field mapping to the Orbital policy document

Every field the six Washington dec page templates read (DA 00/01/02 93 and DA 40/41/42 93, 12/24 edition), mapped to the
[Orbital policy document](../models/orbital-policy/orbital-policy.schema.json). Generated from
[wa-dec-pages.map.json](../models/orbital-policy/mappings/wa-dec-pages.map.json), which is the source to edit: Phase 3 re-binds the
templates from it.

## How it was made

Matched by meaning, with the existing mappings as evidence:

- **Template field ← CDM:** fact-docgen `ProprietaryCommercialAuto` section builders (`PolicySection`, `InsuredSection`, `ItemTwoSection` … `ItemFiveSection`).
- **CDM ← DB2:** fact-commercial-api `Data.Point` queries and `Data.Provider` mappers (e.g. VIN = `ASB5CPP.B5DDNB` → `AutoInsuredAsset.Vin`).
- **Orbital ↔ POINT:** orbital-services `point-mapping-pack.json` (e.g. `commercialAuto.vehicles[].vin` ↔ `lines.CA.units[].vin`).

The three use different keys (CDM properties, DB2 columns, POINT record fields), so they were joined by meaning, not mechanically.

**Farm forms:** DA 40/41/42 93 read the same paths. For them, read `quote.farmAuto` and premium summary line `FA` instead of `commercialAuto` and `CA`.

## Summary

- **68 mapping entries** cover all **143** template fields (145 form/field pairs: the policy number is on all three forms). A check confirms every template path is mapped exactly once.
- By source: **18** straight from the Orbital quote, **24** from the rating premium summary, **6** derived from Orbital values, **17** need data requested from Orbital (ORB-1, ORB-4, ORB-5, ORB-9, ORB-10), **3** constant, **0** not mapped yet.
- Confidence: **56** high, **12** medium, **0** low.
- **Checked three ways** (see "How it was checked"): the mock policy document reproduces all 37 printed values that have a value; every quote path the mapping reads was measured on Orbital's 15 real auto quotes; and DocGen's 20 no_units variants match on symbols and limits.

## To review

Entries still open, by who can answer them:

**Orbital / POINT team** (8)

| Entry | Question |
| --- | --- |
| `form-of-business` (high) | Orbital entityType has 5 values (individual, corporation, llc, partnership, sole_proprietor) and reaches POINT only as an individual yes / no; POINT keeps 13 (e.g. Limited Liab Corporation, Trust, Joint Venture). Requested as ORB-10. |
| `liability-premium` (medium) | Test policy checks: LIAB 1267 + HIRE 25 + NONOWN 125 = 1417. Confirm which line coverages POINT counts in the liability total. |
| `underinsured-premium` (medium) | WA prints UIM; confirm whether UNPD / DOCUNP belong in this total. |
| `uninsured-premium` (medium) | Not written on the test policy. Confirm the UM premium codes. |
| `endorsements-premium` (medium) | Not on the test policy. Confirm POINT includes exactly the codes listed in additional-endorsements. |
| `additional-endorsements` (medium) | Descriptions come from POINT today; confirm the Orbital coverage-codes names print the same. |
| `territory` (medium) | POINT recomputes territory when it rates (Orbital work item wi-86), so the rated value should come back from Orbital. |
| `nonown-category` (medium) | Category rules are in ItemFiveSection. "Auto service operations" = hasGarageServiceOperations is assumed; "partnership or LLC" needs the form of business, which Orbital doesn't carry on quotes read from POINT (ORB-10). |

**Forms owner** (4)

| Entry | Question |
| --- | --- |
| `towing-limit` (medium) | DocGen sends 0 and the form prints no towing limit today; confirm whether DA 00 93 should print towingAndLaborLimit. |
| `underinsured-limit` (medium) | How the dec prints a split-limit drive-other-car word is not confirmed; single-limit words are in the table. |
| `uninsured-limit` (medium) | How the dec prints a split-limit drive-other-car word (e.g. twentyFiveFiftySplitLimits) is not confirmed; single-limit words are in the table. |
| `hired-factor` (high) | Printed blank today; confirm the form never needs it. |

## How it was checked

- **Mock policy document:** models/orbital-policy/orbital-policy.sample.json (WA CPP 1039223 01): the mapping reproduces all 37 printed values that have a value.
- **Orbital's real quotes:** orbital-services point-mapper/round-trip/tst real-ca-* (8 quotes, 97 vehicles) and real-fa-* (7 quotes, 131 vehicles): every quote path the mapping reads is populated, except namedInsured.entityType (never: ORB-10), vehicle make / model (never: ORB-5), garagingLocationId (never; the mapping reads garagingLocation.state, always present), ratingTerritory (96 of 97 CA vehicles: ORB-5). vehicleId, the premium join key, is on every vehicle.
- **DocGen's no_units test variants:** fact-docgen FormRenderTests DA0093 / DA4093 Without_Units_* (20 cases): all 26 printed rows match the mapping's symbols and limits, including the UM limit from the drive-other-car coverage (DOC-UM). Their premium totals are hand-set in the tests (e.g. a $1,417 liability total on a $25 non-owned coverage), so they cannot check premiums or which rows print.
- **Not covered by any case yet:** No case writes PIP, specified causes of loss, hired auto physical damage, additional coverage endorsements, more than one owned auto on a dec, or a stated value; and no case has real POINT premium totals other than the base policy.

## Drive-other-car limits

commercialAuto.driveOtherCar.uninsuredMotoristsLimit / underinsuredMotoristsLimit (Orbital filed menu word) -> the amount the dec prints. Split-limit words (tenThousandSplitLimits, twentyFiveThousandSplitLimits, twentyFiveFiftySplitLimits) are not in the table yet: see the review on the limit entries.

| Orbital word | Prints |
| --- | --- |
| `fiftyThousand` | 50,000 |
| `sixtyThousandSingleLimit` | 60,000 |
| `sixtyFiveThousandSingleLimit` | 65,000 |
| `seventyThousandSingleLimit` | 70,000 |
| `eightyThousandSingleLimit` | 80,000 |
| `oneHundredThousand` | 100,000 |
| `oneHundredTwentyFiveThousandSingleLimit` | 125,000 |
| `oneHundredFiftyThousandSingleLimit` | 150,000 |
| `twoHundredThousandSingleLimit` | 200,000 |
| `twoHundredFiftyThousand` | 250,000 |
| `threeHundredThousandSingleLimit` | 300,000 |
| `threeHundredFiftyThousandSingleLimit` | 350,000 |
| `fourHundredThousandSingleLimit` | 400,000 |
| `fiveHundredThousand` | 500,000 |
| `sixHundredThousandSingleLimit` | 600,000 |
| `sevenHundredFiftyThousandSingleLimit` | 750,000 |
| `sevenHundredFiftyThousandCombinedOrSingle` | 750,000 |
| `oneMillionSingleLimit` | 1,000,000 |
| `twentyThousandSingleLimit` | 20,000 |
| `none` |  |

## The mapping

Notation: `vehicle` is the ITEM THREE loop variable over `quote.commercialAuto.vehicles[]`; `[x=y]` selects the array item whose `x` is `y`; `lines[line=CA]` is the commercial auto line of `rating.premiumSummary`.

### Header (all forms)

| Field | Prints (test policy) | Orbital source | Kind | Confidence |
| --- | --- | --- | --- | --- |
| Policy number as printed | CPP 1039223 01 | policy.number.display | requested ORB-1 | high |
| Insured's form of business | CORPORATION | insured.formOfBusiness (fallback: quote.namedInsured.entityType as printed text) | requested ORB-10 | high |
| Named insured | BARRON FINANCIAL SERVICES INC | quote.namedInsured.name | direct | high |

### DA 00 93 / DA 40 93: ITEM TWO, schedule of coverages and covered autos

| Field | Prints (test policy) | Orbital source | Kind | Confidence |
| --- | --- | --- | --- | --- |
| Liability: covered auto symbols | 7 | coveredAutoSymbols[line=CA, coverageCode=LIAB].symbols (joined with " ") — *printed only when the coverage has premium* | requested ORB-4 | high |
| Liability: limit | 1000000 | quote.commercialAuto.liabilityLimit | direct | high |
| Liability: premium | 1417 | sum of rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=LIAB].premium over vehicles + rating.premiumSummary.lines[line=CA].coverages[code in HIRE, NONOWN, NONEMP, NONPAR, NONDON, NONVOL, DOC-L].premium — *sum of the listed coverage premiums; the row prints only when > 0* | premium | medium |
| AutoMedicalPayments: covered auto symbols | 7 | coveredAutoSymbols[line=CA, coverageCode=MEDPAY].symbols (joined with " ") — *printed only when the coverage has premium* | requested ORB-4 | high |
| AutoMedicalPayments: limit | 5000 | quote.commercialAuto.medicalPaymentsLimit, else quote.commercialAuto.driveOtherCar.medicalPaymentsLimit — *"none" prints nothing* | direct | high |
| AutoMedicalPayments: premium | 27 | sum of rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=MEDPAY].premium + rating.premiumSummary.lines[line=CA].coverages[code=DOC-MP].premium — *sum of the listed coverage premiums; the row prints only when > 0* | premium | high |
| PersonalInjuryProtection: covered auto symbols |  | coveredAutoSymbols[line=CA, coverageCode=PIP].symbols (joined with " ") — *printed only when the coverage has premium* | requested ORB-4 | high |
| PersonalInjuryProtection: premium |  | rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=PIP].premium (summed over vehicles) — *sum of the listed coverage premiums; the row prints only when > 0* | premium | high |
| PIP: "Or Policy" wording switch | True | quote.state == "OR" — *true prints "Full Cov/ No" (Deductible), false prints "N/A"* | derived | high |
| PhysicalDamageCollisionCoverage: covered auto symbols | 7 | coveredAutoSymbols[line=CA, coverageCode=COLL].symbols (joined with " ") — *printed only when the coverage has premium* | requested ORB-4 | high |
| PhysicalDamageCollisionCoverage: premium | 552 | sum of rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=COLL].premium — *sum of the listed coverage premiums; the row prints only when > 0* | premium | high |
| PhysicalDamageComprehensiveCoverage: covered auto symbols | 7 | coveredAutoSymbols[line=CA, coverageCode=COMP].symbols (joined with " ") — *printed only when the coverage has premium* | requested ORB-4 | high |
| PhysicalDamageComprehensiveCoverage: premium | 139 | sum of rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=COMP].premium — *sum of the listed coverage premiums; the row prints only when > 0* | premium | high |
| PhysicalDamageSpecifiedCausesOfLossCoverage: covered auto symbols |  | coveredAutoSymbols[line=CA, coverageCode=SPEC].symbols (joined with " ") — *printed only when the coverage has premium* | requested ORB-4 | high |
| PhysicalDamageSpecifiedCausesOfLossCoverage: premium |  | sum of rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code in SP, F, FT, FTW, LMT].premium — *sum of the listed coverage premiums; the row prints only when > 0* | premium | high |
| PhysicalDamageTowingAndLaborCoverage: covered auto symbols | 7 | coveredAutoSymbols[line=CA, coverageCode=TOW].symbols (joined with " ") — *printed only when the coverage has premium* | requested ORB-4 | high |
| PhysicalDamageTowingAndLaborCoverage: limit |  | quote.commercialAuto.towingAndLaborLimit | direct | medium |
| PhysicalDamageTowingAndLaborCoverage: premium | 2 | sum of rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=TOWING].premium — *sum of the listed coverage premiums; the row prints only when > 0* | premium | high |
| UnderinsuredMotoristCoverage: covered auto symbols | 2 | coveredAutoSymbols[line=CA, coverageCode=UN].symbols (joined with " ") — *printed only when the coverage has premium* | requested ORB-4 | high |
| UnderinsuredMotoristCoverage: limit | 1000000 | vehicle.coverages[code=UN].attrs (by limitType: CSL combinedSingleLimit, SL singleLimit, SPLIT bodilyInjuryLimit), else quote.commercialAuto.driveOtherCar.underinsuredMotoristsLimit — *driveOtherCar words -> amounts (valueTables.driveOtherCarLimit)* | direct | medium |
| UnderinsuredMotoristCoverage: premium | 182 | sum of rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code in UN, UNPD].premium + rating.premiumSummary.lines[line=CA].coverages[code in DOC-UN, DOCUNP].premium — *sum of the listed coverage premiums; the row prints only when > 0* | premium | medium |
| UninsuredMotoristCoverage: covered auto symbols |  | coveredAutoSymbols[line=CA, coverageCode=UM].symbols (joined with " ") — *printed only when the coverage has premium* | requested ORB-4 | high |
| UninsuredMotoristCoverage: limit |  | quote.commercialAuto.uninsuredMotoristsCombinedSingleLimit / BodilyInjuryLimit by uninsuredMotoristsLimitBasis, else quote.commercialAuto.driveOtherCar.uninsuredMotoristsLimit — *driveOtherCar words -> amounts (valueTables.driveOtherCarLimit)* | direct | medium |
| UninsuredMotoristCoverage: premium |  | sum of rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code in UM, UMPD].premium + rating.premiumSummary.lines[line=CA].coverages[code in DOC-UM, DOCUMP].premium — *sum of the listed coverage premiums; the row prints only when > 0* | premium | medium |
| Total estimated premium for the line | 2319 | rating.premiumSummary.lines[line=CA].premium | premium | high |
| Estimated additional premium for endorsements |  | sum of the additional-endorsement coverage premiums below | derived | medium |
| Additional coverage endorsements: name and premium (one row per coverage code) | (none) | rating.premiumSummary.lines[line=CA].coverages and rating.premiumSummary.lines[line=CA].units[].coverages for those codes: premium; name from the Orbital coverage-codes reference (code -> description) — *group by code, sum premium, print the code's description* | derived | medium |
| Additional auto symbols 10 and 11 | (blank) | — — *blank* | constant | high |

### DA 01 93 / DA 41 93: ITEM THREE, schedule of owned autos

| Field | Prints (test policy) | Orbital source | Kind | Confidence |
| --- | --- | --- | --- | --- |
| ITEM THREE rows: one per owned auto | 1 vehicle | quote.commercialAuto.vehicles[] — *loop; join premiums by vehicleId, derived values by vehicleId (ORB-5)* | direct | high |
| Covered auto number | 1 | vehicleDetails[vehicleId].number | requested ORB-5 | high |
| Model year | 2015 | quote.commercialAuto.vehicles[].year | direct | high |
| Description of covered auto | JEEP RUBICON | vehicleDetails[vehicleId].description | requested ORB-5 | high |
| VIN | 1C4BJWFG0FL678350 | quote.commercialAuto.vehicles[].vin | direct | high |
| Garage location (state) | WA | quote.commercialAuto.vehicles[].garagingLocation.state | direct | high |
| Rating territory | 005 | vehicleDetails[vehicleId].ratingTerritory, else quote.commercialAuto.vehicles[].ratingTerritory | direct ORB-5 | medium |
| Class code | 7391 | quote.commercialAuto.vehicles[].classCode | direct | high |
| Cost new | 63000 | quote.commercialAuto.vehicles[].costNew — *printed only when > 0* | direct | high |
| Age group | 5 | vehicleDetails[vehicleId].ageGroup | requested ORB-5 | high |
| GVW / GCW / radius / use / seating or private passenger | PPT/ALL OTHER | vehicleDetails[vehicleId].sizeClass | requested ORB-5 | high |
| Per-auto LIAB premium | 1267 | rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=LIAB].premium — *printed only when the vehicle has the coverage* | premium | high |
| Per-auto MEDPAY premium | 27 | rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=MEDPAY].premium — *printed only when the vehicle has the coverage* | premium | high |
| Per-auto PIP premium |  | rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=PIP].premium — *printed only when the vehicle has the coverage* | premium | medium |
| Per-auto UM / UIM premium | 182 | sum of rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code in UM, UN, UMPD, UNPD].premium | premium | high |
| Per-auto comprehensive deductible | 1000 | quote.commercialAuto.vehicles[].comprehensiveDeductible | direct | high |
| Per-auto comprehensive premium | 139 | rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=COMP].premium | premium | high |
| Per-auto collision deductible | 1000 | quote.commercialAuto.vehicles[].collisionDeductible | direct | high |
| Per-auto collision premium | 552 | rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=COLL].premium | premium | high |
| Per-auto specified causes of loss premium |  | rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code in SP, F, FT, FTW, LMT].premium | premium | high |
| Per-auto towing premium | 2 | rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].coverages[code=TOWING].premium | premium | high |
| Physical damage limit: stated amount, else "ACV" | ACV | quote.commercialAuto.vehicles[].statedValue — *statedValue > 0 ? amount : "ACV"* | derived | high |
| Per-auto total premium | 2169 | rating.premiumSummary.lines[line=CA].units[vehicleId=vehicle.vehicleId].premium | premium | high |

### DA 02 93 / DA 42 93: ITEM FOUR, hired or borrowed autos

| Field | Prints (test policy) | Orbital source | Kind | Confidence |
| --- | --- | --- | --- | --- |
| Hired auto liability: estimated cost of hire | 0 | quote.commercialAuto.hiredAutoCostOfHire | direct | high |
| Hired auto liability: rate per $100 cost of hire | 1.37600 | ratingFactors[line=CA, coverageCode=HIRE, name=ratePer100CostOfHire].value — *5 decimals* | requested ORB-9 | high |
| Hired auto liability: factor (if primary) | (blank) | — — *blank* | constant | high |
| Hired auto liability: premium and total | 25 | rating.premiumSummary.lines[line=CA].coverages[code=HIRE].premium | premium | high |
| Hired auto liability: state | WA | rating.premiumSummary.lines[line=CA].coverages[code=HIRE].state | premium | high |
| Hired auto physical damage: deductibles | (not written) | quote.commercialAuto.hiredAutoCollisionDeductible / quote.commercialAuto.hiredAutoComprehensiveDeductible | direct | high |
| Hired auto physical damage: estimated annual cost of hire | (not written) | quote.commercialAuto.hiredAutoCostOfHire | direct | high |
| Hired auto physical damage: rate per $100 | (not written) | ratingFactors[line=CA, coverageCode=HIRECO\|HIRECM\|HIRESP, name=ratePer100CostOfHire].value | requested ORB-9 | high |
| Hired auto physical damage: premiums and total | (not written) | rating.premiumSummary.lines[line=CA].coverages[code in HIRECO, HIRECM, HIRESP].premium | premium | high |
| Hired auto physical damage: limit | (blank) | — — *blank* | constant | high |

### DA 02 93 / DA 42 93: ITEM FIVE, non-ownership liability

| Field | Prints (test policy) | Orbital source | Kind | Confidence |
| --- | --- | --- | --- | --- |
| Non-ownership rating category the insured falls in | other than social service | quote.commercialAuto.nonOwnedAutoBasis (socialServiceAgency / otherThanSocialService / otherThanAutoDealer), quote.commercialAuto.hasGarageServiceOperations, quote.namedInsured.entityType (partnership / llc) | derived | medium |
| Non-ownership: number of employees, partners, volunteers | (none, prints IF ANY) | quote.commercialAuto.nonOwnedEmployeeCount, quote.commercialAuto.nonOwnedVolunteerCount, quote.commercialAuto.coverages[code=NONPAR].attrs.partnerCount — *count > 0 ? count : "IF ANY"* | derived | high |
| Non-ownership: premium per category | 125 (employees) | rating.premiumSummary.lines[line=CA].coverages[code in NONOWN, NONEMP, NONPAR, NONDON, NONVOL].premium — *summed per category as ItemFiveSection does* | premium | medium |
| Non-ownership: total premium | 125 | sum of rating.premiumSummary.lines[line=CA].coverages[code in NONOWN, NONEMP, NONPAR, NONDON, NONVOL].premium | premium | high |
