using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// The general services server mods get besides the marketplace: their own chat commands, the item service and the
    /// reference prices of items that never sold.
    /// </summary>
    [Collection("forgemagic")]
    public sealed class ServerModServicesTests
    {
        /// <summary>
        /// A package's command runs with the author's role checked like a built-in one, answers the author only, and is gone
        /// with the package; built-in names and duplicates are refused.
        /// </summary>
        [Fact]
        public async Task A_package_command_checks_the_role_answers_the_author_and_leaves_with_the_package()
        {
            const long account = 990_000_301;
            var seen = new List<ModCommandRequest>();
            var removeOpen = CommandHandler.RegisterModCommand(".modecho", Roles.Jugador, request => { seen.Add(request); return "echo " + request.Arguments; });
            var removeStaff = CommandHandler.RegisterModCommand(".modstaff", Roles.Administrador, _ => "never");
            try
            {
                Assert.Throws<InvalidOperationException>(() => CommandHandler.RegisterModCommand(".modecho", Roles.Jugador, _ => null));
                Assert.Throws<InvalidOperationException>(() => CommandHandler.RegisterModCommand(".kamas", Roles.Jugador, _ => null));
                Assert.Throws<ArgumentException>(() => CommandHandler.RegisterModCommand("modecho2", Roles.Jugador, _ => null));
                Assert.Contains(".modecho", CommandHandler.Names);

                await using var pipe = await ClientPipe.OpenAsync(account, account, 1, "ModCommand");
                using (SessionContext.Push(pipe.Session))
                {
                    Assert.True(await CommandHandler.TryHandleAsync(pipe.Session, ".modecho hello world"));
                    Assert.Equal("echo hello world", Assert.Single((await pipe.NextEvent<TextInformationEvent>()).Parameters));
                    var request = Assert.Single(seen);
                    Assert.Equal((account, "hello world", Roles.Jugador), (request.AccountId, request.Arguments, request.Role));

                    Assert.True(await CommandHandler.TryHandleAsync(pipe.Session, ".modstaff"));   // denied, swallowed
                    Assert.Equal(InfoMessages.FreeText, (await pipe.NextEvent<TextInformationEvent>()).MessageId);
                    Assert.Single(seen);

                    Assert.True(await CommandHandler.TryHandleAsync(pipe.ToClient, ".win", 0, account));
                    var denial = await pipe.Next(Op.Lqn);
                    Assert.Contains(CommandTexts.Get("es", "command.denied", ".win"), Encoding.UTF8.GetString(denial));
                }
            }
            finally { removeOpen(); removeStaff(); }
            Assert.DoesNotContain(".modecho", CommandHandler.Names);
        }

        /// <summary>
        /// The item service: a template with its forgemagic view, a natural roll that a seed repeats, an item forged within
        /// the limits (a value at its maximum, an over above it, an added characteristic), and a refusal past them.
        /// </summary>
        [Fact]
        public void The_item_service_rolls_and_forges_within_the_servers_limits()
        {
            var items = new ItemWorld();
            var template = items.Template(853);
            if (template == null) return;   // no data
            var line = template.Lines.FirstOrDefault(l => l.Weight > 0 && !l.WeaponDamage && !l.Malus && l.Max > 0
                && template.Lines.Count(o => o.Effect == l.Effect) == 1);
            if (line == null) return;
            Assert.Equal(items.Roll(853, 7), items.Roll(853, 7));
            Assert.Null(items.Template(-1));
            // Tradable follows the marketplace's binding rule: 853 can be listed, 1710 carries an account link.
            Assert.True(items.Tradable(853));
            if (items.Template(1710) != null) Assert.False(items.Tradable(1710));

            string atMax = items.Forge(853, 7, new Dictionary<int, int> { [line.Effect] = line.Max }, new HashSet<int>(), new Dictionary<int, int>());
            Assert.Contains(Equipment.ParseEffects(atMax), e => e.Effect == line.Effect && e.Value == line.Max);

            int added = new[] { 111, 128, 125 }.First(e => template.Lines.All(l => l.Effect != e));
            string over = items.Forge(853, 7, new Dictionary<int, int> { [line.Effect] = line.Max + 1 }, new HashSet<int> { line.Effect },
                new Dictionary<int, int> { [added] = 1 });
            var effects = Equipment.ParseEffects(over);
            Assert.Contains(effects, e => e.Effect == line.Effect && e.Value == line.Max + 1);
            Assert.Contains(effects, e => e.Effect == added && e.Value == 1);

            Assert.Throws<ArgumentException>(() => items.Forge(853, 7, new Dictionary<int, int> { [line.Effect] = line.Max + 1 },
                new HashSet<int>(), new Dictionary<int, int>()));
            Assert.Throws<ArgumentException>(() => items.Forge(853, 7, new Dictionary<int, int>(), new HashSet<int>(),
                new Dictionary<int, int> { [line.Effect] = 1 }));

            // A signature as the signature rune gives it; a hunting weapon only for a weapon.
            var signed = Equipment.ParseEffects(items.Signed(atMax, "Econome"));
            Assert.Contains(signed, e => e.Effect == Forgemagic.CraftedBy && e.Text == "Econome");
            Assert.Single(Equipment.ParseEffects(items.Signed(items.Signed(atMax, "A"), "B")), e => e.Effect == Forgemagic.CraftedBy);
            Assert.Throws<ArgumentException>(() => items.Signed(atMax, " "));
            bool weapon = template.Lines.Any(l => l.WeaponDamage);
            if (weapon) Assert.Contains(Equipment.ParseEffects(items.Hunting(853, atMax)), e => e.Effect == 795);
            else Assert.Throws<ArgumentException>(() => items.Hunting(853, atMax));

            // A weapon's neutral damage turned into fire at 85 %, as the strongest potion gives it; any other line untouched.
            if (items.Template(44) is { } sword && sword.Lines.Any(l => l.Effect == 100 && l.WeaponDamage))
            {
                var natural = items.Roll(44, 3);
                var fire = Equipment.ParseEffects(items.ElementChanged(44, natural, 99, 85));
                var damage = sword.Lines.Single(l => l.Effect == 100);
                Assert.DoesNotContain(fire, e => e.Effect == 100);
                var converted = Assert.Single(fire, e => e.Effect == 99);
                Assert.Equal((Math.Max(1, damage.Min * 85 / 100), Math.Max(1, damage.Max * 85 / 100)), ((int)converted.DiceNum, (int)converted.DiceSide));
                Assert.Equal(Equipment.ParseEffects(natural).Count, fire.Count);
                Assert.Throws<ArgumentOutOfRangeException>(() => items.ElementChanged(44, natural, 100, 85));
                Assert.Throws<ArgumentOutOfRangeException>(() => items.ElementChanged(44, natural, 99, 0));
            }
            if (!template.Lines.Any(l => l.Effect == 100 && l.WeaponDamage))
                Assert.Throws<ArgumentException>(() => items.ElementChanged(853, atMax, 99, 85));

            // A pet and a ride at a level, as the game grows them; nothing for an item that does not grow.
            Assert.Null(items.Growth(853));
            if (items.Growth(1711) is { } pet)
            {
                Assert.Equal(0, pet.MinLevel);
                var at80 = Equipment.ParseEffects(items.Grown(1711, 80, 7));
                Assert.Contains(at80, e => e.Effect == Pets.Level && e.Value == 80);
                Assert.Contains(Equipment.ParseEffects(items.Grown(1711, pet.MinLevel, 7)), e => e.Effect == Pets.Level && e.Value == 0);
                Assert.Throws<ArgumentOutOfRangeException>(() => items.Grown(1711, pet.MaxLevel + 1, 7));
            }
            if (items.Growth(33000) is { } ride)
            {
                Assert.Equal(1, ride.MinLevel);
                Assert.Contains(Equipment.ParseEffects(items.Grown(33000, ride.MaxLevel, 7)), e => e.Effect == Rides.Level && e.Value == ride.MaxLevel);
                Assert.Equal(items.Grown(33000, 1, 7), items.Grown(33000, 1, 7));
            }

            var runes = items.Runes();
            Assert.NotEmpty(runes);
            Assert.All(runes, r => Assert.True(r.Points > 0 && r.Weight > 0));
        }

        /// <summary>A package's reference prices fill the averages of items that never sold; real averages stay.</summary>
        [Fact]
        public void Reference_prices_complete_the_averages_without_hiding_real_sales()
        {
            const int unsold = 9_195_901, sold = 9_195_902;
            var remove = ServerModHooks.Register<IMarketplaceReferencePrices>(new References(new Dictionary<int, long> { [unsold] = 1234, [sold] = 9999 }));
            try
            {
                Assert.Equal(1234, MarketplaceEvents.WithReference(unsold, 0));
                Assert.Equal(50, MarketplaceEvents.WithReference(sold, 50));
                var table = MarketplaceEvents.WithReferences(new List<(int, long)> { (sold, 50) });
                Assert.Contains((unsold, 1234L), table);
                Assert.Contains((sold, 50L), table);
            }
            finally { remove(); }
            Assert.Equal(0, MarketplaceEvents.WithReference(unsold, 0));
        }

        private sealed class References(IReadOnlyDictionary<int, long> prices) : IMarketplaceReferencePrices
        {
            public IReadOnlyDictionary<int, long> ReferencePrices() => prices;
        }
    }
}
