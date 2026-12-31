using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Il2CppCore.UILogic.Components.Figma;
using Il2CppCore.UILogic.Components;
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
        private const int Size=28;
        private static readonly Dictionary<string,string[]> Said=new()
        {
            // es, en, fr, pt, ru
            ["collection"]=new[]{"Colección", "Collection", "Collection", "Coleção", "Коллекция"},
            ["myteam"]=new[]{"Mi equipo", "My team", "Mon équipe", "Minha equipe", "Моя команда"},
            ["search"]=new[]{"Buscar por nombre o número", "Search by name or number", "Rechercher un Altéré par nom ou numéro", "Buscar por nome ou número", "Поиск по названию или номеру"},
            ["passive"]=new[]{"Pasivo", "Passive", "Passif", "Passivo", "Пассивное"},
            ["goals"]=new[]{"Logros", "Achievements", "Succès", "Sucessos", "Достижения"},
            ["done"]=new[]{"Validado", "Completed", "Validé", "Concluído", "Выполнено"},
            ["todo"]=new[]{"Pendiente", "Pending", "À accomplir", "Pendente", "Не выполнено"},
            ["source"]=new[]{"Obtención", "Obtaining", "Obtention", "Obtenção", "Как получить"},
            ["removeTeam"]=new[]{"Quitar del equipo", "Remove from team", "Retirer de l’équipe", "Remover da equipe", "Убрать из команды"},
            ["addTeam"]=new[]{"Añadir al equipo", "Add to team", "Ajouter à l’équipe", "Adicionar à equipe", "Добавить в команду"},
            ["absent"]=new[]{"Fuera del inventario", "Not in bag", "Absent du sac", "Fora do inventário", "Нет в сумке"},
            ["noResult"]=new[]{"Sin resultados", "No matches", "Aucun Altéré trouvé.", "Sem resultados", "Ничего не найдено"},
            ["saving"]=new[]{"Guardando…","Saving…","Enregistrement…","Salvando…", "Сохранение…"},
            ["loading"]=new[]{"Cargando…","Loading…","Chargement…","Carregando…", "Загрузка…"},
            ["synced"]=new[]{"Equipo sincronizado","Team synchronised","Équipe synchronisée","Equipe sincronizada", "Команда синхронизирована"},
            ["refused"]=new[]{"Equipo rechazado. Revisa tu inventario y termina el combate.","Team refused. Check your bag and finish your fight.","Équipe refusée. Vérifie ton sac et termine ton combat.","Equipe recusada. Verifique o inventário e termine o combate.", "Команда отклонена. Проверьте сумку и завершите бой."},
            ["offline"]=new[]{"Colección sin conexión ({0})","Collection offline ({0})","Collection hors ligne ({0})","Coleção indisponível ({0})", "Коллекция недоступна ({0})"},
            ["all"]=new[]{"Todos","All","Tous","Todos", "Все"},
            ["owned"]=new[]{"En el inventario","In the bag","Dans le sac","No inventário", "В сумке"},
            ["missing"]=new[]{"Por conseguir","To obtain","À obtenir","A obter", "Нужно получить"},
            ["previous"]=new[]{"Anterior","Previous","Précédent","Anterior", "Назад"},
            ["next"]=new[]{"Siguiente","Next","Suivant","Próximo", "Далее"},
            ["today"]=new[]{"Hoy","Today","Aujourd’hui","Hoje", "Сегодня"},
            ["choose"]=new[]{"Elige un Alterado para ver sus hechizos.","Choose a Modster to see its spells.","Choisis un Altéré pour découvrir ses sorts.","Escolha um Alterado para ver os feitiços.", "Выберите альтера, чтобы увидеть его заклинания."},
            ["team"]=new[]{"Equipo","Team","Équipe","Equipe", "Команда"},
            ["add"]=new[]{"Añadir","Add","Ajouter","Adicionar", "Добавить"},
            ["save"]=new[]{"Guardar","Save","Enregistrer","Salvar", "Сохранить"},
            ["refresh"]=new[]{"Actualizar","Refresh","Actualiser","Atualizar", "Обновить"},
            ["close"]=new[]{"Cerrar","Close","Fermer","Fechar", "Закрыть"},
        };

        private static string Language => KoliseoUi.Language ?? "en";

        private static string L(string key)
        {
            var all=Said[key];
            return all[Language switch { "es"=>0, "fr"=>2, "pt"=>3, "ru"=>4, _=>1 }];
        }

        // A catalogue text in the client's language, or the closest it has.
        private static string Local(Dictionary<string,string> texts)
            => texts!=null && (texts.TryGetValue(Language,out var t) || texts.TryGetValue("en",out t) || texts.TryGetValue("fr",out t)) ? t : "—";

        // The server may hold a form this catalogue page does not name.
        private static string Name(int id) => Names.TryGetValue(id,out var name) ? name : id.ToString();
        private static int SpeciesOf(int id) => Species.TryGetValue(id,out var species) ? species : id;
        private static readonly Dictionary<int,int> ActiveCounts=new();

        internal static void Load(JsonElement data)
        {
            if (!data.TryGetProperty("mobedex",out var entries)) return;
            var texts=data.GetProperty("translations");
            Dictionary<string,string> Text(int id) => texts.TryGetProperty((id%100000000).ToString(),out var t)
                ? t.Deserialize<Dictionary<string,string>>() : null;
            var spells=data.GetProperty("spells").EnumerateArray().ToDictionary(x=>x.GetProperty("id").GetInt32());
            var forms=data.GetProperty("deck").EnumerateArray().ToDictionary(x=>x.GetProperty("item").GetInt32());
            LoadAreas(data);
            int number=0;
            foreach (var e in entries.EnumerateArray().OrderBy(row=>row.GetProperty("itemId").GetInt32()))
            {
                int normal=e.GetProperty("itemId").GetInt32();
                var skills=e.GetProperty("modsterActiveSpells").EnumerateArray().Select(x=>x.GetInt32()).Where(spells.ContainsKey);
                number++;
                var passives=e.GetProperty("modsterPassiveSpells").EnumerateArray().Select(x=>x.GetInt32()).Where(spells.ContainsKey);
                var info=skills.Concat(passives).Select(x=>Text(spells[x].GetProperty("nameId").GetInt32())).ToArray();
                foreach (var id in new[]{normal,e.TryGetProperty("itemIdKroma",out var k)?k.GetInt32():0})
                {
                    if (!forms.TryGetValue(id,out var form)) continue;
                    Names[id]=form.GetProperty("name").GetString();
                    Species[id]=normal;
                    Portraits[id]=(id==normal?"Normal":"Chroma")+e.GetProperty("modsterId").GetInt32();
                    Numbers[id]=number;
                    if(id!=normal) Kromas[normal]=id;
                    Goals[id]=e.TryGetProperty(id==normal?"modsterAchievements":"kromaAchievements",out var goals)
                        ?goals.EnumerateArray().Select(x=>x.GetInt32()).ToArray():Array.Empty<int>();
                    Details[id]=info;
                    ActiveCounts[id]=skills.Count();
                    Pictures[id]=spells[form.GetProperty("spell").GetInt32()].GetProperty("iconId").GetInt32();
                }
            }
            foreach (var b in data.GetProperty("alterations").EnumerateArray())
            {
                int id=b.GetProperty("id").GetInt32();
                Bonuses[id]=Text(b.GetProperty("nameId").GetInt32());
                Descriptions[id]=Text(b.GetProperty("descriptionId").GetInt32());
            }
        }

        private static void Close()
        {
            window?.RemoveFromHierarchy();
            window=null; page=null; pending=null; search=null; selected=0; query=""; teamView=false;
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
                window.style.width=new StyleLength(1096f);
                window.style.height=new StyleLength(748f);
                window.style.left=new StyleLength(Math.Max(0,(layer.resolvedStyle.width-1096f)/2));
                window.style.top=new StyleLength(Math.Max(0,(layer.resolvedStyle.height-748f)/2));
                search=new TextInput();
                search.placeholderText=L("search");
                search.style.width=new StyleLength(440f);
                search.style.marginLeft=new StyleLength(22f);
                window.Add(search);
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
            string typed=(search.text??"").Trim();
            if(query!=typed){query=typed;offset=0;selected=0;Draw();}
            if (pending==null || !pending.IsCompleted) return;
            var reply=pending.Result;
            pending=null;
            if (reply.Code==200)
            {
                using var doc=JsonDocument.Parse(reply.Body);
                var state=doc.RootElement;
                character=state.GetProperty("character").GetInt64();
                bonus=state.GetProperty("bonus").GetInt32();
                Team.Clear(); Owned.Clear(); Completed.Clear();
                if(state.TryGetProperty("earned",out var earned))
                    foreach(var x in earned.EnumerateArray()) Completed.Add(x.GetInt32());
                foreach (var x in state.GetProperty("owned").EnumerateArray()) Owned.Add(x.GetInt32());
                foreach (var x in state.GetProperty("team").EnumerateArray()) Team.Add(x.GetInt32());
                message=L("synced");
            }
            else message=reply.Code==409?L("refused"):string.Format(L("offline"),reply.Code);
            Draw();
        }

        private static TextInput search;
        private static string query="";
        private static bool alphabetical, teamView;
        private static readonly Dictionary<int,int> Numbers=new();
        private static readonly Dictionary<int,string> Areas=new();
        private static readonly Dictionary<int,int[]> Goals=new();
        private static readonly HashSet<int> Completed=new();
        private static readonly Dictionary<int,Dictionary<string,string>> Descriptions=new();
        private static readonly Dictionary<int,int> Kromas=new();

        private static void LoadAreas(JsonElement data)
        {
            if (!data.TryGetProperty("habitatNames",out var byItem)) return;
            foreach (var row in byItem.EnumerateObject())
                Areas[int.Parse(row.Name)]=string.Join(", ",row.Value.EnumerateArray().Select(x=>x.GetString()));
        }

        private static readonly Dictionary<int,string> Portraits=new();
        private static Image Portrait(int item,float width)
        {
            var image=new Image { sprite=OsatopiaIcons.Album(Portraits[item]) ?? OsatopiaIcons.Preview(Pictures[item]) };
            image.style.width=new StyleLength(width);
            image.style.height=new StyleLength(width);
            image.style.alignSelf=new StyleEnum<Align>(Align.Center);
            image.pickingMode=PickingMode.Ignore;
            return image;
        }

        private static void Select(int id)
        {
            selected=id;
            Draw();
        }

        private static void Draw()
        {
            page.Clear();
            var tabs=Row(); page.Add(tabs);
            tabs.Add(FilterButton(L("collection"),!teamView,true,()=>{teamView=false;filter=offset=selected=0;Draw();}));
            tabs.Add(FilterButton(L("myteam"),teamView,true,()=>{teamView=true;filter=offset=selected=0;Draw();}));
            string[] filters={L("all"),L("owned"),L("missing"),"Kroma"};
            for (int i=0;i<filters.Length;i++)
            {
                int index=i;
                if (index==3 && Kromas.Count==0 || teamView && index is 1 or 2) continue;
                tabs.Add(FilterButton(filters[i],filter==i,true,()=>{filter=index;offset=selected=0;Draw();}));
            }
            tabs.Add(FilterButton(alphabetical?"A → Z":"N°",false,true,()=>{alphabetical=!alphabetical;offset=0;Draw();}));
            var candidates=Names.Keys.Where(id=>(!teamView || Owned.Contains(id)) && (filter switch {1=>Owned.Contains(id),2=>!Owned.Contains(id),
                3=>Species[id]!=id,_=>teamView ? Owned.Contains(id) : Species[id]==id}) &&
                (Names[id].Contains(query,StringComparison.OrdinalIgnoreCase) || Numbers[id].ToString()==query));
            var ids=(alphabetical?candidates.OrderBy(id=>Names[id]):candidates.OrderBy(id=>Numbers[id])).ToArray();
            if(offset>=ids.Length) offset=0;
            if(selected==0 || !ids.Skip(offset).Take(Size).Any(id=>SpeciesOf(id)==SpeciesOf(selected))) selected=ids.Skip(offset).FirstOrDefault();
            var body=Row();page.Add(body);
            body.style.height=new StyleLength(480f);
            var left=new VisualElement();body.Add(left);
            left.style.width=new StyleLength(304f);
            left.style.paddingRight=new StyleLength(14f);
            if(selected!=0)
            {
                int normal=Species[selected];
                left.Add(Label($"N° {Numbers[selected]:000}   {Names[selected]}",true));
                left.Add(Portrait(selected,126));
                if(Kromas.TryGetValue(normal,out int kroma))
                {
                    var toggle=Row();left.Add(toggle);
                    toggle.Add(FilterButton("Original",selected==normal,false,()=>Select(normal)));
                    toggle.Add(FilterButton("Kroma",selected==kroma,false,()=>Select(kroma)));
                }
                foreach(var line in Details[selected].Select((skill,index)=>
                    (index<ActiveCounts[selected]?"• ":L("passive")+" · ")+Local(skill)))
                {
                    var skill=Label(line);
                    skill.style.height=new StyleLength(21f);
                    skill.style.whiteSpace=new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
                    skill.style.overflow=new StyleEnum<Overflow>(Overflow.Hidden);
                    skill.tooltip=line;
                    left.Add(skill);
                }
                if(Goals[selected].Length>0)
                {
                    var awards=Row();
                    awards.Add(Label(L("goals")+$"   {Goals[selected].Count(Completed.Contains)} / {Goals[selected].Length}",true));
                    foreach (var goal in Goals[selected])
                    {
                        var sprite=OsatopiaIcons.Album(goal>=7600?"Award78":"Award203");
                        if (sprite==null) continue;
                        var badge=new Image { sprite=sprite, tooltip=Completed.Contains(goal)?L("done"):L("todo") };
                        badge.style.width=new StyleLength(26f);
                        badge.style.height=new StyleLength(26f);
                        badge.style.opacity=new StyleFloat(Completed.Contains(goal)?1f:0.4f);
                        awards.Add(badge);
                    }
                    left.Add(awards);
                }
                if(Areas.TryGetValue(selected,out var areas))
                {
                    var text=Label(L("source")+" · "+(areas.Length>85?areas.Substring(0,82)+"…":areas));
                    text.style.height=new StyleLength(78f);
                    text.style.overflow=new StyleEnum<Overflow>(Overflow.Hidden);
                    text.tooltip=areas;
                    left.Add(text);
                }
                if(Team.Contains(selected))
                    left.Add(FilterButton(L("removeTeam"),true,false,()=>{if(pending==null){Team.Remove(selected);Draw();}}));
                else if(Owned.Contains(selected) && Team.Count<6 && !Team.Any(id=>Species[id]==normal))
                    left.Add(FilterButton(L("addTeam"),true,false,()=>{if(pending==null){Team.Add(selected);Draw();}}));
                else if(!Owned.Contains(selected)) left.Add(Label(L("absent")));
            }
            var grid=new VisualElement();body.Add(grid);
            grid.style.width=new StyleLength(728f);
            if(ids.Length==0) grid.Add(Label(L("noResult")));
            VisualElement row=null;
            int indexOnPage=0;
            foreach(int id in ids.Skip(offset).Take(Size))
            {
                if(indexOnPage++%7==0){row=Row();grid.Add(row);}
                var cell=FilterButton((Team.Contains(id)?"★ ":"")+$"{Numbers[id]:000}",selected!=0 && Species[selected]==Species[id] && (id==selected || !teamView && filter==0),false,()=>Select(id));
                cell.style.width=new StyleLength(96f);
                cell.style.height=new StyleLength(101f);
                cell.style.alignItems=new StyleEnum<Align>(Align.Center);
                cell.tooltip=Names[id];
                cell.Insert(0,Portrait(id,67));
                if(!Owned.Contains(id) && selected!=id) cell.style.opacity=new StyleFloat(.55f);
                row.Add(cell);
            }
            if (indexOnPage<Size)
            {
                var space=new VisualElement();
                space.style.height=new StyleLength(105f*((Size+6)/7-(indexOnPage+6)/7));
                grid.Add(space);
            }
            var nav=Row();grid.Add(nav);
            nav.Add(FilterButton(L("previous"),false,false,()=>{offset=Math.Max(0,offset-Size);Draw();}));
            nav.Add(Label($"  {offset/Size+1} / {Math.Max(1,(ids.Length+Size-1)/Size)}   "));
            nav.Add(FilterButton(L("next"),false,false,()=>{if(offset+Size<ids.Length) offset+=Size;Draw();}));
            nav.Add(Label($"   {Owned.Count}/{Names.Count} "+L("owned")));
            var teamRow=Row();page.Add(teamRow);
            teamRow.Add(Label(L("team")+$" {Team.Count}/6   "));
            foreach(int id in Team)
                teamRow.Add(FilterButton(Name(id),true,false,()=>{if(pending==null){Team.Remove(id);Draw();}}));
            var actions=Row();page.Add(actions);
            if(character>0)actions.Add(FilterButton(L("save"),true,true,()=>Refresh(true)));
            actions.Add(FilterButton(L("refresh"),false,true,()=>Refresh(false)));
            actions.Add(FilterButton(L("close"),false,true,Close));
            actions.Add(Label("   "+message));
            if(Bonuses.TryGetValue(bonus,out var title))
                page.Add(Label(L("today")+" · "+Local(title)+"   "+Local(Descriptions[bonus])));
        }
    }
}
