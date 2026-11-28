using System.Linq;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>A room clicked on the dream's map (ixn): the door's rules, by the map's room ids.</summary>
    [Collection("MapManager")]
    public class DreamMapClickTests : System.IDisposable
    {
        public DreamMapClickTests() => Dreams.OlvidarTodo();

        public void Dispose() => Dreams.OlvidarTodo();

        private static Dreams.Sueno Started()
        {
            Interactives.Initialize();
            var dream = Dreams.Crear(8_872_000_001, "Prueba", 200, 4, 100, 200);
            Dreams.Enter(dream, 0, out _);
            return dream;
        }

        [Fact]
        public async Task Well_opens_the_owners_saved_dream_after_acknowledging_the_selected_skill()
        {
            var dream = Started();
            InteractiveRegistry.Initialize();
            var well = InteractiveRegistry.OnMap(Dreams.MapaDelPozo).Single(i => i.Element.Id == Dreams.ElementoDelPozo);
            var skill = well.Actions.Single(a => a.SkillId == Dreams.SegundaHabilidadDelPozo);
            await using var pipe = await ClientPipe.OpenAsync(dream.CharacterId, dream.CharacterId, Dreams.MapaDelPozo);
            pipe.Session.State.ElementsUsed.Add(well.Element.Id);
            await pipe.DispatchAsync(new InteractiveUseRequest(skill.SkillInstanceId, well.Element.Id, null), new(pipe.Session, new GameEntryBackend()));
            Assert.Equal(new InteractiveUsedEvent(true, well.Element.Id, 0, skill.SkillId, dream.CharacterId), await pipe.NextEvent<InteractiveUsedEvent>());
            var saved = (await pipe.NextEvent<InfiniteDreamHubEvent>()).SavedDream!;
            Assert.Equal(dream.Nombre, saved.OwnerName);
            Assert.Equal(dream.Actual.ToString(), saved.CurrentRoomId);
            Assert.Single(saved.Maps);
        }

        [Fact]
        public async Task Dream_door_click_enters_the_selected_room()
        {
            MapManager.Initialize();
            var dream = Started();
            var entrance = dream.SalaActual!;
            var door = Dreams.PuertaDe(entrance, 0);
            await using var pipe = await ClientPipe.OpenAsync(dream.CharacterId, dream.CharacterId, entrance.MapaDeLaSala);
            var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
            try
            {
                await pipe.DispatchAsync(new InteractiveUseRequest(Interactives.SkillInstanceOf(door) + 1, door, null), entry);
                Assert.Equal(entrance.Id, dream.Actual);
                Assert.DoesNotContain(door, pipe.Session.State.ElementsUsed);
                await pipe.DispatchAsync(new InteractiveUseRequest(Interactives.SkillInstanceOf(door), door, null), entry);
                Assert.Equal(entrance.Salidas[0], dream.Actual);
                Assert.Equal(dream.SalaActual!.MapaDeLaSala, pipe.Session.MapId);
                Assert.Equal(door, (await pipe.NextEvent<InteractiveUsedEvent>()).ElementId);
                await pipe.NextEvent<InfiniteDreamStateEvent>();
            }
            finally
            {
                DreamHandler.MarkLeft(dream.CharacterId);
                Dreams.Unplant(dream);
                DatabaseManager.DeleteDream(dream.CharacterId);
            }
        }

        [Fact]
        public async Task Dream_fountain_click_opens_shop_after_room_state()
        {
            var dream = Started();
            var room = dream.Salas.First(r => r.EsFuente);
            Dreams.Enter(dream, room.Id, out _);
            await using var visitor = await ClientPipe.OpenAsync(dream.CharacterId, dream.CharacterId, room.MapaDeLaSala);
            int fountain = Dreams.FountainOf(room);
            Assert.NotEqual(0, fountain);
            await visitor.DispatchAsync(new InteractiveUseRequest(Interactives.SkillInstanceOf(fountain), fountain, null),
                new(visitor.Session, new GameEntryBackend()));
            Assert.Equal(new InteractiveUsedEvent(true, fountain, 0, Dreams.FountainSkill, dream.CharacterId),
                await visitor.NextEvent<InteractiveUsedEvent>());
            await visitor.NextEvent<InfiniteDreamStateEvent>();
            await visitor.NextEvent<InfiniteDreamShopOpenEvent>();
        }

        [Fact]
        public void A_click_leads_to_an_exit_of_the_room_stood_in_and_nowhere_else()
        {
            var dream = Started();
            var entrance = dream.SalaActual!;
            Assert.NotEmpty(entrance.Salidas);
            int exit = entrance.Salidas[0];

            Assert.Equal(exit, DreamHandler.RoomChosen(dream, exit.ToString()));

            int elsewhere = dream.Salas.Select(r => r.Id).First(id => id != entrance.Id && !entrance.Salidas.Contains(id));
            Assert.Null(DreamHandler.RoomChosen(dream, elsewhere.ToString()));
            Assert.Null(DreamHandler.RoomChosen(dream, ""));
            Assert.Null(DreamHandler.RoomChosen(dream, "-1"));
            Assert.Null(DreamHandler.RoomChosen(dream, "x1"));
        }

        [Fact]
        public void A_room_whose_group_still_stands_is_not_left_by_the_map_either()
        {
            var dream = Started();
            var fight = dream.Salas.First(r => r.Miembros.Count > 0 && dream.SalaActual!.Salidas.Contains(r.Id));
            Assert.NotNull(Dreams.Enter(dream, fight.Id, out _));
            fight.Plantado = 1;

            Assert.All(fight.Salidas, exit => Assert.Null(DreamHandler.RoomChosen(dream, exit.ToString())));
        }
    }
}
