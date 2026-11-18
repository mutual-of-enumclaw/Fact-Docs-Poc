# Policy data on the WIP / interactive forms

Editions: **246** · with policy data: **236** · policy fields: **1921** (named by a proposed model path: 1699; DocProd intermediates / composed / continuation lines: 205; unclassified: 17)

Source: each field's DocProd DDT rule (method, table, column, filter, DAL function). Typed-in fields (powtype) and literal
hard-coded values are not listed. The model paths are a PROPOSAL grouped from the DocProd sources; review before use.

| proposed model path | editions | fields | DocProd sources |
|---|---:|---:|---|
| policy.number | 234 | 244 | PMSP0200.- (concat) | PMSP0200.POL NUM (concat) | PMSP0200.POLICYNBR (concat) | PMSP0200.POLNUM (concat) |
| insured.name | 50 | 50 | -.- (wordwrap) | DAL Insured_Address_LongName | DAL Insured_Name_30 | PMSP0200.ADD0LINE01 (move_it) |
| transaction.effectiveDate | 40 | 48 | DAL ENDT_EFF_DATE | PMSP0000.ERROR014 (JustFld) | PMSP0000.ERROR014 (movedate) |
| policy.effectiveDate | 23 | 23 | PMSP0200.EFF0YR (movedate) |
| coverages[].premisesNumber | 14 | 205 | ASBYCPL1.BYBRNB (VAR) | ASBYCPL1.BYBRNB (move_it) |
| ezCapture[].text | 14 | 182 | BASPEZCP.EZFORMLN (VAR) | BASPEZCP.EZINSLNE (VAR) | BASPEZCP.EZRSKLOC (VAR) | BASPEZCP.EZRSKLOC (move_it) | BASPEZCP.EZSUBLOC (VAR) | BASPEZCP.EZSUBLOC (move_it |
| insured.nameLine2 | 14 | 14 | -.- (wordwrap) | PMSP0200.FILLR3 (move_it) |
| coverages[].buildingNumber | 13 | 192 | ASBYCPL1.BYEGNB (VAR) | ASBYCPL1.BYEGNB (move_it) |
| coverages[].limit | 13 | 122 | ASBYCPL1.BYA5VA (noopfunc) | ASBYCPL1.BYAGVA (JustFld) | ASBYCPL1.BYAGVA (movenum) | ASBYCPL1.BYUSCD5 (move_it) | ASBYCPL1.BYUSCD5 (movenum) | ASBYCPL1.BYUSVA4  |
| coverages[].other | 12 | 114 | ASBBCPL1.BBUSVA5 (movenum) | ASBYCPL1.- (concat) | ASBYCPL1.BYAEPC (noopfunc) | ASBYCPL1.BYALCD (hardexst) | ASBYCPL1.BYALCD (printif) | ASBYCPL1.BYBLNB (movenu |
| additionalInterests[].addressLines[] | 9 | 18 | MOE12AT.- (CUSsetaddr) | PMSP1200.- (CUSsetaddr) |
| locations[].premisesNumber | 8 | 12 | -.LOCNBR (noopfunc) | ASBECPL1.BEBRNB (VAR) | ASBECPL1.BEBRNB (move_it) | ASBECPL1.BEBRNB (noopfunc) | ASBUCPL1.BUBRNB (move_it) |
| coverages[].premium | 7 | 41 | ASBYCPL1.BYA3VA (GetRecSum) | ASBYCPL1.BYA3VA (JustFld) | ASBYCPL1.BYA3VA (movenum) | ASBYCPL1.BYA3VA (noopfunc) |
| coveredProperty[].description | 6 | 47 | -.- (noopfunc) | ASBVCPL1.BVEFTX (move_it) | ASBVCPL1.BVEGNB (move_it) | ASBZCPL1.BZPCTX (move_it) | ASBZCPL1.BZPDTX (move_it) | ASBZCPL1.BZR1TX (move_it) | ASB |
| drivers[].name | 6 | 6 | ASBLCPL1.- (JustFld) |
| insured.dba | 6 | 8 | -.- (wordwrap) | BASCLTJ001.DBA (VAR) | BASCLTJ001.DBA (move_it) |
| agent.number | 5 | 9 | PMSPAG00.- (CUSsetaddr) | PMSPAG00.ACNMNAME1 (move_it) | PMSPAG00.AGENT NAME (CUSsetaddr) | PMSPAG00.AGNMNBR (move_it) |
| coverages[].coverageSequence | 5 | 32 | ASBYCPL1.BYC0NB (VAR) |
| coverages[].causeOfLoss | 4 | 21 | ASBYCPL1.BYAMCD (move_it) | ASBYCPL1.BYAMCD (printif) |
| insured.addressLines[] | 4 | 16 | -.- (CUSsetaddr) |
| insured.cityState | 4 | 8 | PMSP0200.ADD0LINE04 (VAR) |
| insured.zip | 4 | 4 | PMSP0200.ZIP0POST (VAR) |
| policy.agentPolicyNumber | 4 | 4 | DAL AGENT_POLNUM |
| transaction.premiumChange | 4 | 8 | PMSP020A.XTOT0AG0PRM (VAR) | PMSP020A.XTOT0AG0PRM (justfld) | PMSP020A.XTOT0AG0PRM (movenum) |
| agent.addressLines[] | 3 | 10 | -.- (CUSsetaddr) | -.AGENT ADDR1 (CUSsetaddr) | -.AGENT ADDR2 (CUSsetaddr) | -.AGENT ADDR3 (CUSsetaddr) |
| coverages[].coverageCode | 3 | 9 | ASBYCPL1.BYAOTX (VAR) |
| coverages[].numberOfDays | 3 | 17 | ASBYCPL1.BYANCD (move_it) |
| locations[].buildingNumber | 3 | 7 | ASBECPL1.BEEGNB (move_it) |
| policy.company.name | 3 | 4 | PMSP0200.NAME (tbllook) |
| additionalInterests[].useCode | 2 | 11 | -.- (noopfunc) | -.USE0CODE (printif) | MOE12AT.USE0CODE (printif) |
| coverages[].classCode | 2 | 14 | ASBYCPL1.BYNDTX (VAR) |
| coverages[].classDescription | 2 | 21 | ASBYCPL1.BYKKTX (VAR) | ASBYCPL1.BYKKTX (hardexst) |
| coverages[].coinsurance | 2 | 15 | ASBYCPL1.BYAKCD (movenum) |
| coverages[].fromDate | 2 | 44 | ASBYCPL1.BYA5DT (movedate) |
| coverages[].toDate | 2 | 44 | ASBYCPL1.BYA6DT (movedate) |
| policy.expirationDate | 2 | 2 | PMSP0200.EXP0YR (movedate) |
| transaction.changeNumber | 2 | 3 | PMSP0200.AMEND0NUM (move_it) |
| additionalInterests[] | 1 | 16 | MOE12AT.- (concat) |
| additionalInterests[].buildingNumber | 1 | 8 | MOE12AT.RSUBLOCNUM (move_it) |
| additionalInterests[].endorsementIndicator | 1 | 8 | MOE12AT.ENDTIND (move_it) |
| additionalInterests[].premisesNumber | 1 | 10 | MOE12AT.RLOCNUM (move_it) |
| coverages[].deductible | 1 | 13 | ASBYCPL1.BYPNTX (noopfunc) |
| coverages[].exposure | 1 | 1 | ASBYCPL1.BYUSNB3 (movenum) |
| coverages[].rate | 1 | 10 | ASBYCPL1.BYAYPC (noopfunc) | ASBYCPL1.BYB5PC (movenum) |
| coverages[].reportingBasis | 1 | 4 | -.MONTHLY (noopfunc) | -.NONREPORTING BASIS (noopfunc) | -.QUARTERLY (noopfunc) | -.REPORTING BASIS (noopfunc) |
| (composed) | 16 | 97 | -.- (DAL) | -.- (mk_hard) | -.- (noopfunc) |
| (continuation) | 14 | 75 | -.- (CUSsetaddr) | -.- (CusSetAddr) | -.- (noopfunc) | -.- (prtifcmp) | -.ADDR2 (CusSetAddr) | -.ADDR3 (CusSetAddr) | -.ADDR4 (CusSetAddr) | BASCLTJ001.- (CUSse |
| (intermediate) | 12 | 30 | -.- (VAR) | -.- (noopfunc) | -.>XUNIT1 (noopfunc) | -.DESC0SEQ (VAR) | -.USE0CODE (VAR) | -.USE0LOC (VAR) | ASB5CPL1.B5BRNB (VAR) | ASB5CPL1.B5EGNB (VAR) | BASC |
| (unclassified) -.- noopfunc | 4 | 11 | -.- (noopfunc) |
| (unclassified) -.USE0CODE printif | 2 | 5 | -.USE0CODE (printif) |
| (page numbering) | 1 | 3 | -.ME1208.PAGE.NUM (noopfunc) |
| (unclassified) -.MEDPIPLMT #002 noopfunc | 1 | 1 | -.MEDPIPLMT #002 (noopfunc) |

Files: policy-fields.csv (every field, every edition), policy-data-dictionary.csv, policy-model.sample.json (draft model).
