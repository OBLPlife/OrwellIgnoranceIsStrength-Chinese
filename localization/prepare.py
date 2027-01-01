from collections import defaultdict
from hashlib import sha256
import re
from game_text import ROOT, dump, load

# Keep each link's delimiters and all parameters intact, but let the translator move a name placeholder.
CODE = r'(?:</?(?:link|color|b|i|s|el|d|l|size|sprite|align|u|br|#(?:[\da-fA-F]{6}|[\da-fA-F]{8}))(?=[\s=>/#])[^<>]*>|\{(?:CHAR_\w+|\d+|[A-Za-z_]\w*)\})'
TAGS = re.compile(r'(?:(?:'+CODE+r'))+',re.I)
BREAK = re.compile(r'(\r\n|\r|\n|\t)')

def freeze(s):
    tokens=[]
    def mark(m):
        tokens.append(m.group())
        return '⟦'+str(len(tokens)-1)+'⟧'
    return TAGS.sub(mark,s),tokens

def selected(c,k):
    if c in {'RandomWelcomeString','PodcastTranscript','WeatherState','InfluencerThesisState','NewDebriefingElementState'}:
        return k[0] in {'WelcomeTextStrings','Text','_quote','_weatherText','_thesisText','_text','_globalHeadlineText'}
    if c=='ResX': return True
    if c=='Cosmos': return k[-1] in {'_displayName','_realName','_defaultMailName','_defaultTelephoneName'}
    if c=='FlowFSMController': return k[:2]==['_flowLevelNames','_Values']
    return k[-1] in {'m_text','_displayName','_subject','_captionOnlinepresence'} or ('_text' in k and isinstance(k[-1],int) and k[-1]==1)

def make():
    r=load('raw-english.json'); units={}; loc=[]
    for name,pid,c,k,txt,ctx in r:
        if not selected(c,k):continue
        if c=='FlowFSMController' and txt=='influencer test flow':continue
        # Source code displayed on the subject's computer and contact/verification literals must stay usable.
        preserve_code='background-color:' in txt and 'font-family:' in txt
        parts=[]
        for s in BREAK.split(txt):
            core=s.strip()
            if not core or preserve_code:
                parts.append(s);continue
            frozen,refs=freeze(core)
            if not re.search('[A-Za-z]',frozen) or re.fullmatch(r'(?i)(?:https?://\S+|www\.[^\s]+|[\w.+-]+@[\w.-]+\.[a-z]+|@[\w.-]+|(?:[\w.-]+\.(?:tna|exe|css|htm|html|hist|log|dat|jpg|png|mp3))|(?:[A-Z]{1,5}-[\d-]+))',frozen):
                parts.append(s);continue
            key=sha256(frozen.encode()).hexdigest()[:12]
            info=units.setdefault(key,{'id':key,'en':frozen,'codes':refs,'contexts':[],'kinds':set()})
            if info['en']!=frozen: raise ValueError(key)
            kind='dialogue' if c in {'NewChatMessageState','NewCommentaryLineState'} else ('document' if name=='level3' and c=='TextMeshProUGUI' and any(x in ctx for x in ('Website En','InsiderDocument En')) else 'other')
            info['kinds'].add(kind)
            context=' / '.join((c,ctx))[-255:]
            if context not in info['contexts'] and len(info['contexts'])<4:info['contexts'].append(context)
            parts.append({'id':key,'pre':s[:len(s)-len(s.lstrip())],'post':s[len(s.rstrip()):],'tags':refs})
        loc.append({'file':name,'pid':pid,'path':k,'source':txt,'parts':parts})
    groups=defaultdict(list); balance=[0,0]
    for u in sorted(units.values(),key=lambda v:v['contexts'][0]):
        kinds=u.pop('kinds')
        if 'dialogue' in kinds: group='dialogue'
        elif 'document' in kinds:
            i=0 if balance[0]<=balance[1] else 1
            group=['documents-a','documents-b'][i];balance[i]+=len(u['en'].split())
        else: group='system'
        u['group']=group;groups[group].append(u)
    dump('units.json',list(units.values())); dump('locations.json',loc)
    (ROOT/'source-batches').mkdir(exist_ok=True);(ROOT/'translations').mkdir(exist_ok=True)
    for group,items in groups.items():
        # A stable ordinal is only used for working sheets; replay uses the source digest.
        for ix,u in enumerate(items,1):u['n']=ix
        dump('source-batches/'+group+'.json',items)
        print(group,len(items),sum(len(u['en'].split()) for u in items))
    print('locations',len(loc),'unique units',len(units))

if __name__=='__main__': make()
