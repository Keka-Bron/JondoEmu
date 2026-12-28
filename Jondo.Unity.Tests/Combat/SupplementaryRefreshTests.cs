using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

[Collection("MapManager")]
public sealed class SupplementaryRefreshTests
{
    [Theory]
    [InlineData(49, 178, 12, 50)]
    [InlineData(82, 410, 8, 30)]
    [InlineData(83, 412, 9, 100)]
    [InlineData(84, 414, 17, 50)]
    public async Task Refresh_keeps_the_existing_contribution_when_a_buff_lands_and_leaves(
        int stat, int effect, int existing, int bonus)
    {
        using var owner = new Client(9_730_501);
        using var other = new Client(9_730_502);
        var fight = new FightInstance(7_730_501, 1);
        var caster = new Fighter { Id = owner.Id, CellId = 300, CurrentHP = 1000, MaxHP = 1000 };
        if (stat == 84) caster.PushDamage = existing;
        else caster.Otras[stat] = existing;
        fight.AddPlayer(caster);
        fight.AddOpponent(new Fighter { Id = other.Id, CellId = 301, CurrentHP = 1000, MaxHP = 1000 });
        fight.StartFight();

        Assert.DoesNotContain(FightHandler.FichaParaLaGuardia(caster), row => row.Characteristic == stat);
        const int spell = 900501;
        await FightHandler.AplicarEfectosAsync(null, fight, caster, spell, 1, caster, EffectEngine.AlLanzar,
            caster.CellId, tirada: [new SpellEffect { EffectId = effect, EffectUid = 900501, TargetMask = "C",
                DiceNum = bonus, Duration = 2 }]);
        CheckRefresh(bonus);

        // Effect 406 removes the spell's rows and sends the restored characteristic.
        await FightHandler.AplicarEfectosAsync(null, fight, caster, 900502, 1, caster, EffectEngine.AlLanzar,
            caster.CellId, tirada: [new SpellEffect { EffectId = 406, EffectUid = 900502, TargetMask = "C", Value = spell }]);
        CheckRefresh(0);

        void CheckRefresh(int active)
        {
            Assert.Equal(active, caster.Buffs.De(stat, fight.RoundNumber));
            var detail = Assert.IsType<CharacterCharacteristicCaseDetailed>(owner.Take(caster.Id, stat)).Value;
            Assert.Equal(new CharacterCharacteristicDetailed(0, 0, 0, 0, existing, active), detail);
            var total = Assert.IsType<CharacterCharacteristicCaseValue>(other.Take(caster.Id, stat)).Value.Total;
            Assert.Equal(existing + active, total);
        }
    }

    private sealed class Client : IDisposable
    {
        private readonly List<GameFrame> frames = [];
        private readonly GameSession session;
        public long Id => session.CharacterId;

        public Client(long id)
        {
            session = new(new CombatRecordingCodec(frames.Add), CombatRecordingCodec.RequireTypedPacketAsync);
            session.BindAccount(id, 1);
            session.State.CharacterId = id;
            session.EnterWorld();
            Assert.True(SessionRegistry.Register(session));
        }

        public CharacterCharacteristicCase Take(long fighter, int stat)
        {
            var update = Assert.Single(frames.Select(frame => frame.Content).OfType<FightRefreshCharacterStatsEvent>());
            Assert.Equal(fighter, update.FighterId);
            frames.Clear();
            return Assert.Single(update.Stats.Characteristics, row => row.CharacteristicId == stat).CharacteristicCase;
        }

        public void Dispose() => SessionRegistry.Unregister(session);
    }
}
