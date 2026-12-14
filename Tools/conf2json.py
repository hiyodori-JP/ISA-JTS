"""Enfusion .conf (ISA Flight Core) -> JSON for Unity JsonUtility.
m_fEmptyMass -> emptyMass, m_vX -> {x,y,z}, ISA_FC_Point -> vector, "{GUID}path" -> path."""
import json, re, sys

def key(name, root):
    n = name[2:] if name.startswith('m_') else name
    m = re.match(r'^([a-z]+)([A-Z].*)$', n)
    if m: n = m.group(2)
    n = n[0].lower() + n[1:]
    if root and n == 'name': n = 'displayName'
    return n

def value(name, rest):
    p = name[2:3] if name.startswith('m_') else ''
    if rest.startswith('"'):
        s = rest[1:-1]
        return re.sub(r'^\{[0-9A-F]{16}\}', '', s)
    nums = rest.split()
    if p == 'v' or len(nums) == 3:
        f = [float(x) for x in nums] + [0, 0, 0]
        return {'x': f[0], 'y': f[1], 'z': f[2]}
    if p == 'b': return nums[0] not in ('0', 'false')
    try:
        v = float(nums[0])
        return int(v) if p in ('i', 'e') else v
    except ValueError:
        return nums[0]

def parse(lines):
    i = 0
    def block(depth):
        nonlocal i
        obj, arr, cls = {}, None, None
        while i < len(lines):
            line = lines[i].strip(); i += 1
            if not line: continue
            if line == '}':
                return arr if arr is not None else obj
            if line.endswith('{'):
                head = line[:-1].strip().split()
                if head[0].startswith('m_'):
                    child = block(depth + 1)
                    obj[key(head[0], depth == 0)] = child
                else:
                    if arr is None: arr = []
                    c = block(depth + 1)
                    if head[0] == 'ISA_FC_Point' and set(c) <= {'position'}:
                        c = c.get('position', {'x': 0, 'y': 0, 'z': 0})
                    arr.append(c)
                continue
            parts = line.split(None, 1)
            if parts[0].startswith('m_'):
                obj[key(parts[0], depth == 0)] = value(parts[0], parts[1] if len(parts) > 1 else '')
            else:  # bare numbers in an array
                if arr is None: arr = []
                arr.extend(float(x) for x in line.split())
        return obj
    first = lines[0].strip()
    i = 1
    return block(0)

src, dst = sys.argv[1], sys.argv[2]
with open(src, encoding='utf-8') as f:
    data = parse(f.read().splitlines())
with open(dst, 'w', encoding='utf-8') as f:
    json.dump(data, f, indent=1, ensure_ascii=False)
print(dst)
