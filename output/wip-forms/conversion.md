# WIP / interactive forms converted to designer templates

Editions in use: **250** · saved to the designer library: **246** · scored against Documaker (FAP2PDF): **246**

Measured blank, at 150 DPI, as in fact-pdf-tools tools/sweep.py. Legacy ink missed = Documaker ink with none of ours within 1px; ink added = the reverse. Strict ink IoU is low for any text render that is a pixel off (the 1,000-form fact-pdf-tools sweep: mean IoU 0.52-0.61, median legacy ink missed 2.1-6.9%).

| measure | editions |
|---|---|
| legacy ink missed < 5% | 86 |
| legacy ink missed 5-10% | 140 |
| legacy ink missed 10-15% | 19 |
| legacy ink missed >= 15% | 1 |
| median ink IoU | 0.552 |
| page count differs from Documaker | 0 |
| designer import changed the render (> 0.5% of ink) | 0 |

Not converted:

- CA0524-1120: no FAP no Documaker images (a GhostDraft form: convert with tools/gd2designer.py)
- CA2326-0221: no FAP no Documaker images (a GhostDraft form: convert with tools/gd2designer.py)
- EG2806-0326: no FAP no Documaker images (a GhostDraft form: convert with tools/gd2designer.py)
- MCS90-0724: no FAP no Documaker images (a GhostDraft form: convert with tools/gd2designer.py)

Most legacy ink missed:

| edition | IoU | legacy ink missed % | ink added % | pages (legacy/ours) |
|---|---|---|---|---|
| CG2806-0196 | 0.412 | 15.01 | 13.09 | 1/1 |
| CA0238-1293 | 0.42 | 14.84 | 12.76 | 1/1 |
| CP1420-0788 | 0.439 | 13.25 | 11.47 | 1/1 |
| CP0425-1090 | 0.47 | 12.31 | 10.69 | 1/1 |
| CG2154-0196 | 0.478 | 12.25 | 10.91 | 1/1 |
| EX9904-1013 | 0.548 | 11.74 | 10.18 | 1/1 |
| CG2133-1185 | 0.489 | 11.36 | 9.98 | 1/1 |
| EX9904-0115 | 0.551 | 11.22 | 9.74 | 1/1 |
| CP1218-0888 | 0.473 | 11.16 | 9.28 | 1/1 |
| CU2143-1204 | 0.462 | 11.0 | 9.8 | 1/1 |
| CG2027-1185 | 0.509 | 10.91 | 9.13 | 1/1 |
| CG2100-0798 | 0.488 | 10.73 | 8.74 | 1/1 |
| CG2144-0798 | 0.508 | 10.71 | 8.9 | 1/1 |
| CP1230A-0695 | 0.486 | 10.68 | 8.09 | 1/1 |
| CG3172-1204 | 0.514 | 10.65 | 9.26 | 1/1 |
| CG2144Z-0798 | 0.51 | 10.62 | 8.89 | 1/1 |
| EX9906-1013 | 0.557 | 10.57 | 8.88 | 1/1 |
| CU2100-1001 | 0.516 | 10.42 | 8.83 | 1/1 |
| CX2110-0413 | 0.558 | 10.29 | 8.51 | 1/1 |
| CP1507-1185 | 0.471 | 10.25 | 8.21 | 1/1 |
| BP0412W-0106 | 0.578 | 9.99 | 8.27 | 1/1 |
| BP0412Z-0106 | 0.578 | 9.99 | 8.27 | 1/1 |
| CP1910-0695 | 0.516 | 9.86 | 8.9 | 1/1 |
| CA0444-1013 | 0.569 | 9.84 | 8.65 | 1/1 |
| CU2116-1001 | 0.524 | 9.53 | 7.99 | 1/1 |
