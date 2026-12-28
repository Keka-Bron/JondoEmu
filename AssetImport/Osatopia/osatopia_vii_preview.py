"""Create a separate Temporis VII QA dialogue overlay from a patched checkout.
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
if data.get("revision")!="9217317bf5f5320d2cb33336f29e9298cb661544" or data.get("season")!=7:
 raise ValueError("Unexpected data revision")
out.mkdir(parents=True,exist_ok=False)
def read(file):
 return json.loads((base/file).read_text('utf-8-sig'))
def save(file,content):
 p=out/file
 p.parent.mkdir(parents=True,exist_ok=True)
 with p.open('x',encoding='utf8') as stream:
  json.dump(content,stream,ensure_ascii=False,separators=(',',':'))
# One certificate and one playable inventory object per completed adoption.
from osatopia_vii import ADOPTIONS
gifts = {n:(paper,item) for n,paper,item,spell,mob in ADOPTIONS}
expected = 151 if 'regions' in data else 4
deck = {x['item'] for x in data['deck']}
if len(deck)!=expected or len(data['deck'])!=expected or not {item for _,item in gifts.values()} <= deck:
 raise ValueError('Inconsistent VII starter items')
why=("INFERRED. VII only. Objectives 18601/18602, actors 5552 and 6786-89, "
     "adoption papers 27206-09. Current tutorial map and Ganymede. "
     "https://www.millenium.org/guide/392071.html "
     "https://teckium.fr/quetes-dofus/quete/2462-altere-go/")
temple=241441793
pen=241439745
arrival=241443329
forms=[
 # npc, message, choose, leave, deed, ask, description, back, close
 (6786,51124,68592,68589,27206,68601,51131,68602,68603),
 (6787,51125,68591,68610,27208,68598,51129,68599,68600),
 (6788,51126,68593,68611,27209,68607,51193,68723,68724),
 (6789,51127,68594,68612,27207,68604,51132,68609,68608)]
actors={a["id"]:a for a in data["npcs"]}
deeds={a["id"]:a for a in data["items"]}
sp=read("content/npcs/spawns.json")
di=read("content/npcs/dialogues.json")
def add(n,cell,msg,lines,criterion):
 keys={k for k,_ in actors[n]['dialogMessages']}
 answers={k for k,_ in actors[n]['dialogReplies']}
 for k,options in lines.items():
  assert k in keys,(n,k,keys)
  for r in options:
   assert r["reply"] in answers and ("next" not in r or r["next"] in keys),r
 # Unity starts with two mandatory fights. Present the choice before Hoboulo,
 # once Ganymede can actually answer. Keep an interrupted adoption recoverable
 # in Darm's room, with the same per-character quest and inventory guards.
 for room,where,gate in ((pen,244 if n==5552 else 284+n-6786,"Qo=19251&" if n==5552 else ""),
                         (temple,cell,""),
                         # Leaving the Unity tutorial lands here, bypassing both rooms.
                         (arrival,268 if n==5552 else 398+n-6786,"")):
  if any(s["map"]==room and s["npc"]==n for s in sp["spawns"]):
   raise ValueError(f"Duplicate starter NPC {n} on {room}")
  sp["spawns"].append(dict(npc=n,map=room,cell=where,orientation=3,criterion=gate+criterion,why=why))
  di["dialogues"].append(dict(npc=n,map=room,opening=msg,why=why,
      lines=[dict(message=k,choices=v) for k,v in lines.items()]))
info=[]
lines={
 40441:[dict(reply=52679,startsQuest=2462,params=[[34,2462]],next=51016),
        dict(reply=68609,next=51128)],
 51016:[dict(reply=68595)],51128:info}
for offset,(actor,msg,choose,leave,doc,ask,desc,back,close) in enumerate(forms):
 paper,token=gifts[actor]
 assert doc==paper and deeds[token]['typeId']==261
 assert deeds[doc]["typeId"]==225 and not deeds[doc]["possibleEffects"]
 info.append(dict(reply=ask,next=desc))
 lines[desc]=[dict(reply=back,next=51128),dict(reply=close)]
 add(actor,200+offset,msg,{msg:[dict(reply=choose,quest=2462,beforeObjective=18601,completes=18601,gives=doc,alsoGives=[token]),
                                 dict(reply=leave)]},'Qa=2462&Qo=18601')
add(5552,241,40441,lines,'Qa!2462&Qf!2462')
# Reuse the native template and conversation without editing tutorial replies.
gany=next(r for r in sp["spawns"] if r["npc"]==7581 and r["map"]==temple)
assert gany["criterion"]=="Qa=1630&Qo>10016"
gany["criterion"]="("+gany["criterion"]+")|(Qa=2462&Qo>18601)"
gany["why"]=why
# Only offer travel once Darm's original exit condition holds. Quest 1630
# begins before meeting Darm, so checking only that it is active skips class.
at_pen=next(r for r in di["dialogues"] if r["npc"]==7581 and r.get("map")==pen)
farewell=next(x for x in at_pen["lines"] if x["message"]==60411)
assert [o["reply"] for o in farewell["choices"]]==[83103,83104]
tree=next(r for r in di["dialogues"] if r["npc"]==7581 and r["map"]==temple)
for msg,ack in [(57149,77750),(60660,83635)]:
 entry=next(x for x in tree["lines"] if x["message"]==msg)
 assert len(entry["choices"])==1 and entry["choices"][0]["reply"]==ack
 entry["choices"][0]["criterion"]="Qa=1630&Qo>10016"
 entry["choices"].insert(0,dict(reply=ack,quest=2462,afterObjective=18601,criterion="Qa=2462&Qo>18601&(Qa!1630|Qo<10016)"))
save("content/npcs/spawns.json",sp)
save("content/npcs/dialogues.json",di)
ob=read("content/quests/objectives.json")
# A normal exchange with Ganymede should count even if the player already
# started or finished 1631. Leave his existing replies and travel intact.
dofusarium=next(r for r in di["dialogues"] if r["npc"]==7581 and r.get("map")==arrival)
acknowledgements=[77751,83200,77755,77754,77745]
assert set(acknowledgements) <= {c["reply"] for line in dofusarium["lines"] for c in line["choices"]}
ob["bindings"].append(dict(quest=2462,objective=18602,kind="reply",replies=[83103,83104,77750,83635]+acknowledgements,npc=7581,afterObjectives=[18601],why=why))
save("content/quests/objectives.json",ob)
qt=read("datos/quests_3.6.10.10.json")
qt["quests"]["2462"]["givers"]=[[5552,pen],[5552,temple],[5552,arrival]]
save("datos/quests_3.6.10.10.json",qt)
print('Temporis VII: four adoption choices with their corresponding summons')
