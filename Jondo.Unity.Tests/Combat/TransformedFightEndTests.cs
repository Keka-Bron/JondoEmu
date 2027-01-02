using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A fight fought as a monster (the summoning trial of the Sacred Isle) puts its spells in the client's bar,
    /// and the client keeps them: his own book and bar go again right before he is back on the map.
    /// </summary>
    public sealed class TransformedFightEndTests
    {
        private const long Map = 188744199;

        [Theory]
        [InlineData(8022, true)]
        [InlineData(8022, false)]
        [InlineData(0, true)]
        public async Task His_own_spells_and_bar_come_back_after_a_fight_as_a_monster(int monster, bool wins)
        {
            if (!File.Exists(Paths.WorldDb)) return;
            if (MapManager.GetMapInfo(Map) == null) MapManager.Initialize();
            if (!SpellTable.IsLoaded) SpellTable.Initialize();
            long account = 8_963_000_000_000L + Random.Shared.NextInt64(1_000_000_000L) * 64;
            string name = "Alevin-" + Guid.NewGuid().ToString("N")[..6];
            long player = DatabaseManager.CreateCharacter(account, 1, name, 8, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, Map, 50, 0, 0, Array.Empty<(int, int)>());
            var codec = new RecordingCodec();
            var pipe = await ClientPipe.OpenAsync(account, player, Map, name, codec: codec);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                DatabaseManager.LoadCharacter(player);
                var fight = new FightInstance(player, Map) { RoleplayMapId = Map, DefeatFree = true };
                fight.AddPlayer(new Fighter { Id = player, Breed = 8, Level = 50, MaxHP = 100, CurrentHP = wins ? 100 : 0, IncarnatedMonster = monster });
                fight.AddMonster(new Fighter { Id = -1, MonsterId = 8021, IsMonster = true, Level = 15, MaxHP = 100, CurrentHP = wins ? 0 : 100 });
                pipe.Session.State.IsInFight = true;
                pipe.Session.State.FightId = fight.FightId;
                pipe.Session.State.RoleplayMapId = Map;
                codec.Frames.Clear();

                await FightHandler.EndFightAsync(fight);

                var sent = codec.Frames.Select(frame => frame.Content).ToList();
                int map = sent.FindIndex(message => message is ContextDestroyEvent);
                Assert.True(map > 1);
                bool bar = sent[map - 2] is SpellsEvent { HumanSpells.Count: > 1, MutantSpells.Count: 0, AsHuman: true } && sent[map - 1] is ShortcutBarContentEvent { BarType: ShortcutBar.Spell };
                Assert.Equal(monster != 0, bar);
                Assert.Equal(monster != 0, sent.Exists(message => message is AlignmentRankUpdateEvent { AlignmentRank: Mutations.EndedMark }));

                // The client draws that bar before it has the spells: it goes again once it asks who is on the map, and only once.
                for (int asked = 0; asked < 2; asked++)
                {
                    codec.Frames.Clear();
                    await new GameEntryBackend().SendMapInformationAsync(pipe.Session, DatabaseManager.GetCharacterById(player)!);
                    Assert.Equal(monster != 0 && asked == 0 ? 1 : 0,
                        codec.Frames.Count(frame => frame.Content is ShortcutBarContentEvent { BarType: ShortcutBar.Spell }));
                }
            }
            finally
            {
                SessionRegistry.Unregister(pipe.Session);
                await pipe.DisposeAsync();
                RestingLife.Clear(player);
                DatabaseManager.DeleteCharacter(player, account);
            }
        }

        /// <summary>As recorded: a monster's spells go to the client as a summon's, not as his class's.</summary>
        [Theory]
        [InlineData(true, SpellType.Unknown6)]
        [InlineData(false, SpellType.Unknown1)]
        public void The_spells_of_a_monster_are_told_apart_from_his_own(bool asMonster, SpellType type)
        {
            var layout = new FightSpellLayout.Layout { AsMonster = asMonster, WithWeapon = false };
            layout.Spells.Add((30851, 1));
            layout.Bar.Add((0, 30851));
            Assert.Equal(type, Assert.Single(FightHandler.OwnBar(1, layout).Spells).SpellType);
        }

        private sealed class RecordingCodec : IGameCodec
        {
            internal readonly List<GameFrame> Frames = [];
            public byte[] Encode(GameFrame frame) { Frames.Add(frame); return [0x71]; }
            public GameFrame Decode(ReadOnlySpan<byte> payload) => throw new InvalidOperationException("Nothing is read here.");
        }
    }
}
