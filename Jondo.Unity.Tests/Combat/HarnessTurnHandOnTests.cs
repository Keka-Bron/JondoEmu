using System;
using System.Collections.Generic;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Whose turns a slot's harness hands on while it waits for its own: a party of two slots,
    /// each played by its own script, must not end the other's turn as it begins.
    /// </summary>
    public class HarnessTurnHandOnTests
    {
        private const long Leader = 8_950_000_301;
        private const long Partner = 8_950_000_302;

        [Fact]
        public void A_partner_driven_by_its_own_slot_keeps_its_turn()
        {
            using var leader = new Client(Leader);
            using var partner = new Client(Partner);
            ControlApi.NoteDriven(Partner);

            Assert.Null(ControlApi.HandsOnFor(leader.Session, new Fighter { Id = Partner }));
        }

        [Fact]
        public void An_idle_partner_has_its_turn_handed_on_by_its_own_session()
        {
            using var leader = new Client(Leader);
            using var partner = new Client(Partner);
            ControlApi.NoteDriven(Partner, DateTime.UtcNow - ControlApi.DrivenFor - TimeSpan.FromSeconds(1));

            Assert.Same(partner.Session, ControlApi.HandsOnFor(leader.Session, new Fighter { Id = Partner }));
        }

        [Fact]
        public void The_slots_own_summon_is_still_handed_on()
        {
            using var leader = new Client(Leader);
            ControlApi.NoteDriven(Leader);
            var summon = new Fighter { Id = -9, Invocador = Leader, MaxMP = 3, CurrentMP = 3 };

            Assert.Same(leader.Session, ControlApi.HandsOnFor(leader.Session, summon));
        }

        private sealed class Client : IDisposable
        {
            internal GameSession Session { get; }

            internal Client(long character)
            {
                var frames = new List<GameFrame>();
                Session = new(new CombatRecordingCodec(frames.Add), CombatRecordingCodec.RequireTypedPacketAsync);
                Session.BindAccount(character + 1, 1);
                Session.State.CharacterId = character;
                Session.State.MapId = 1;
                Session.EnterWorld();
                Assert.True(SessionRegistry.Register(Session));
            }

            public void Dispose() => SessionRegistry.Unregister(Session);
        }
    }
}
