import re, sys, glob
# Methods whose body calls a method of the same name (possible endless recursion). Overloads that call each other are listed.
KNOWN = set("Rebuild AddPointable TableEnabledSetting TableLengthSetting TableDepth AddButton InkWidth ComputeLocalBounds ComputePose OpenDropdown OpenConfirm ShowOptions Buzz CollectSlotted CollectInside Same HidePage MarkDirty".split())
decl = re.compile(r'(?:private|public|internal|protected)(?:\s+(?:static|override|virtual|new|readonly))*\s+[\w<>\[\],\. ]+?\s+(\w+)\s*\([^;{}]*\)\s*\{')
bad = 0
for f in sorted(glob.glob(sys.argv[1] + '/**/*.cs', recursive=True)):
    s = open(f, encoding='utf-8').read()
    for m in decl.finditer(s):
        name = m.group(1)
        i = m.end(); depth = 1
        while i < len(s) and depth:
            c = s[i]
            if c == '{': depth += 1
            elif c == '}': depth -= 1
            i += 1
        body = s[m.end():i]
        body = re.sub(r'"(?:\\.|[^"\\])*"', '""', body)
        body = re.sub(r'//[^\n]*', '', body)
        if re.search(r'(?<![\w.])' + re.escape(name) + r'\s*\(', body) and name not in KNOWN:
            line = s[:m.start()].count('\n') + 1
            print("%s:%d %s calls itself" % (f, line, name)); bad += 1
print("self-calls:", bad)
