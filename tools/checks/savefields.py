"""The saved fields of StashEntry / PartState / StashPage (src/Data.cs) must be the ones StashText.cs compares.
If not, the whole stash is made into text at every save (about 50 ms, 12 MB of garbage): 1.4.0-a104 / a105 did.
Run in the repository's folder: python tools/checks/savefields.py"""
import re, sys
data = open('src/Data.cs', encoding='utf-8-sig').read()
text = open('src/StashText.cs', encoding='utf-8-sig').read()
bad = 0
for cls, lst in (('StashEntry', 'EntryFields'), ('PartState', 'PartFields'), ('StashPage', 'PageFields')):
    body = re.search(r'\n\tpublic class %s\b.*?\n\t\{(.*?)\n\t\}' % cls, data, re.S).group(1)
    fields = set()
    for line in body.splitlines():
        m = re.match(r'\t\t((?:\[[^\]]*\]\s*)*)(?:public|internal|private)\s+(?!static|const)[\w<>\[\], ]+?\s+(\w+)\s*(?:=[^>].*)?;', line)
        if m and 'NonSerialized' not in m.group(1): fields.add(m.group(2))
    known = set(re.search(lst + r' = "([^"]*)"', text).group(1).split())
    same = fields == known
    bad += not same
    print(cls, len(fields), 'fields:', 'OK' if same else 'NOT THE SAME: only in Data.cs %s, only in StashText.cs %s' % (sorted(fields - known), sorted(known - fields)))
if 'IsNotSerialized' not in text: print('StashText.cs does not leave out [NonSerialized] fields'); bad += 1
sys.exit(1 if bad else 0)
