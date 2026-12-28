"""Create a separate Osatopia QA content overlay from a patched checkout.
No updates to a running realm. Use a fresh target and a database created by osatopia_stage.
"""
import argparse
import json
from pathlib import Path
parser=argparse.ArgumentParser(description=__doc__)
for arg in ('checkout','catalogue','target'):
 parser.add_argument(arg,type=Path)
opts=parser.parse_args()
base=opts.checkout
out=opts.target
data=json.loads(opts.catalogue.read_text('utf8'))
if data.get("revision")!="086f8d6372a84511006e31d569b79f15efa2b7de":
 raise ValueError("Unexpected data revision")
out.mkdir(parents=True,exist_ok=False)
def read(file):
 return json.loads((base/file).read_text('utf-8-sig'))
def save(file,content):
 p=out/file
 p.parent.mkdir(parents=True,exist_ok=True)
 with p.open('x',encoding='utf8') as stream:
  json.dump(content,stream,ensure_ascii=False,separators=(',',':'))
# Dialogue links and placements are inferences from the supplied data
# and the guides. Do not present them as recorded server traffic.
guides={2490:'bienvenue-en-osatopia',2491:'astrub-sous-toutes-ses-couleurs',
 2492:'au-royaume-des-manigances',2496:'le-paradis-des-bestiologues',
 2497:'au-nom-du-progres',2495:'l-enfer-des-alteres',2493:'rien-n-est-tout-noir-ni-tout-blanc',
 2494:'en-ligue-et-contre-tous',2456:'l-opportunite-d-un-jour'}
def evidence(q):
 return 'https://www.dofuspourlesnoobs.com/'+guides[q]+'.html'
def extra(file,key,new):
 content=read(file)
 if key=='fights':
  for fight in new:
   if "https://" in fight["why"]:continue
   quest=next(q for q in guides if f"Qa={q}" in fight['criterion'])
   fight["why"]='INFERRED. '+fight['why']+' '+evidence(quest)
 if key=='bindings':content[key][:0]=arrivals
 content[key].extend(new)
 save(file,content)

dialogues=[];spawns=[]
def npc(n,m,cell,first,lines,criterion=None,orientation=3):
 spawns.append(dict(npc=n,map=m,cell=cell,orientation=orientation,**({'criterion':criterion} if criterion else {})))
 dialogues.append(dict(npc=n,map=m,opening=first,lines=[dict(message=k,choices=v) for k,v in lines.items()]))
def reply(r,link=0,**kw):
 return dict(reply=r,**({'next':link} if link else {}),**kw)
npc(6777,218105856,288,51045,{
 51045:[reply(68419,startsQuest=2456,params=[[34,2456]]),reply(68420,51046,quest=2456,holds=27068,holdsCount=5,completes=18595),reply(68421)],
 51046:[reply(68422)]
})
# Leave the guided path intact. Unity's skip button lands the character
# in the Dofusarium after Darm's room. Reuse the same quest and one-time
# reward gates so a starter cannot be picked twice across the two maps.
temple,arrival=241441793,241443329
def starter(n,cell,first,lines,where,gate):
 npc(n,temple,cell,first,lines)
 npc(n,arrival,where,first,lines,criterion=gate)
starter(7193,241,53248,{
 53248:[reply(71556,53249)],53249:[reply(71555,53250)],53250:[reply(71554,53251)],
 53251:[reply(71553,53252)],53252:[reply(71552,startsQuest=2490,params=[[34,2490]])]
},268,'Qa!2490&Qf!2490')
starter(7123,260,53196,{
 53196:[reply(71440,53197,quest=2490,beforeObjective=18988,completes=18988),reply(71439)],53197:[reply(71447,quest=2490)]
},327,'Qa=2490&Qo=18988')
# Osatopia II intro. Explicitly tie the unique gift to the still open objective.
def intro(r,link=0,**fields):
 return reply(r,link,quest=2490,**fields)
for n,cell,msg,answer,gift in [(7197,200,53235,71540,28700),(7198,201,53246,71543,28702),
                                 (7199,202,53234,71546,28704),(7200,203,53247,71549,28706)]:
 starter(n,cell,msg,{msg:[intro(answer,afterObjective=18988,beforeObjective=18989,
                                   completes=18989,gives=gift),reply(answer+1)]},398+n-7197,'Qa=2490&Qo>18988&Qo=18989')
npc(7123,154010883,385,53196,{
 53196:[intro(71557,53279,afterObjective=18989,beforeObjective=18990,completes=18990),
        intro(71611,53283,afterObjective=18990,beforeObjective=18992,criterion='PO>289,9&PO>1782,9',
              completes=18991,completesAll=[18992]),
        intro(71558,afterObjective=18992,beforeObjective=18994,teleport=218103808,cell=370),reply(71439)],
 53279:[intro(71610,53280)],53280:[intro(71609,53281)],53281:[intro(71608,53282)],
 53282:[intro(71607)],53283:[intro(71612,teleport=218103808,cell=370),intro(71614,53284)],
 53284:[reply(71613)]
},criterion="Qa=2490")
npc(7123,218103808,344,53253,{
 53253:[intro(71618,53285,afterObjective=18993,beforeObjective=18994,holds=29338,holdsCount=5,completes=18994),
        intro(71561,53254),intro(71615,afterObjective=18994,teleport=154010883,cell=356),reply(71439)],
 53254:[intro(71560,53255)],53255:[reply(71559)],53285:[intro(71617,53286)],
 53286:[intro(71616,53287)],53287:[intro(71615,teleport=154010883,cell=356)]
})
stations = [dict(map=218104834,element=528738,gfx=43463,type=12,skills=[402],
                 why='Osatopia II. Bestiology workshop on the left. https://www.dofuspourlesnoobs.com/bienvenue-en-osatopia.html')]
if 'bestiology' in data:
 # The clickable drum uses element 528800 even though the artwork covers cell 301.
 stations.append(dict(map=218104834,element=528800,gfx=70975,type=12,skills=[403],
                      why='Osatopia II. Megalteration workshop at the large drum, cell 314.'))
extra('content/interactives/workshops.json','stations',stations)
# A traded specimen also qualifies. The starter and species from other zones do not.
prof=next(r for r in dialogues if r['npc']==7123 and r['map']==154010883)
def say(tree,message,*choices):
 tree['lines'].append(dict(message=message,choices=list(choices)))
for idx,(item,description,conclusion,ack,thanks) in enumerate([
 (28710,53265,53266,71573,71572), (28708,53267,53273,71585,71583),
 (28711,53268,53274,71589,71587), (28712,53269,53275,71593,71591),
 (28713,53270,53276,71597,71595), (28715,53271,53277,71601,71599),
 (28716,53272,53278,71605,71603)]):
 gate=f'(PO={item}|PO={item+150})'
 prof['lines'][0]['choices'].insert(idx,intro(71574+idx,description,afterObjective=18994,
                                             beforeObjective=18995,criterion=gate))
 say(prof,description,intro(ack,conclusion))
 say(prof,conclusion,intro(thanks,criterion=gate,afterObjective=18994,completes=18995))
npc(7201,153880835,342,53288,{
 53288:[intro(71622,53289,afterObjective=18996,completes=18997)],
 53289:[intro(71621,53290)],53290:[intro(71619,afterObjective=18997,beforeObjective=18998),reply(71620)],
 53291:[intro(71625,53292,afterObjective=18998)],53292:[intro(71624,afterObjective=18998,completes=18999)]
},criterion='Qa=2490&Qo>18995&Qo=18999')
dialogues[-1]['openings']=[dict(quest=2490,objective=18998,message=53291),dict(quest=2490,objective=18997,message=53290)]
duel=next(t for t in data['teams'] if t['trainer']==7700)
assert duel['life']==140 and [x['monster'] for x in duel['summons']]==[7436,7414]
# Council tower and the first arena
def a(r,link=0,**fields):
 return reply(r,link,quest=2491,**fields)
def astrub(n,m,c,first,lines,gate='Qa=2491',openings=()):
 npc(n,m,c,first,lines,criterion=gate)
 dialogues[-1]['openings']=list(openings)
def since(o,msg):
 return dict(quest=2491,objective=o,message=msg)
def marked(element,msg):
 return dict(quest=2491,afterElement=element,message=msg)
arena=222564364
astrub(7212,192545798,345,53316,{
 53316:[a(71657,completes=19001,teleport=arena,cell=296),
        a(71657,afterObjective=19001,teleport=arena,cell=296),reply(71657,quest=2491,afterQuest=True,beforeQuest=2492,teleport=arena,cell=296)]},gate="Qa=2491|(Qf=2491&Qa!2492&Qf!2492)")
astrub(7212,arena,369,53316,{53316:[a(71663,teleport=192545798,cell=298)]})
astrub(7186,arena,315,53317,{
 53317:[a(71667,53318,afterObjective=19001)],
 53318:[a(71664,53319)],53319:[a(71665,afterObjective=19001,beforeObjective=19002),reply(71666)],
 53320:[a(71668,53321,afterObjective=19002,completes=19003,givesAlteration=400)],
 53321:[a(71671,53322)],53322:[a(71670,53323)],53323:[a(71669,teleport=192545798,cell=298)],
 53368:[a(71717,53370,afterElement=-2491010),a(71721,53373,afterElement=-2491011)],
 53370:[a(71720,53371)],53371:[a(71719,53372)],
 53373:[a(71723,53374)],53374:[a(71726,53375)],53375:[a(71725,53376)],
 53372:[a(71722,53378,completes=19012)],53376:[a(71724,53379,completes=19012)],
 53378:[reply(71728,startsQuest=2492,params=[[34,2492]],teleport=192545798,cell=298)],
 53379:[reply(71729,startsQuest=2492,params=[[34,2492]],teleport=192545798,cell=298)]
},gate='(Qa=2491&Qo>19001)|(Qf=2491&Qa!2492&Qf!2492)',
openings=[dict(after=2491,message=53378),since(19011,53368),since(19003,53323),since(19002,53320)])
team=next(t for t in data['teams'] if t['trainer']==7678)
assert team['life']==300 and len(team['summons'])==4
fights=[dict(npc=7186,map=arena,reply=71665,criterion='Qa=2491&Qo>19001&Qo=19002',
             monsters=[dict(monster=7678,grade=0)]+team['summons'],solo=True,endsWhenOnly=[7678],
             why="Osatopia II. Fallanster, opening level 74428. DPLN Astrub sous toutes ses couleurs."),
        dict(npc=7210,map=189530123,reply=71683,criterion='Qa=2491&Qo>19006&Qo=19007&Ue!-2491005',
             monsters=[dict(monster=7701,grade=0)],solo=True,marks=-2491005,
             why='Astrub abduction, solo encounter. Single opponent inferred from the dialogue.')]
# Three independent interviews, then the bandit, two inspections and the ordered trail.
astrub(7208,188744199,345,53293,{
 53293:[a(71705,53358,afterObjective=19003,completes=19004),reply(71637)],
 53358:[a(71704,53359)],53359:[a(71703,beforeObjective=19005),a(71707,53360,afterObjective=19005,beforeObjective=19006)],
 53360:[a(71706,afterObjective=19005,completes=19006)],
 53361:[a(71710,53362)],53362:[a(71709,53363)],53363:[a(71708,marks=-2491006)],
 53365:[a(71714,53366,afterElement=-2491010),a(71716,53367,afterElement=-2491011)],
 53366:[a(71715,completes=19011)],53367:[a(71713,completes=19011)]
},gate='Qa=2491&Qo>19003&Qo=19011',
openings=[since(19010,53365),since(19008,53361),since(19004,53359)])
astrub(7211,188744199,348,53333,{
 53333:[a(71682,53334,beforeElement=-2491001,beforeObjective=19005),a(71712,53364,afterObjective=19007,beforeObjective=19008)],
 53334:[a(71681,marks=-2491001)],53364:[a(71711,completes=19008)]
},gate='Qa=2491&Qo>19004&Qo=19008')
for i,(n,m,msg,last) in enumerate([(7219,188743687,53324,71672),(7218,188743684,53327,71675),(7216,188745734,53330,71678)]):
 flag=-2491002-i
 others=[-2491002-j for j in range(3) if j!=i]
 both='&'.join(f'Ue={j}' for j in others)
 missing='('+'|'.join(f'Ue!{j}' for j in others)+')'
 astrub(n,m,342,msg,{
   msg:[a(last+2,msg+1)],msg+1:[a(last+1,msg+2)],
   msg+2:[a(last,marks=flag,criterion=missing),
          a(last,marks=flag,criterion=both,completes=19005)]
 },gate=f'Qa=2491&Qo>19004&Qo=19005&Ue=-2491001&Ue!{flag}')
astrub(7210,189530123,342,53335,{
 53335:[a(71685,53336)],53336:[a(71683,beforeElement=-2491005),reply(71684)],
 53337:[a(71690,53338)],53338:[a(71689,53339)],53339:[a(71688,53340)],
 53340:[a(71687,53341)],53341:[a(71686,afterElement=-2491005,completes=19007)]
},gate='Qa=2491&Qo>19006&Qo=19007',openings=[marked(-2491005,53337)])
for i,(m,r) in enumerate([(190843393,71691),(190578690,71692),(190578692,71693)]):
 msg=53342 if i<2 else 53343
 astrub(7217,m,342,msg,{msg:[a(r,**(dict(marks=-2491007-i) if i<2 else dict(completes=19009)))]},
        gate=f'Qa=2491&Qo>19008&Qo=19009&Ue={-2491006-i}&Ue!{-2491007-i}')
astrub(7209,190578692,345,53344,{
 53344:[a(71699,53345)],53345:[a(71698,53346)],
 53346:[a(71697,53347),a(71696,53348)],
 53347:[a(71694,53357)],53357:[a(71702,completes=19010,marks=-2491010)],
 53348:[a(71695,53349)],53349:[a(71701,53350)],53350:[a(71700,completes=19010,marks=-2491011)]
},gate='Qa=2491&Qo>19009&Qo=19010')

# Amakna. Archive pair IDs are per speaker, not per quest.
def flow(q,n,m,cell,first,answers,gate=None,openings=()):
 npc(n,m,cell,first,answers,criterion=gate or f'Qa={q}')
 dialogues[-1]['openings']=list(openings)
def chain(q,msg,replies,**end):
 return {msg+i:[reply(r,msg+i+1,quest=q) if i<len(replies)-1 else reply(r,quest=q,**end)] for i,r in enumerate(replies)}
def interviews(q,prev,target,key,stops):
 for i,(n,m,msg,last,count) in enumerate(stops):
  others=[key-j for j in range(len(stops)) if j!=i]
  both='&'.join(f'Ue={j}' for j in others)
  missing='('+'|'.join(f'Ue!{j}' for j in others)+')'
  lines=chain(q,msg,list(range(last+count-1,last-1,-1)),marks=key-i,criterion=missing)
  lines[msg+count-1].append(reply(last,quest=q,marks=key-i,criterion=both,completes=target))
  flow(q,n,m,345 if n==7293 else 342,msg,lines,f'Qa={q}&Qo={target}&Ue!{key-i}'+(f'&Qo>{prev}' if prev else ''))
def arena_gate(q,nextq,prev,enter,outside,inside,entry,trainer,boss,fight,win,hp):
 ready=f'Qa={q}&Qo>{prev}'
 gate=ready+f'|(Qf={q}&Qa!{nextq}&Qf!{nextq})'
 flow(q,7212,outside,285,53316,{53316:[
  reply(entry,quest=q,afterObjective=prev,completes=enter,teleport=inside,cell=296),
  reply(entry,quest=q,afterObjective=enter,teleport=inside,cell=296),
  reply(entry,quest=q,afterQuest=True,beforeQuest=nextq,teleport=inside,cell=296)]},gate)
 flow(q,7212,inside,369,53316,{53316:[reply(71663,teleport=outside,cell=298 if q==2495 else 339)]},gate=f'Qa={q}|Qf={q}')
 team=next(t for t in data['teams'] if t['trainer']==boss)
 assert team['life']==hp and len(team['summons'])==4
 fights.append(dict(npc=trainer,map=inside,reply=fight,criterion=f'Qa={q}&Qo>{enter}&Qo={win}',
                    monsters=[dict(monster=boss,grade=0)]+team['summons'],solo=True,endsWhenOnly=[boss],
                    why=f"Osatopia II. Quest {q}, trainer {boss}. Opening spell, rank 2."))
def sinceq(q,objectives):
 return [dict(quest=q,objective=o,message=msg) for o,msg in objectives]
def nextq(r,q,**kw):
 return reply(r,startsQuest=q,params=[[34,q]],**kw)
def b(r,link=0,**fields):
 return reply(r,link,quest=2492,**fields)
interviews(2492,0,19073,-2492001,[(7286,68553218,53656,71992,3),(7287,68552195,53662,71998,3),(7294,68552194,53659,71995,3)])
arena_gate(2492,2496,19073,19074,95683075,222562316,71658,7187,7679,71755,19075,930)
flow(2492,7187,222562316,315,53400,{
 53400:[b(71755,afterObjective=19074,beforeObjective=19075),reply(71756)],
 53402:[b(71758,53712,afterObjective=19075,completes=19076,givesAlteration=401,takesAlterations=[400])],
 53712:[b(72039,53713)],53713:[b(72038,53714)],53714:[b(72037,53715)],
 53715:[b(72036,53716)],53716:[b(72035,53717)],53717:[b(72034,53718)],
 53718:[b(72033,teleport=95683075,cell=339)],
 53719:[b(72061,53738,afterObjective=19082,completes=19083)],
 53738:[reply(72060,53739)],53739:[reply(72059,53740)],53740:[reply(72058,53741)],
 53741:[nextq(72057,2496,teleport=95683075,cell=339)]
},gate='(Qa=2492&Qo>19074)|(Qf=2492&Qa!2496&Qf!2496)',
openings=[dict(after=2492,message=53738)]+sinceq(2492,[(19082,53719),(19076,53712),(19075,53402)]))
interviews(2492,19076,19077,-2492004,[(7291,68420099,53709,72030,3),(7292,68419587,53705,72026,4),(7293,68420101,53701,72022,4)])
flow(2492,7201,68423176,342,53676,chain(2492,53676,list(range(72014,72006,-1)),completes=19078),'Qa=2492&Qo>19077&Qo=19078')
flow(2492,7233,88082200,342,53689,{53689:[b(72021,53695)],**chain(2492,53695,list(range(72020,72014,-1)),completes=19079)},'Qa=2492&Qo>19078&Qo=19079')
flow(2492,7176,88080665,342,53665,{
 53665:[b(72001,53666),b(72002,53720),b(72004,53667)],
 53666:[],53720:[],53667:[b(72003,completes=19080,teleport=222566400,cell=296)],
 53668:[b(72005,teleport=222566400,cell=296)]
},'Qa=2492&Qo>19079&Qo=19081',sinceq(2492,[(19080,53668)]))
flow(2492,7176,222566400,345,53669,{53669:[reply(72006,teleport=88080665,cell=298)]},'Qa=2492|Qf=2492')
flow(2492,7289,222566400,315,53721,chain(2492,53721,list(range(72050,72039,-1)),completes=19081),'Qa=2492&Qo>19080&Qo=19081')
flow(2492,7201,88082200,342,53685,{
 53685:[b(72056,53733)],**chain(2492,53733,list(range(72055,72050,-1)),completes=19082)
},'Qa=2492&Qo>19081&Qo=19082')

# Bonta. Choosing to cooperate skips the fight, with different reports.
def d(r,link=0,**fields):
 return reply(r,link,quest=2496,**fields)
flow(2496,7280,212598786,342,53516,{
 53516:[d(71893,53517,beforeObjective=19043),d(71959,afterObjective=19043,beforeObjective=19045,teleport=222566402,cell=296)],
 53517:[d(71892,53518)],53518:[d(71891,teleport=222566402,cell=296)]
},'Qa=2496&Qo=19045')
flow(2496,7280,222566402,369,53516,{53516:[reply(71894,teleport=212598786,cell=298)]})
flow(2496,7123,222566402,315,53520,{
 **chain(2496,53520,list(range(71903,71896,-1)),completes=19043),
 53533:[d(71911,53534)],53534:[d(71910,53535)],
 53535:[d(71909,afterObjective=19044,teleport=222566406,cell=296)]
},'Qa=2496&Qo=19045',sinceq(2496,[(19044,53533)]))
flow(2496,7259,222566402,342,53527,chain(2496,53527,list(range(71908,71903,-1)),completes=19044),
 'Qa=2496&Qo>19043&Qo=19044')
flow(2496,7123,222566406,315,53532,{
 53532:[d(71916,53536)],**chain(2496,53536,[71915,71914,71913,71912],completes=19045,teleport=212598786,cell=298)})
arena_gate(2496,2497,19045,19046,219152386,222560266,71659,7188,7680,71895,19047,1800)
flow(2496,7188,222560266,315,53397,{
 53397:[d(71750,53519,afterObjective=19046,beforeObjective=19047)],
 53519:[d(71895,beforeObjective=19047),reply(71896)],
 53398:[d(71752,53541,afterObjective=19047,completes=19048,givesAlteration=402,takesAlterations=[400,401])],
 53541:[d(71919,53542,beforeObjective=19050),d(71940,53559,afterObjective=19050,afterElement=-2496002),d(71937,53557,afterObjective=19050,afterElement=-2496003)],
 53542:[d(71918,53543)],53543:[d(71917,teleport=219152386,cell=339)],
 53559:[d(71939,53560)],53560:[d(71938,completes=19051,teleport=219152386,cell=339)],
 53557:[d(71936,53558)],53558:[d(71935,completes=19051,teleport=219152386,cell=339)]
},'Qa=2496&Qo>19046&Qo=19051',sinceq(2496,[(19048,53541),(19047,53398)]))
# Preserve Danathor's ordinary business. Extend the existing dialogue on this map.
def bonta_office(trees):
 from copy import deepcopy
 office=deepcopy(next(t for t in trees['dialogues'] if t['npc']==6364 and t.get('map',0)==0))
 office['map']=219153408
 office['openings'][:0]=[dict(quest=2496,criterion='Qo>19048&Qo=19050',message=53544)]
 say(office,53544,d(71922,53545,beforeObjective=19049),d(71920,afterObjective=19049,beforeObjective=19050,teleport=219285504,cell=296))
 say(office,53545,d(71921,53546))
 say(office,53546,d(71920,completes=19049,teleport=219285504,cell=296))
 trees['dialogues'].append(office)
flow(2496,7281,219285504,315,53547,{
 **chain(2496,53547,list(range(71929,71923,-1))),
 53552:[d(71924,53553)],
 53553:[d(71930,53554),d(71933,53555)],53554:[d(71934,beforeElement=-2496002)],
 53555:[d(71932,53556)],53556:[d(71931,completes=19050,marks=-2496003,teleport=219153408,cell=298)]
},'Qa=2496&Qo>19049&Qo=19050&Ue!-2496002')
fights.append(dict(npc=7281,map=219285504,reply=71934,criterion='Qa=2496&Qo>19049&Qo=19050&Ue!-2496002',
 monsters=[dict(monster=7727,grade=0) for _ in range(2)],solo=True,marks=-2496002,winMap=219153408,winCell=298,
 why="Danathor. The guard template is 7727. The number of guards is inferred."))
arrivals=[{'quest': 2490, 'objective': 18996, 'kind': 'enter', 'map': 153880835, 'afterObjectives': [18995], 'why': 'The Incarnam departure area [4,-3] precedes the conversation and duel. The capture shown at the previous stop must already be registered. https://www.dofuspourlesnoobs.com/bienvenue-en-osatopia.html'}, {'quest': 2493, 'objective': 19028, 'kind': 'enter', 'map': 206308353, 'why': 'The discovery has no map in the catalogue. At [21,-30] the unique outdoor map is Forbidden Inn Doors, also used by the next conversation. https://www.dofuspourlesnoobs.com/rien-n-est-tout-noir-ni-tout-blanc.html'}, {'quest': 2494, 'objective': 19016, 'kind': 'enter', 'map': 218106884, 'afterObjectives': [19015], 'why': 'The league hall is inside the building at [-13,-29]. Visiting the exterior or entering early cannot replace winning the entrance challenge. https://www.dofuspourlesnoobs.com/en-ligue-et-contre-tous.html'}, {'quest': 2496, 'objective': 19042, 'kind': 'enter', 'map': 212598786, 'why': 'Reach the academy at [-34,-57]. Meeting the researcher inside belongs to the next objective. https://www.dofuspourlesnoobs.com/le-paradis-des-bestiologues.html'}, {'quest': 2497, 'objective': 19085, 'kind': 'enter', 'map': 170133510, 'why': 'The first stop in Sufokia is the palace at [23,24]. The conversation on that map is a separate objective. https://www.dofuspourlesnoobs.com/au-nom-du-progres.html'}]
bindings=[
 dict(quest=2494,objective=19023,kind='click',elements=[dict(map=222565384,element=534450)],afterObjectives=[19072]),
 dict(quest=2494,objective=19015,kind='beat',map=222568450,monster=7706,afterObjectives=[19014]),
 dict(quest=2493,objective=19033,kind='beat',map=206308353,monster=7711,afterObjectives=[19032]),
 dict(quest=2493,objective=19038,kind='beat',map=209455112,monsters=[7710,7707],afterObjectives=[19037]),
 dict(quest=2495,objective=19055,kind='enter',map=216925697,afterObjectives=[19054]),
 dict(quest=2495,objective=19062,kind='click',allElements=True,afterObjectives=[19061],criterion='Ue=-2495003',
      elements=[dict(map=222565382,element=e) for e in [534560,534561,534562]]),
 dict(quest=2495,objective=19064,kind='beat',map=222565382,monsters=[7712,7713],allMonsters=True,afterObjectives=[19062]),
 dict(quest=2495,objective=19070,kind='enter',map=222565378,afterObjectives=[19064],criterion='Ue=-2495004'),
 dict(quest=2495,objective=19065,kind='beat',lost=True,map=222565378,monster=7709,afterObjectives=[19070])]
for binding in bindings:binding['why']="Osatopia II. https://www.dofuspourlesnoobs.com/"+('en-ligue-et-contre-tous' if binding['quest']==2494 else 'l-enfer-des-alteres' if binding['quest']==2495 else 'rien-n-est-tout-noir-ni-tout-blanc')+'.html'
extra('content/quests/objectives.json','bindings',bindings+[dict(quest=2496,objective=19050,kind='beat',monster=7727,
 map=219285504,afterObjectives=[19049],why='Danathor refusal only. https://www.dofuspourlesnoobs.com/le-paradis-des-bestiologues.html')])
flow(2496,7123,212598786,315,53532,{
 53532:[d(71944,53564,afterElement=-2496002),d(71943,53561,afterElement=-2496003)],
 53564:[d(71948,53565)],53565:[d(71947,53566)],53566:[d(71946,53567,completes=19052)],
 53567:[reply(71950,53568)],53568:[nextq(71949,2497)],
 53561:[d(71942,53562,completes=19052)],53562:[reply(71941,53563)],53563:[nextq(71945,2497)]
},'(Qa=2496&Qo>19051)|(Qf=2496&Qa!2497&Qf!2497)',[dict(after=2496,message=53567)])

# Sufokia
def v(r,link=0,**fields):
 return reply(r,link,quest=2497,**fields)
flow(2497,7288,90708481,342,53745,{
 53745:[v(72068,53746,beforeObjective=19085),v(72070,afterObjective=19085,teleport=170133510,cell=296),
        reply(72070,quest=2497,afterQuest=True,beforeQuest=2495,teleport=170133510,cell=296)],
 53746:[v(72067,53747)],53747:[v(72066,teleport=170133510,cell=296)]
},'Qa=2497|(Qf=2497&Qa!2495&Qf!2495)')
flow(2497,7288,170133510,345,53748,{53748:[reply(72069,teleport=90708481,cell=339)]},'Qa=2497|Qf=2497')
flow(2497,7285,170133510,315,53791,{
 **chain(2497,53791,list(range(72126,72118,-1)),completes=19086),
 53798:[v(72119,beforeObjective=19086,completes=19086),v(72131,53799,afterObjective=19089)],
 53799:[v(72130,53800)],53800:[v(72129,53801)],53801:[v(72128,53802,completes=19090)],
 53802:[nextq(72127,2495)]
},'Qa=2497|(Qf=2497&Qa!2495&Qf!2495)',[dict(after=2497,message=53802)]+sinceq(2497,[(19086,53798)]))
arena_gate(2497,2495,19086,19087,90708481,222561290,71661,7190,7682,71753,19088,3100)
flow(2497,7190,222561290,315,53399,{
 53399:[v(71753,afterObjective=19087,beforeObjective=19088),reply(71754)],
 53401:[v(71757,53786,afterObjective=19088,completes=19089,givesAlteration=403,takesAlterations=[400,401,402])],
 **chain(2497,53786,[72118,72117,72116,72115],teleport=90708481,cell=339)
},'Qa=2497&Qo>19087',sinceq(2497,[(19089,53786),(19088,53401)]))

# Brakmar. Prison and its stairway use separate maps.
def h(r,link=0,**fields):
 return reply(r,link,quest=2495,**fields)
def brak(n,m,c,msg,answers,condition,openings=()):
 flow(2495,n,m,c,msg,answers,'Qa=2495&'+condition,openings)
def markq(element,message):
 return dict(quest=2495,afterElement=element,message=message)
def encounter(n,m,r,criterion,trainers,mark=0,allies=()):
 def side(ids):
  group=[]
  for trainer in ids:
   t=next(t for t in data['teams'] if t['trainer']==trainer)
   group.extend([dict(monster=trainer,grade=0)]+t['summons'])
  return group
 fights.append(dict(npc=n,map=m,reply=r,criterion=criterion,monsters=side(trainers),solo=True,
    endsWhenOnly=trainers,allies=side(allies),marks=mark,why="INFERRED. Teams from starting spells. https://www.dofuspourlesnoobs.com/"+("en-ligue-et-contre-tous" if "2494" in criterion else "rien-n-est-tout-noir-ni-tout-blanc" if "2493" in criterion else "l-enfer-des-alteres")+".html"))
militia,sewer,inn,top,prison=212862464,216925697,219546882,222565378,222565382
brak(7224,militia,315,53469,chain(2495,53469,[71832,71831,71830,71829,71828,71827],completes=19054),'Qo>19053&Qo=19054')
brak(7173,sewer,342,53477,{
 **chain(2495,53477,[71836,71835,71834,71841,71840,71838,71839,71837],completes=19056),
 **chain(2495,53485,[71833,71844,71843,71842],completes=19060)
},'Qo>19055&Qo=19060',sinceq(2495,[(19059,53485)]))
arena_gate(2495,2493,19056,19057,militia,222562314,71660,7189,7681,71748,19058,4500)
brak(7189,222562314,342,53396,{
 53396:[h(71748,beforeObjective=19058),reply(71749)],
 53403:[h(71760,53404)],53404:[h(71759,53405,completes=19059,givesAlteration=404,takesAlterations=[400,401,402,403])],
 53405:[h(71762,53406)],53406:[h(71761,teleport=militia,cell=298)]
},'Qo>19057',sinceq(2495,[(19059,53405),(19058,53403)]))
brak(7234,inn,342,53489,{
 53489:[h(71849,53490,beforeObjective=19061),h(71845,afterObjective=19061,teleport=top,cell=296)],
 53490:[h(71848,53493)],53493:[h(71847,completes=19061,teleport=top,cell=296)]
},'Qo>19060&Qo=19066')
brak(7234,top,369,53489,{53489:[h(71846,teleport=inn,cell=310)]},'Qo>19061&Qo=19064')
brak(7173,top,315,53515,{
 53515:[h(71890,marks=-2495001)],
 53589:[h(71970,53598)],53598:[h(71969,53599)],53599:[h(71968,beforeObjective=19065)]
},'Qo>19061&Qo=19065&(Ue!-2495001|Ue=-2495006)',[markq(-2495006,53589)])
brak(7244,prison,342,53575,chain(2495,53575,[71954,71953,71952,71951],marks=-2495002),
 'Qo>19061&Qo=19062&Ue=-2495001&Ue!-2495002')
brak(7173,prison,315,53580,{
 **chain(2495,53580,[71958,71957,71956],marks=-2495003),
 53590:[h(71962,marks=-2495004)]
},'Qo>19061&Qo=19070&Ue=-2495002&(Ue!-2495003|Qo>19064)',sinceq(2495,[(19064,53590)]))
brak(7236,prison,342,53584,{53584:[h(71961)]},'Qo>19062&Qo=19064')
brak(7235,prison,345,53586,{53586:[h(71960)]},'Qo>19062&Qo=19064')
for n,r in [(7236,71961),(7235,71960)]:
 encounter(n,prison,r,'Qa=2495&Qo>19062&Qo=19064',[7712,7713],allies=[7708])
brak(7189,top,345,53604,chain(2495,53604,[71976,71975,71974,71973],marks=-2495005),
 'Qo>19070&Qo=19065&Ue!-2495005')
brak(7181,top,285,53591,{
 53591:[h(71967,53592)],53592:[h(71966,53593)],53593:[h(71965,53594)],
 53594:[h(71964,53595)],53595:[h(71963,marks=-2495006)],
 53602:[h(71972,53603)],53603:[h(71971,marks=-2495007)],
 53613:[h(71980,marks=-2495009)],53618:[h(71984,53619)],53619:[h(71983,completes=19066)]
},'Qo>19070&Qo=19066&Ue=-2495005',
 [markq(-2495010,53618),markq(-2495008,53613)]+sinceq(2495,[(19065,53602)]))
encounter(7173,top,71968,'Qa=2495&Qo>19070&Qo=19065&Ue=-2495006',[7709],allies=[7708])
brak(7296,top,345,53652,chain(2495,53652,[71991,71990,71989],marks=-2495008),
 'Qo>19065&Qo=19066&Ue=-2495007&Ue!-2495008')
brak(7193,top,315,53615,{
 **chain(2495,53615,[71982,71981],marks=-2495010),
 53620:[h(71986,53621)],53621:[h(71985,teleport=218103808,cell=370)]
},'Qo>19065&Ue=-2495009',sinceq(2495,[(19066,53620)]))


# Pandala
def p(r,link=0,**fields):
 return reply(r,link,quest=2493,**fields)
def pan(n,m,c,msg,answers,condition,openings=()):
 flow(2493,n,m,c,msg,answers,'Qa=2493&'+condition,openings)
def markp(element,message):
 return dict(quest=2493,afterElement=element,message=message)
def panda_guard(trees):
 guard=next(t for t in trees['dialogues'] if t['npc']==5960 and t.get('map')==206308353)
 start=next(l for l in guard['lines'] if l['message']==43623)
 start['choices'][:0]=[p(71738,53408,afterObjective=19028,beforeObjective=19029,criterion='Qf=2149'),
                       p(71764,53407,afterObjective=19033,beforeObjective=19034)]
 say(guard,53408,p(71768,53409))
 say(guard,53409,p(71767,53410))
 say(guard,53410,p(71766,completes=19029))
 say(guard,53407,p(71763,teleport=211026944,cell=350))
plantala=209455112
pan(7175,plantala,342,53411,{
 **chain(2493,53411,[71775,71774,71773,71772,71771,71770],completes=19030),
 53418:[p(71779,53419,afterObjective=19030,beforeObjective=19032,criterion='PO=9686&PO>7290,4',completes=19031,completesAll=[19032],gives=29205)],
 **chain(2493,53419,[71778,71777,71776]),
 53422:[p(71782,53423)],53423:[p(71781,completes=19037)]
},'Qo>19029&(Qo=19032|(Qo>19036&Qo=19037))',sinceq(2493,[(19036,53422),(19030,53418)]))
pan(7220,206308353,342,53466,{
 53466:[p(71826,53467,holds=29205)],53467:[p(71824,holds=29205),reply(71825)]
},'Qo>19032&Qo=19033')
fights.append(dict(npc=7220,map=206308353,reply=71824,criterion='Qa=2493&Qo>19032&Qo=19033&PO=29205',solo=True,
                   monsters=[dict(monster=7711,grade=0)],why="Cybourgs. https://www.dofuspourlesnoobs.com/rien-n-est-tout-noir-ni-tout-blanc.html"))
arena_gate(2493,2494,19033,19034,211026944,222561292,71662,7191,7683,71740,19035,6500)
pan(7191,222561292,315,53389,{
 53389:[p(71740,beforeObjective=19035),reply(71741)],
 53390:[p(71745,53391)],53391:[p(71744,53392,completes=19036,givesAlteration=405,takesAlterations=[400,401,402,403,404])],
 53392:[p(71743,53393)],53393:[p(71742,teleport=211026944,cell=350)],
 53394:[p(71747,53395,afterObjective=19039)],53395:[p(71746,completes=19040,teleport=211026944,cell=350)]
},'Qo>19034&Qo=19040',sinceq(2493,[(19039,53394),(19036,53392),(19035,53390)]))
pan(7173,plantala,345,53424,{
 **chain(2493,53424,list(range(71791,71782,-1)),marks=-2493001),
 53443:[p(71801,53444)],53444:[p(71804,53456),p(71802,53445)],
 53445:[p(71803,53447)],53447:[p(71805)],53456:[p(71818,53457)],53457:[p(71817,53458)],53458:[p(71816,53459)],53459:[p(71815)],
 **chain(2493,53460,[71823,71822,71821,71820,71819],marks=-2493005)
},'Qo>19037&Qo=19039&Ue!-2493005',sinceq(2493,[(19038,53460)])+[markp(-2493002,53443)])
pan(7174,plantala,342,53433,{
 **chain(2493,53433,list(range(71800,71791,-1)),marks=-2493002),
 **chain(2493,53448,[71810,71809,71808,71806],completes=19039)
},'Qo>19037&Ue=-2493001&Qo=19039&(Ue!-2493002|Ue=-2493005)',sinceq(2493,[(19038,53448)]))
for r,boss in [(71805,7707),(71815,7710)]:
 encounter(7173,plantala,r,'Qa=2493&Qo>19037&Qo=19038&Ue=-2493002',[boss])
flow(2493,7193,218103808,315,53622,{
 53622:[h(71988,53623,completes=19067)],53623:[nextq(71987,2493)],
 53453:[p(71812,53454,criterion='PL>179',completes=19041),p(71812,53455,criterion='PL<180',completes=19041)],
 53454:[nextq(71814,2494,teleport=222568450,cell=370),reply(71813)],53455:[reply(71811)]
},'(Qa=2495&Qo>19066)|(Qf=2495&Qa!2493&Qf!2493)|(Qa=2493&Qo>19040)|(Qf=2493&Qa!2494&Qf!2494)',[
 dict(after=2493,criterion='PL>179',message=53454),dict(after=2493,message=53455),
 dict(quest=2493,objective=19040,message=53453),dict(after=2495,message=53623)])

# Osatopia II, DPLN en-ligue-et-contre-tous. Native objective maps, portal
# cells and destinations. Placement of speakers on walkable cells is inferred.
outside,hall,throne=222568450,218106884,222565384
def l(r,link=0,**fields):
 return reply(r,link,quest=2494,**fields)
# The second circuit is per character. Only victories in rank 2 count.
rematch='Qf=2494&Ue!-2494105'
four='&'.join(f'Ue={-2494100-i}' for i in range(1,5))
def league(n,m,c,msg,answers,condition,openings=(),again='',resume=0):
 gate='Qa=2494&'+condition
 if again:
  gate=f'({gate})|({again})'
  if resume: openings=[dict(after=2494,message=resume),*openings]
 flow(2494,n,m,c,msg,answers,gate,openings)
def challenge(n,m,r,trainer,gate,mark):
 encounter(n,m,r,gate,[trainer],mark)
 fights[-1]['monsters'][0]['grade']=1
league(7173,outside,315,53812,{
 53812:[l(72149,53813)],53813:[l(72148,53814)],53814:[l(72147,53815)],
 53815:[l(72146,53816,completes=19014)],53816:[l(72150,beforeObjective=19015),reply(72151)],
 **chain(2494,53817,[72155,72154,72153,72152],teleport=hall,cell=296),
 53821:[l(72152,teleport=hall,cell=296),reply(72152,criterion=rematch,teleport=hall,cell=296)]
},'Qo>19013',sinceq(2494,[(19016,53821),(19015,53817),(19014,53816)]),rematch,53821)
encounter(7173,outside,72150,'Qa=2494&Qo>19014&Qo=19015',[7706])
allfour='Qo>19017&Qo>19018&Qo>19019&Qo>19020'
league(7193,hall,315,53806,{
 53806:[l(72140,53808,criterion=allfour,beforeObjective=19021),l(72137,53807,criterion='Qo=19017|Qo=19018|Qo=19019|Qo=19020')],
 53807:[l(72136)],53808:[l(72139,53809)],53809:[l(72138,completes=19021,teleport=throne,cell=370)],
 53810:[l(72142,teleport=throne,cell=370),reply(72142,criterion=rematch+'&'+four,teleport=throne,cell=370)],53811:[l(72144,teleport=throne,cell=370)]
},'Qo>19016',sinceq(2494,[(19022,53811),(19021,53810)]),rematch+'&'+four,53810)
for m,n,msg,r,leave,trainer,objective in [
 (222565386,7182,53495,71853,71852,7690,19017),
 (222565388,7185,53496,71854,71855,7687,19020),
 (222566410,7184,53498,71859,71858,7688,19019),
 (222566412,7183,53497,71857,71856,7689,19018)]:
 gate=f'Qo>19016&Qo={objective}'
 mark=-2494100-(objective-19016)
 again=f'{rematch}&Ue!{mark}'
 league(n,m,315,msg,{msg:[l(r,beforeObjective=objective),reply(r,criterion=again),reply(leave)]},gate,again=again)
 challenge(n,m,r,trainer,again,mark)
 encounter(n,m,r,'Qa=2494&'+gate,[trainer])
final_gate=rematch+'&'+four
league(7181,throne,315,53499,{
 53499:[l(71861,beforeObjective=19022),reply(71861,criterion=final_gate),reply(71860)],
 53642:[l(72160,53822)],**chain(2494,53822,[72159,72158,72157,72156],completes=19072)
},'Qo>19021&Qo=19072',sinceq(2494,[(19022,53642)]),final_gate,53499)
challenge(7181,throne,71861,7691,final_gate,-2494105)
encounter(7181,throne,71861,'Qa=2494&Qo>19021&Qo=19022',[7691])
league(7193,throne,345,53810,{
 53810:[l(72143,teleport=hall,cell=296),reply(72143,criterion='Qf=2494',teleport=hall,cell=296)],53811:[l(72145,teleport=hall,cell=296)]
},'Qo>19021',sinceq(2494,[(19022,53811)]),'Qf=2494',53810)

summit,sun,moon,dream=222569484,231,286,304
extra('content/interactives/teleports.json','passages',[
 dict(map=222565384,element=534450,cell=141,gfx=800707,type=0,skill=114,toMap=summit,toCell=344,
      criterion='Qa=2494&Qo>19072',why="INFERRED. Portal behind Erdnasyl, celestial dais with room for three NPCs. https://www.dofuspourlesnoobs.com/en-ligue-et-contre-tous.html")])
# End of the first league attempt. From the 2.69 NPC replies and Titles table.
# All three choices require the introductions. The final choice pays one title.
def finale(n,cell,msg,replies,prev,obj,choice,branch):
 league(n,summit,cell,msg,{
  **chain(2494,msg,replies,completes=obj),**branch
 },f'Qo>{prev}&(Qo={obj}|Qo>19026)',sinceq(2494,[(19026,choice)]))
def destiny(title):
 return dict(afterObjective=19026,beforeObjective=19027,completes=19027,givesTitle=title,teleport=218103808,cell=370)
finale(7223,sun,53854,[72190,72189,72188],19023,19024,53859,
 chain(2494,53859,[72193,72192,72191],**destiny(374)))
finale(7222,moon,53847,[72187,72186,72185,72184,72183,72182],19024,19025,53862,
 chain(2494,53862,[72197,72196,72195,72194],**destiny(375)))
finale(7221,dream,53827,[72166,72165,72164,72163,72162,72161],19025,19026,53833,{
 53833:[l(72171,53834)],53834:[l(72170,53836),l(72167,53835)],
 53836:[l(72169,53837)],53837:[l(72168,53843)],
 53835:[l(72173,53838)],53838:[l(72172,53839)],
 **chain(2494,53839,[72177,72176,72175,72174],**destiny(376)),
 **chain(2494,53843,[72178,72181,72180,72179],**destiny(376))})

extra('content/fights/npc_fights.json','fights',fights+[
 dict(npc=7201,map=153880835,reply=71619,criterion='Qa=2490&Qo>18997&Qo=18998',
      monsters=[dict(monster=7700,grade=0)]+duel['summons'],solo=True,endsWhenOnly=[7700],
      why="Osatopia II, spell 28286 grade 2 and DPLN Bienvenue en Osatopia.")])
npc(7123,192416776,329,53380,{
 53380:[intro(71734,53381,afterObjective=18999)],
 53381:[intro(71733,53382)],53382:[intro(71732,53383)],
 53383:[intro(71731,53384)],53384:[intro(71730,53385,afterObjective=18999,completes=19000)],
 53385:[reply(71735,53386,startsQuest=2491,params=[[34,2491]]),reply(71737)],
 53386:[reply(71737)]},criterion='(Qa=2490&Qo>18999)|(Qf=2490&Qa!2491&Qf!2491)')
dialogues[-1]['openings']=[dict(after=2490,message=53385)]
def references(spawns,dialogues):
 by_npc={row['id']:row for row in data['npcs']}
 seen=set()
 assert len(spawns)==len(dialogues)
 for actor,tree in zip(spawns,dialogues):
  pair=actor['npc'],actor['map']
  assert pair==(tree['npc'],tree['map']) and pair not in seen,pair
  seen.add(pair)
  entry=by_npc[actor['npc']]
  lines={k for k,_ in entry['dialogMessages']}
  replies={k for k,_ in entry['dialogReplies']}
  quests=set()
  for line in tree['lines']:
   if line['message'] not in lines:raise ValueError((pair,'message',line['message']))
   for answer in line['choices']:
    if answer['reply'] not in replies:raise ValueError((pair,'reply',answer['reply']))
    for field in ('quest','startsQuest'):
     if answer.get(field) in guides:quests.add(answer[field])
  for q in guides:
   if str(q) in actor.get('criterion',''):quests.add(q)
  if not quests:raise ValueError((pair,'missing source'))
  links=' '.join(evidence(q) for q in sorted(quests))
  actor['why']='INFERRED. Placement on a walkable cell in the Unity map. '+links
  tree['why']='INFERRED. 2.69 NPC messages and replies, reconstructed branches. '+links
references(spawns,dialogues)
# Nhinfermiere Joelle is in the upper room with Sophrie. Cell inferred in the
# Unity map from the end of the counter. Only the captured Incarnam species.
trade_source = ('https://www.dofuspourlesnoobs.com/temporis-osatopia2.html '
                'https://www.gamosaurus.com/jeux/dofus/dofus-temporis-8-taux-dechange-des-alteres-en-osatons '
                'https://www.millenium.org/guide/407271.html')
joelle = next(x for x in data['npcs'] if x['id']==6770)
assert joelle['actions']==[2,3] and joelle['dialogMessages'][0][0]==51138 and joelle['dialogReplies'][0][0]==68623
npc(6770,218105856,328,51138,{51138:[reply(68623)]})
spawns[-1]['why']='INFERRED. Upper room, beside the counter on Unity map 218105856. '+trade_source
dialogues[-1]['why']='2.69.3.9 NPC 6770, greeting and exit. '+trade_source
# The seven specimens can first be captured in a level-1 subarea.
rates = {7414:2,7416:6,7417:2,7418:2,7419:2,7421:4,7422:4}
offers = []
for variant in data['variants']:
 for outcome in variant['outcomes']:
  reward = rates[outcome['species']] * (3 if 4958 in outcome['states'] else 1)
  offers.append(dict(takes=[dict(item=outcome['item'],count=1)],gives=[dict(item=27068,count=reward)]))
if len(set(r['takes'][0]['item'] for r in offers))!=14:raise ValueError('Incarnam barter data')
extra('content/npcs/barters.json','barters',[dict(npc=6770,recipes=offers,why='Incarnam only, rarity and Kroma multiplier. '+trade_source)])
extra('content/npcs/spawns.json','spawns',spawns)
file='content/npcs/dialogues.json'
trees=read(file)
portal=next(t for t in trees['dialogues'] if t['npc']==4398 and t['map']==153880835)
portal['openings'].append(dict(quest=2490,objective=18999,message=30636))
bonta_office(trees)
panda_guard(trees)
trees['dialogues'].extend(dialogues)
save(file,trees)
extra('content/quests/criteria.json','criteria',[{'quest':2456,'criterion':'SC=5&Qf=2490','why':'Sophrie Louth requires the introductory quest. https://www.dofuspourlesnoobs.com/l-opportunite-d-un-jour.html'}])
file='datos/quests_3.6.10.10.json'
qa=read(file)
qa['quests']['2456']['givers']=[[6777,218105856]]
qa['quests']['2490']['givers']=[[7193,temple],[7193,arrival]]
qa['quests']['2491']['givers']=[[7123,192416776]]
assert qa['objectives']['19000']['map']==191106048
qa['objectives']['19000']['map']=192416776
qa['quests']['2492']['givers']=[[7186,222564364]]
qa['quests']['2496']['givers']=[[7187,222562316]]
qa['quests']['2497']['givers']=[[7123,212598786]]
qa['quests']['2495']['givers']=[[7285,170133510]]
qa['quests']['2493']['givers']=[[7193,218103808]]
qa['quests']['2494']['givers']=[[7193,218103808]]


save(file,qa)
file='datos/alterations_3.6.10.11.json'
alts=read(file)
for a in data['alterations']:
 assert str(a['id']) not in alts['alterations']
 alts['alterations'][str(a['id'])]=dict(category=a['categoryId'],nameId=a['nameId'],criterion=a['criteria'],effects=[[e[k] for k in ('effectId','diceNum','diceSide','value')] for e in a['possibleEffects']])
save(file,alts)
print('staged',len(dialogues))
