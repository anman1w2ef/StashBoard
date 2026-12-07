import re,glob,collections
src={f:open(f,encoding='utf-8').read() for f in glob.glob('src/**/*.cs', recursive=True)}
allt='\n'.join(src.values())
# strip comments for counting
code=re.sub(r'//[^\n]*','',allt)
code=re.sub(r'/\*.*?\*/','',code,flags=re.S)
words=collections.Counter(re.findall(r'\b[A-Za-z_][A-Za-z0-9_]*\b',code))
decl=re.compile(r'^\s*(?:\[[^\]]*\]\s*)*(?:(?:private|internal|public|protected|static|readonly|const|override|virtual|sealed|unsafe|extern|new)\s+)+[\w<>\[\],\. ?]+?\s+([A-Za-z_]\w*)\s*(\(|=|;|,|\{)',re.M)
seen=set()
for f,t in src.items():
    t2=re.sub(r'//[^\n]*','',t)
    for m in decl.finditer(t2):
        n=m.group(1)
        if n in seen: continue
        seen.add(n)
        if words[n]<=1 and n not in ('Awake','Update','LateUpdate','Start','OnDestroy','OnDisable','OnEnable','Prefix','Postfix','Transpiler','FixedUpdate','OnGUI','Main'):
            print(f, n, words[n])
