using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("guild raids")]
public sealed class ShopGuildPotionTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"shop-guild-{Guid.NewGuid():N}.db");
    public ShopGuildPotionTests() => GuildStore.ConnectionStringOverride = $"Data Source={_file}";
    public void Dispose()
    {
        GuildStore.ConnectionStringOverride = null;
        TestDatabases.ReleasePool(_file);
        try { File.Delete(_file); } catch (IOException) { }
    }

    [Fact]
    public async Task Losing_leadership_while_the_editor_is_open_cannot_spend_or_change_the_guild()
    {
        Assert.True(File.Exists(Paths.WorldDb));
        const long account = 8_912_600_101;
        long who = ShopPotionTestSupport.Character(account, "Shop-Guild");
        try
        {
            var guild = GuildStore.Create(who, "ShopBefore", 165, 8, 16744448, 9476018);
            await using var pipe = await ClientPipe.OpenAsync(account, who, 8_912_600_201);
            using var context = SessionContext.Push(pipe.Session);
            using var turn = await pipe.Session.EnterTurnAsync();
            Assert.True(await Equipment.GiveAsync(pipe.Session, GuildHandler.ReEmblemPotionTemplate, 1));
            var potion = Equipment.All(pipe.Session).Single(i => i.Template == GuildHandler.ReEmblemPotionTemplate);
            Assert.True(await GuildHandler.TryUsePotionAsync(pipe.ToClient, potion));
            await ShopPotionTestSupport.Until(pipe, Op.Jje);
            GuildStore.SetRank(who, 2);
            var request = ConnectionProtocol.Push(Op.Jhz,
                Pb.New().Msg(1, Pb.New().Var(1, 303).Var(2, 404).Var(3, 0x234567).Var(5, 0xbcdef0)).Build());
            await GuildHandler.ReEmblemAsync(pipe.ToClient, request);
            Assert.Equal(GuildHandler.BuildResult(GuildHandler.ResultRequirementUnmet), await ShopPotionTestSupport.Until(pipe, Op.Jhq));
            Assert.Equal(165, GuildStore.ById(guild.Id).EmblemSymbol);
            Assert.Equal(1, Equipment.All(pipe.Session).Single(i => i.Uid == potion.Uid).Quantity);

            GuildStore.SetRank(who, GuildStore.RankLeader);
            await GuildHandler.ReEmblemAsync(pipe.ToClient, request);
            Assert.Empty(await ShopPotionTestSupport.Until(pipe, Op.Jhq));
            Assert.Equal(303, GuildStore.ById(guild.Id).EmblemSymbol);
            Assert.DoesNotContain(Equipment.All(pipe.Session), i => i.Uid == potion.Uid);
        }
        finally { DatabaseManager.DeleteCharacter(who, account); }
    }
}

[Collection("alliances")]
public sealed class ShopAlliancePotionTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"shop-alliance-{Guid.NewGuid():N}.db");
    public ShopAlliancePotionTests() => AllianceStore.ConnectionStringOverride = $"Data Source={_file}";
    public void Dispose()
    {
        AllianceStore.ConnectionStringOverride = null;
        TestDatabases.ReleasePool(_file);
        try { File.Delete(_file); } catch (IOException) { }
    }

    [Fact]
    public async Task Losing_leadership_while_the_editor_is_open_cannot_spend_or_change_the_alliance()
    {
        Assert.True(File.Exists(Paths.WorldDb));
        const long account = 8_912_600_102;
        long who = ShopPotionTestSupport.Character(account, "Shop-Alliance");
        try
        {
            var alliance = AllianceStore.Create(who, "ShopBefore", "SHO", 165, 8, 16744448, 0, 9476018);
            await using var pipe = await ClientPipe.OpenAsync(account, who, 8_912_600_202);
            using var context = SessionContext.Push(pipe.Session);
            using var turn = await pipe.Session.EnterTurnAsync();
            Assert.True(await Equipment.GiveAsync(pipe.Session, AllianceHandler.ReEmblemPotionTemplate, 1));
            var potion = Equipment.All(pipe.Session).Single(i => i.Template == AllianceHandler.ReEmblemPotionTemplate);
            Assert.True(await AllianceHandler.TryUsePotionAsync(pipe.ToClient, potion));
            await ShopPotionTestSupport.Until(pipe, Op.Mce);
            AllianceStore.SetRank(who, 2);
            var request = ConnectionProtocol.Push(Op.Mcz,
                Pb.New().Msg(1, Pb.New().Var(1, 303).Var(2, 404).Var(3, 0x234567).Var(5, 0xbcdef0)).Build());
            await AllianceHandler.ReEmblemAsync(pipe.ToClient, request);
            Assert.Equal(AllianceProtocol.BuildModificationResult(AllianceProtocol.CreationRequirementUnmet),
                await ShopPotionTestSupport.Until(pipe, Op.Mcn));
            Assert.Equal(165, AllianceStore.ById(alliance.Id).EmblemSymbol);
            Assert.Equal(1, Equipment.All(pipe.Session).Single(i => i.Uid == potion.Uid).Quantity);

            AllianceStore.SetRank(who, AllianceStore.RankLeader);
            await AllianceHandler.ReEmblemAsync(pipe.ToClient, request);
            Assert.Equal(AllianceProtocol.BuildModificationResult(AllianceProtocol.CreationOk),
                await ShopPotionTestSupport.Until(pipe, Op.Mcn));
            Assert.Equal(303, AllianceStore.ById(alliance.Id).EmblemSymbol);
            Assert.DoesNotContain(Equipment.All(pipe.Session), i => i.Uid == potion.Uid);
        }
        finally { DatabaseManager.DeleteCharacter(who, account); }
    }
}

internal static class ShopPotionTestSupport
{
    internal static long Character(long account, string name)
    {
        long id = DatabaseManager.CreateCharacter(account, 1, name, 4, 0, 1,
            new long[] { -1, -1, -1, -1, -1 }, 191105026, 200, 0, 0, Array.Empty<(int, int)>());
        Assert.True(id > 0);
        return id;
    }

    internal static async Task<byte[]> Until(ClientPipe pipe, string opcode)
    {
        for (int i = 0; i < 32; i++)
        {
            var (got, payload) = await pipe.NextAny();
            if (got == opcode) return payload;
        }
        throw new Xunit.Sdk.XunitException($"{opcode} was not received");
    }
}
