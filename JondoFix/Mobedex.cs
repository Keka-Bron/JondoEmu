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
        private static readonly Dictionary<int,Dictionary<string,string>[]> Details=new();
        private static readonly Dictionary<int,int> Pictures=new();
        private static readonly Dictionary<int,int> Species=new();
        private static readonly Dictionary<int,Dictionary<string,string>> Bonuses=new();
        private static readonly List<int> Team=new();
        private static readonly HashSet<int> Owned=new();
        private static WindowFigma window;
        private static VisualElement page;
        private static int selected, offset, bonus, filter;
        private static long character;
        private static string message="";
        private static Task<(int Code,string Body)> pending;
        private const int Size=12;
        private static readonly Dictionary<string,string[]> Said=new()
        {
            // es, en, fr, pt
            ["saving"]=new[]{"Guardando…","Saving…","Enregistrement…","Salvando…"},
            ["loading"]=new[]{"Cargando…","Loading…","Chargement…","Carregando…"},
            ["synced"]=new[]{"Equipo sincronizado","Team synchronised","Équipe synchronisée","Equipe sincronizada"},
            ["refused"]=new[]{"Equipo rechazado. Revisa tu inventario y termina el combate.","Team refused. Check your bag and finish your fight.","Équipe refusée. Vérifie ton sac et termine ton combat.","Equipe recusada. Verifique o inventário e termine o combate."},
            ["offline"]=new[]{"Colección sin conexión ({0})","Collection offline ({0})","Collection hors ligne ({0})","Coleção indisponível ({0})"},
            ["all"]=new[]{"Todos","All","Tous","Todos"},
            ["owned"]=new[]{"En el inventario","In the bag","Dans le sac","No inventário"},
            ["missing"]=new[]{"Por conseguir","To obtain","À obtenir","A obter"},
            ["previous"]=new[]{"Anterior","Previous","Précédent","Anterior"},
            ["next"]=new[]{"Siguiente","Next","Suivant","Próximo"},
            ["today"]=new[]{"Hoy","Today","Aujourd’hui","Hoje"},
            ["choose"]=new[]{"Elige un Alterado para ver sus hechizos.","Choose a Modster to see its spells.","Choisis un Altéré pour découvrir ses sorts.","Escolha um Alterado para ver os feitiços."},
            ["team"]=new[]{"Equipo","Team","Équipe","Equipe"},
            ["add"]=new[]{"Añadir","Add","Ajouter","Adicionar"},
            ["save"]=new[]{"Guardar","Save","Enregistrer","Salvar"},
            ["refresh"]=new[]{"Actualizar","Refresh","Actualiser","Atualizar"},
            ["close"]=new[]{"Cerrar","Close","Fermer","Fechar"},
        };

        private static string Language => KoliseoUi.Language ?? "en";

        private static string L(string key)
        {
            var all=Said[key];
            return all[Language switch { "es"=>0, "fr"=>2, "pt"=>3, _=>1 }];
        }

        // A catalogue text in the client's language, or the closest it has.
        private static string Local(Dictionary<string,string> texts)
            => texts!=null && (texts.TryGetValue(Language,out var t) || texts.TryGetValue("en",out t) || texts.TryGetValue("fr",out t)) ? t : "—";

        // The server may hold a form this catalogue page does not name.
        private static string Name(int id) => Names.TryGetValue(id,out var name) ? name : id.ToString();
        private static int SpeciesOf(int id) => Species.TryGetValue(id,out var species) ? species : id;
        private static string Detail(int id) => Details.TryGetValue(id,out var skills)
            ? string.Join("    /    ",skills.Select(Local)) : "";

        internal static void Load(JsonElement data)
        {
            if (!data.TryGetProperty("mobedex",out var entries)) return;
            var texts=data.GetProperty("translations");
            Dictionary<string,string> Text(int id) => texts.TryGetProperty((id%100000000).ToString(),out var t)
                ? t.Deserialize<Dictionary<string,string>>() : null;
            var spells=data.GetProperty("spells").EnumerateArray().ToDictionary(x=>x.GetProperty("id").GetInt32());
            var forms=data.GetProperty("deck").EnumerateArray().ToDictionary(x=>x.GetProperty("item").GetInt32());
            foreach (var e in entries.EnumerateArray())
            {
                int normal=e.GetProperty("itemId").GetInt32();
                var skills=e.GetProperty("modsterActiveSpells").EnumerateArray().Select(x=>x.GetInt32()).Where(spells.ContainsKey);
                var info=skills.Select(x=>Text(spells[x].GetProperty("nameId").GetInt32())).ToArray();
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
            message=save?L("saving"):L("loading");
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
                window=new WindowFigma(true,"Mobedex","",true);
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
                message=L("synced");
            }
            else message=reply.Code==409?L("refused"):string.Format(L("offline"),reply.Code);
            Draw();
        }

        private static void Draw()
        {
            page.Clear();
            var tabs=Row(); page.Add(tabs);
            string[] filters={L("all"),L("owned"),L("missing"),"Kroma"};
            for (int i=0;i<filters.Length;i++)
            {
                int index=i;
                if (index==3 && !Species.Any(x=>x.Key!=x.Value)) continue;
                tabs.Add(FilterButton(filters[i],filter==i,true,()=>{filter=index;offset=0;Draw();}));
            }
            tabs.Add(Label($"  {Owned.Count}/{Names.Count}   {message}"));
            var ids=Names.Keys.Where(id=>filter switch {1=>Owned.Contains(id),2=>!Owned.Contains(id),
                3=>SpeciesOf(id)!=id,_=>true}).OrderBy(Name).ToArray();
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
                var portrait=Pictures.TryGetValue(id,out var picture) ? OsatopiaIcons.Preview(picture) : null;
                if (portrait!=null)
                {
                    var icon=new Image { sprite=portrait };
                    icon.style.width=new StyleLength(46f);icon.style.height=new StyleLength(46f);cell.Add(icon);
                }
                cell.Add(FilterButton((Team.Contains(id)?"★ ":"")+Name(id),id==selected,true,()=>{selected=id;Draw();}));
                row.Add(cell);
            }
            var nav=Row();page.Add(nav);
            nav.Add(FilterButton(L("previous"),false,false,()=>{offset=Math.Max(0,offset-Size);Draw();}));
            nav.Add(Label($"  {offset/Size+1} / {Math.Max(1,(ids.Length+Size-1)/Size)}   "));
            nav.Add(FilterButton(L("next"),false,false,()=>{if(offset+Size<ids.Length) offset+=Size;Draw();}));
            if (Bonuses.TryGetValue(bonus,out var title)) nav.Add(Label("   "+L("today")+" · "+Local(title)));
            page.Add(Label(selected==0?L("choose"):Name(selected)+"   ·   "+Detail(selected),true));
            var teamRow=Row();page.Add(teamRow);
            teamRow.Add(Label($"{L("team")} {Team.Count}/6   "));
            foreach (int id in Team)
                teamRow.Add(FilterButton(Name(id),true,false,()=>{if (pending==null) { Team.Remove(id);Draw(); }}));
            var actions=Row();page.Add(actions);
            if (Owned.Contains(selected) && Team.Count<6 && !Team.Any(id=>SpeciesOf(id)==SpeciesOf(selected)))
                actions.Add(FilterButton(L("add"),true,true,()=>{if (pending==null) { Team.Add(selected);Draw(); }}));
            if (character>0) actions.Add(FilterButton(L("save"),true,true,()=>Refresh(true)));
            actions.Add(FilterButton(L("refresh"),false,true,()=>Refresh(false)));
            actions.Add(FilterButton(L("close"),false,true,Close));
        }
    }
}
