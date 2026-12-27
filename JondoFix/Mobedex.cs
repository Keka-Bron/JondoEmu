using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Il2CppCore.UILogic.Components.Figma;
using UnityEngine.UIElements;
using static JondoFix.AdminItemsUi;

namespace JondoFix
{
    internal static class Mobedex
    {
        private static readonly Dictionary<int,string> Names=new();
        private static readonly Dictionary<int,string> Details=new();
        private static readonly Dictionary<int,int> Pictures=new();
        private static readonly Dictionary<int,int> Species=new();
        private static readonly Dictionary<int,string> Bonuses=new();
        private static readonly List<int> Team=new();
        private static readonly HashSet<int> Owned=new();
        private static WindowFigma window;
        private static VisualElement page;
        private static int selected, offset, bonus, filter;
        private static long character;
        private static string message="";
        private static Task<(int Code,string Body)> pending;
        private const int Size=12;

        internal static void Load(JsonElement data)
        {
            if (!data.TryGetProperty("mobedex",out var entries)) return;
            var texts=data.GetProperty("translations");
            string Text(int id) => texts.TryGetProperty((id%100000000).ToString(),out var t) && t.TryGetProperty("fr",out var f)
                ? f.GetString() : "—";
            var spells=data.GetProperty("spells").EnumerateArray().ToDictionary(x=>x.GetProperty("id").GetInt32());
            var forms=data.GetProperty("deck").EnumerateArray().ToDictionary(x=>x.GetProperty("item").GetInt32());
            foreach (var e in entries.EnumerateArray())
            {
                int normal=e.GetProperty("itemId").GetInt32();
                var skills=e.GetProperty("modsterActiveSpells").EnumerateArray().Select(x=>x.GetInt32()).Where(spells.ContainsKey);
                string info=string.Join("    /    ",skills.Select(x=>Text(spells[x].GetProperty("nameId").GetInt32())));
                foreach (var id in new[]{normal,e.TryGetProperty("itemIdKroma",out var k)?k.GetInt32():0})
                {
                    if (!forms.TryGetValue(id,out var form)) continue;
                    Names[id]=form.GetProperty("name").GetString();
                    Species[id]=normal;
                    Details[id]=info;
                    Pictures[id]=spells[form.GetProperty("spell").GetInt32()].GetProperty("iconId").GetInt32();
                }
            }
            foreach (var b in data.GetProperty("alterations").EnumerateArray())
                Bonuses[b.GetProperty("id").GetInt32()]=Text(b.GetProperty("nameId").GetInt32());
        }

        private static void Close()
        {
            window?.RemoveFromHierarchy();
            window=null; page=null; pending=null;
            character=0; Team.Clear(); Owned.Clear(); message="";
        }

        private static void Refresh(bool save)
        {
            if (pending!=null) return;
            var request=new Dictionary<string,object>{{"token",Token()}};
            if (save)
            {
                request["character"]=character;
                request["team"]=Team.ToArray();
            }
            pending=Task.Run(()=>PostAsync("mobedex",request));
            message=save?"Enregistrement…":"Chargement…";
            Draw();
        }

        internal static void Tick()
        {
            if (Names.Count==0) return;
            if (KeyPressed(k=>k.f8Key))
            {
                if (window!=null) { Close(); return; }
                var layer=FindLayer();
                if (layer==null) return;
                window=new WindowFigma(true,"Mobédex","",true);
                window.name="JondoMobedex";
                window.showCloseButton=true;
                window.style.position=new StyleEnum<Position>(Position.Absolute);
                window.style.width=new StyleLength(860f);
                window.style.height=new StyleLength(572f);
                window.style.left=new StyleLength(Math.Max(0,(layer.resolvedStyle.width-860f)/2));
                window.style.top=new StyleLength(Math.Max(0,(layer.resolvedStyle.height-572f)/2));
                page=new VisualElement();
                page.style.paddingLeft=new StyleLength(22f);
                page.style.paddingTop=new StyleLength(16f);
                window.Add(page); layer.Add(window); window.BringToFront(); KeepEvents(window);
                window.header?.rightButton?.add_Clicked(Do(Close));
                offset=filter=0;
                Refresh(false);
            }
            if (window==null) return;
            if (KeyPressed(k=>k.escapeKey)) { Close(); return; }
            if (pending==null || !pending.IsCompleted) return;
            var reply=pending.Result;
            pending=null;
            if (reply.Code==200)
            {
                using var doc=JsonDocument.Parse(reply.Body);
                var state=doc.RootElement;
                character=state.GetProperty("character").GetInt64();
                bonus=state.GetProperty("bonus").GetInt32();
                Team.Clear(); Owned.Clear();
                foreach (var x in state.GetProperty("owned").EnumerateArray()) Owned.Add(x.GetInt32());
                foreach (var x in state.GetProperty("team").EnumerateArray()) Team.Add(x.GetInt32());
                message="Équipe synchronisée";
            }
            else message=reply.Code==409?"Équipe refusée. Vérifie ton sac et termine ton combat.":$"Collection hors ligne ({reply.Code})";
            Draw();
        }

        private static void Draw()
        {
            page.Clear();
            var tabs=Row(); page.Add(tabs);
            string[] filters={"Tous","Dans le sac","À obtenir","Kroma"};
            for (int i=0;i<filters.Length;i++)
            {
                int index=i;
                if (index==3 && !Species.Any(x=>x.Key!=x.Value)) continue;
                tabs.Add(FilterButton(filters[i],filter==i,true,()=>{filter=index;offset=0;Draw();}));
            }
            tabs.Add(Label($"  {Owned.Count}/{Names.Count}   {message}"));
            var ids=Names.Keys.Where(id=>filter switch {1=>Owned.Contains(id),2=>!Owned.Contains(id),
                3=>Species[id]!=id,_=>true}).OrderBy(id=>Names[id]).ToArray();
            if (offset>=ids.Length) offset=0;
            var grid=new VisualElement();
            grid.style.height=new StyleLength(214f);
            page.Add(grid);
            VisualElement row=null;
            int indexOnPage=0;
            foreach (int id in ids.Skip(offset).Take(Size))
            {
                if (indexOnPage++%3==0) { row=Row();grid.Add(row); }
                var cell=Row(); cell.style.width=new StyleLength(270f);
                var portrait=OsatopiaIcons.Preview(Pictures[id]);
                if (portrait!=null)
                {
                    var icon=new Image { sprite=portrait };
                    icon.style.width=new StyleLength(46f);icon.style.height=new StyleLength(46f);cell.Add(icon);
                }
                cell.Add(FilterButton((Team.Contains(id)?"★ ":"")+Names[id],id==selected,true,()=>{selected=id;Draw();}));
                row.Add(cell);
            }
            var nav=Row();page.Add(nav);
            nav.Add(FilterButton("Précédent",false,false,()=>{offset=Math.Max(0,offset-Size);Draw();}));
            nav.Add(Label($"  {offset/Size+1} / {Math.Max(1,(ids.Length+Size-1)/Size)}   "));
            nav.Add(FilterButton("Suivant",false,false,()=>{if(offset+Size<ids.Length) offset+=Size;Draw();}));
            if (Bonuses.TryGetValue(bonus,out var title)) nav.Add(Label("   Aujourd’hui · "+title));
            page.Add(Label(selected==0?"Choisis un Altéré pour découvrir ses sorts.":Names[selected]+"   ·   "+Details[selected],true));
            var teamRow=Row();page.Add(teamRow);
            teamRow.Add(Label($"Équipe {Team.Count}/6   "));
            foreach (int id in Team)
                teamRow.Add(FilterButton(Names[id],true,false,()=>{if (pending==null) { Team.Remove(id);Draw(); }}));
            var actions=Row();page.Add(actions);
            if (Owned.Contains(selected) && Team.Count<6 && !Team.Any(id=>Species[id]==Species[selected]))
                actions.Add(FilterButton("Ajouter",true,true,()=>{if (pending==null) { Team.Add(selected);Draw(); }}));
            if (character>0) actions.Add(FilterButton("Enregistrer",true,true,()=>Refresh(true)));
            actions.Add(FilterButton("Actualiser",false,true,()=>Refresh(false)));
            actions.Add(FilterButton("Fermer",false,true,Close));
        }
    }
}
