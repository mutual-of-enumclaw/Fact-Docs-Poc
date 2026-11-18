"""Phase 3 of docs/orbital-forms-plan.md: re-bind the DA 01 93 conversion (GhostDraft model paths) to the Orbital policy document.

Usage: python tools/orbital_rebind.py [CA|FA]   (CA: DA 01 93, commercialAuto; FA: DA 41 93, farmAuto)
Reads  output/ghostdraft/batch/DA0193-1224.json (DA4193-1224.json for FA)
Writes output/orbital/{form}-orbital.json  (same shape: components, css, model = the mock policy document);
import it in the designer with Import GhostDraft and save.

Every binding of the conversion must be handled here; an unknown one stops the script.
Mapping source: models/orbital-policy/mappings/wa-dec-pages.map.json (ids in the comments).
"""
import copy, json, os, sys

POC = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LINE = sys.argv[1] if len(sys.argv) > 1 else 'CA'
LOB = 'commercialAuto' if LINE == 'CA' else 'farmAuto'
SRC = os.path.join(POC, 'output', 'ghostdraft', 'batch', ('DA0193' if LINE == 'CA' else 'DA4193') + '-1224.json')
OUT_DIR = os.path.join(POC, 'output', 'orbital')
SAMPLE = os.path.join(POC, 'models', 'orbital-policy', 'orbital-policy.sample.json')

def prem(codes):
    return f"premium(rating.premiumSummary, '{LINE}', vehicle.vehicleId, '{codes}')"

def look(prop):
    return f"lookup(vehicleDetails, 'vehicleId', vehicle.vehicleId, '{prop}')"

def calc(expr, fmt=''):
    return {'type': 'calc-field', 'expression': expr, 'format': fmt}

def field(path, fmt=''):
    return {'type': 'data-field', 'field': path, 'format': fmt}

V = 'Vehicle.'
PD = V + 'PhysicalDamageCoveragePremiums.'

# "present" choices: branch 1 prints the value, otherwise nothing. Data paths keep the choice; calculations replace it.
PRESENT = {
    V + 'CovAutoNo': calc(look('number')),                                                     # auto-number
    V + 'Year': field('vehicle.year'),                                                         # year
    V + 'DecscriptionOfCoveredAuto': calc(look('description')),                                # description
    V + 'CoveredAutoVIN': field('vehicle.vin'),                                                # vin
    V + 'GarageLocation': field('vehicle.garagingLocation.state'),                             # garage-location
    V + 'Territory': calc(f"default({look('ratingTerritory')}, vehicle.ratingTerritory)"),     # territory
    V + 'ClassCode': field('vehicle.classCode'),                                               # class-code
    V + 'GVWGCWRadiusUseSeatingCapacityORPrivatePassengerUse': calc(look('sizeClass')),        # size-class
}

# IsProvided choices (branch true: the value; branch false: a wording that is empty when not provided): the value alone.
PROVIDED = {
    V + 'AgeGroup.IsProvided': calc(look('ageGroup')),                                          # age-group
    V + 'LiabilityPremium.IsProvided': calc(prem('LIAB'), 'dollars'),                           # veh-liability-premium
    V + 'UninsuredOrUnderinsuredMotorist.IsProvided': calc(prem('UM,UN,UMPD,UNPD'), 'dollars'),  # veh-um-un-premium
    V + 'AutoMedicalPremium.IsProvided': calc(prem('MEDPAY'), 'dollars'),                       # veh-medpay-premium
    V + 'PIP.IsProvided': calc(prem('PIP'), 'dollars'),                                         # veh-pip-premium
    PD + 'SpecifiedCause.IsProvided': calc(prem('SP,F,FT,FTW,LMT'), 'dollars'),                 # veh-scol-premium
    PD + 'TowingAndLabor.IsProvided': calc(prem('TOWING'), 'dollars'),                          # veh-towing-premium
    V + 'CovAutoTotalPremium.IsProvided': calc(prem('*'), 'dollars'),                           # veh-total-premium
}
# Comprehensive and Collision have two choices on the same condition: the deductible, then the premium.
TWICE = {
    PD + 'Comprehensive.IsProvided': [field(f'vehicle.comprehensiveDeductible', 'dollars'), calc(prem('COMP'), 'dollars')],  # veh-comp-*
    PD + 'Collision.IsProvided': [field(f'vehicle.collisionDeductible', 'dollars'), calc(prem('COLL'), 'dollars')],          # veh-coll-*
}
seen_twice = {k: 0 for k in TWICE}
handled = []

def first_branch(choice):
    branches = [b for b in choice.get('components', []) if b.get('type') == 'choice-branch']
    return branches[0] if branches else None

def inner_with(branch, replacement):
    """Branch 1's children (span.gd-c4 > data-field), with the data-field replaced."""
    children = copy.deepcopy(branch.get('components', []))
    count = 0
    def swap(node):
        nonlocal count
        if isinstance(node, dict):
            for key in ('components',):
                items = node.get(key)
                if isinstance(items, list):
                    for i, child in enumerate(items):
                        if isinstance(child, dict) and child.get('type') == 'data-field':
                            items[i] = copy.deepcopy(replacement); count += 1
                        else:
                            swap(child)
    holder = {'components': children}
    swap(holder)
    if count != 1:
        raise SystemExit(f'expected one data-field in the branch of {branch.get("field")}, found {count}')
    return holder['components']

def text_span(branch, text):
    children = copy.deepcopy(branch.get('components', []))
    span = children[0]
    span['components'] = [{'type': 'textnode', 'content': text}]
    return [span]

def transform_choice(choice):
    """Returns the components that replace the choice (a list), or None to leave it."""
    branch = first_branch(choice)
    if branch is None:
        return None
    key, op = branch.get('field', ''), branch.get('operator')
    if op == 'present' and key in PRESENT:
        target = PRESENT[key]
        handled.append(key)
        if target['type'] == 'data-field':
            new = copy.deepcopy(choice)
            b1 = first_branch(new)
            b1['field'] = target['field']
            b1['components'] = inner_with(b1, target)
            return [new]
        return inner_with(branch, target)
    if op == 'eq' and branch.get('value') == 'true':
        if key in PROVIDED:
            handled.append(key)
            return inner_with(branch, PROVIDED[key])
        if key in TWICE:
            target = TWICE[key][seen_twice[key]]
            seen_twice[key] += 1
            handled.append(key)
            return inner_with(branch, target)
        if key == V + 'CostNew.IsProvided':                                                    # cost-new: printed only when > 0
            handled.append(key)
            new = copy.deepcopy(choice)
            b1 = first_branch(new)
            b1.update({'field': 'vehicle.costNew', 'operator': 'gt', 'value': '0'})
            b1['components'] = inner_with(b1, field('vehicle.costNew', 'dollars'))
            new['components'] = [b1]
            return [new]
        if key == PD + 'Limit.IsProvided':                                                     # veh-pd-limit: stated value, else ACV
            handled.append(key)
            new = copy.deepcopy(choice)
            b1 = first_branch(new)
            stated = copy.deepcopy(b1)
            stated.update({'field': 'vehicle.statedValue', 'operator': 'gt', 'value': '0'})
            stated['components'] = inner_with(b1, field('vehicle.statedValue', 'dollars'))
            # ACV when the vehicle has physical damage on an actual cash value basis (GhostDraft: comp, coll or specified causes).
            acv = []
            for path in ('vehicle.comprehensiveDeductible', 'vehicle.collisionDeductible'):
                b = copy.deepcopy(b1)
                b.update({'field': path, 'operator': 'present', 'value': ''})
                b['components'] = text_span(b1, 'ACV')
                acv.append(b)
            new['components'] = [stated] + acv
            return [new]
    raise SystemExit(f'unmapped choice: {key} {op} {branch.get("value")}')

def walk(node):
    if isinstance(node, dict):
        if node.get('type') == 'data-field':
            if node.get('field') == 'Policy.PolicyNumber':                                     # policy-number
                node['field'] = 'policy.number.display'; handled.append('Policy.PolicyNumber')
            else:
                raise SystemExit(f'unmapped data-field {node.get("field")}')
        if node.get('type') == 'repeat':                                                       # vehicle-loop
            if node.get('listPath') != 'MOEPolicyDecInfo.ItemThreeScheduleOfOwnedAutos.Vehicles.Vehicles':
                raise SystemExit(f'unexpected repeat {node.get("listPath")}')
            node['listPath'] = f'quote.{LOB}.vehicles'; handled.append('repeat')
        items = node.get('components')
        if isinstance(items, list):
            out = []
            for child in items:
                if isinstance(child, dict) and child.get('type') == 'choice':
                    replaced = transform_choice(child)
                    if replaced is not None:
                        for r in replaced:
                            walk_inside_replaced(r)
                        out.extend(replaced)
                        continue
                walk(child)
                out.append(child)
            node['components'] = out
    elif isinstance(node, list):
        for x in node:
            walk(x)

def walk_inside_replaced(node):
    # Replaced subtrees only hold Orbital bindings now; still descend for nested choices (none expected).
    if isinstance(node, dict):
        for child in node.get('components', []) or []:
            if isinstance(child, dict) and child.get('type') == 'choice':
                raise SystemExit('nested choice inside a replaced choice')
            walk_inside_replaced(child)

def bindings(node, acc):
    if isinstance(node, dict):
        t = node.get('type')
        if t in ('data-field', 'choice-branch') and node.get('field'):
            acc.append(node['field'])
        if t == 'calc-field':
            acc.append(node['expression'])
        if t == 'repeat':
            acc.append(node.get('listPath') or node.get('collection'))
        for v in node.values():
            if isinstance(v, (list, dict)):
                bindings(v, acc)
    elif isinstance(node, list):
        for x in node:
            bindings(x, acc)
    return acc

src = json.load(open(SRC, encoding='utf-8'))
doc = copy.deepcopy(src)
walk({'components': doc['components']})
left = [b for b in bindings(doc['components'], []) if b.startswith(('Vehicle.', 'Policy.', 'MOEPolicyDecInfo.'))]
if left:
    raise SystemExit('GhostDraft bindings left: ' + ', '.join(sorted(set(left))))
missing = [k for k in TWICE if seen_twice[k] != 2]
if missing:
    raise SystemExit('expected two choices for ' + ', '.join(missing))

doc['name'] = src['name'] + '-orbital'
doc['title'] = src.get('title')
doc['source'] = {'conversion': os.path.relpath(SRC, POC).replace(os.sep, '/'), 'model': 'models/orbital-policy (Orbital policy document, mock)',
                 'mapping': 'models/orbital-policy/mappings/wa-dec-pages.map.json'}
doc['model'] = json.load(open(SAMPLE, encoding='utf-8'))
doc.pop('report', None)
os.makedirs(OUT_DIR, exist_ok=True)
out = os.path.join(OUT_DIR, doc['name'] + '.json')
with open(out, 'w', encoding='utf-8', newline='\n') as f:
    json.dump(doc, f, indent=1, ensure_ascii=False)
    f.write('\n')
final = bindings(doc['components'], [])
print(f'{out}: {len(handled)} bindings re-pointed; {len(final)} Orbital bindings')
for b in sorted(set(final)):
    print('  ', b)
