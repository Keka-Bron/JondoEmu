using System.Globalization;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

/// <summary>What the staff writes in the chat with a dot before: <c>.goto WORLD [X Y]</c>,
/// <c>.item ID [N]</c>, <c>.kamas N</c>, <c>.strength N</c>, <c>.battle [KIND]</c>, <c>.moderation</c>,
/// <c>.present ID N NAME</c>, <c>.challenge [N or NAME]</c>, <c>.staff on|off</c>, <c>.lion [on|off]</c>, <c>.ogrines [N [NAME]]</c>.</summary>
public sealed class StaffCommands(WorldEntry worlds, WalkHandler walks, ItemHandler items, Action<string> log, Population population, Looks.LooksHandler looks, Func<Shop.ShopWallet?> shopNow)
{
    /// <summary>Begins a battle for the territory where somebody is.</summary>
    public Func<WakfuConnection, BattleKind?, bool> Battle { get; set; } = (_, _) => false;

    internal Func<WakfuConnection, bool> Fighting { get; init; } = _ => false;

    internal ChallengeHandler? Challenges { get; init; }

    /// <summary>Leaves something among the rewards of a player, for it to take when it likes; false when there is no such thing.</summary>
    internal Func<WakfuConnection, int, int, Task<bool>> PresentAsync { get; init; } = (_, _, _) => Task.FromResult(false);

    /// <summary>The accounts that will have the client's own tools for the staff the next time they come in.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, byte> _moderating = new();

    /// <summary>Whether an account has asked for them, which is good for one time only.</summary>
    internal bool TakesTools(long account) => _moderating.TryRemove(account, out _);

    // The moderation menu requests a panel operation, never a line of executable chat.
    internal async Task PanelAsync(WakfuConnection client, WireReader body)
    {
        if (!client.Moderates || client.Character is not { } actor || body.Left < 4)
            return;
        short command = body.Short();
        if (body.Short() != body.Left)
            return;
        WireWriter result = new();
        if (command == StaffModeOf && body.Left == 1)
        {
            if (body.Byte() is var mode && mode <= 1)
                await SetStaffAsync(client, mode == 1);
            return;
        }

        if (command == OnPlayer)
        {
            // Its other buttons ask for more than this server lets the staff do.
            if (body.Left < 4 || body.Short() != GoTo || body.Short() is var size && size != body.Left)
                return;
            if (population.Named(System.Text.Encoding.UTF8.GetString(body.Rest())) is { Character: { } selected } there && MayJoin(client, there))
            {
                log($"staff: {actor.Id} joined {selected.Id}");
                await worlds.TravelAsync(client, selected.Place);
            }
            return;
        }
        if (command == 393 && body.Left >= 4 && body.Byte() is var scope && scope <= 1 && body.Byte() == 0)
        {
            int length = body.Short();
            if (length != body.Left || length is < 1 or > 128)
                return;
            string name = System.Text.Encoding.UTF8.GetString(body.Rest());
            var target = population.Named(name);
            if (target?.Character is { } player && target.Account is { } account)
            {
                log($"staff: {actor.Id} inspected {player.Id}");
                Place at = player.Place;
                byte[] info = new ProtoWriter().Text(1, player.Name).Number(2, account.Id).Number(3, player.Id)
                    .Flag(4, true).Text(5, account.Nickname).Number(7, player.Breed)
                    .Number(8, Data.Experience.LevelAt(player.Experience)).Number(10, at.X).Number(11, at.Y)
                    .Number(12, at.Altitude).Number(13, at.World).Text(14, ServerName).ToArray();
                result.Short(1).Short(0).Byte(scope).Short(info.Length).Raw(info);
            }
            else
                result.Short(0);
        }
        else if (command == 1 && body.Left == 0)
            result.Text($"{actor.Place.World} ({actor.Place.X}, {actor.Place.Y})");
        else if (command == 274 && body.Left == 0)
        {
            var moderators = population.Everybody().Where(c => c.Account is { Staff: true, IsSimulated: false })
                .Select(c => c.Character?.Name).OfType<string>().ToArray();
            result.Int(moderators.Length);
            foreach (var moderator in moderators)
                result.Text(moderator);
        }
        else
            return;
        await client.SendAsync(new ModeratorResult(command, result.ToArray()));
    }

    /// <summary>What the panel does to the player it shows, by its name, and which of those things is to go where it is.</summary>
    private const short OnPlayer = 190, GoTo = 196;

    /// <summary>The button of the panel that turns the staff mode on and off.</summary>
    private const short StaffModeOf = 180;

    private bool MayJoin(WakfuConnection client, WakfuConnection there) =>
        there != client && there.Character?.Place is { Copy: 0 } && !client.Changes && !Fighting(client);

    private const string ServerName = "Jondo";

    /// <summary>False when it is not a command, or not of somebody who may give them: then it is said as any other text.</summary>
    public async Task<bool> RunAsync(WakfuConnection client, string text)
    {
        if (client.Account is not { Staff: true, IsSimulated: false } || client.Character is not { } character || !text.StartsWith('.'))
            return false;

        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words is [".moderation"])
        {
            // Its client only hears of what it may do when it comes in.
            bool on = !client.Moderates && _moderating.TryAdd(client.Account.Id, 0);
            if (!on)
                _moderating.TryRemove(client.Account.Id, out _);
            log($"staff: {character.Id} moderation {on}");
            await SayAsync(client, Texts.Moderation(client.Language, on));
            return true;
        }

        if (words is [".ogrines", ..])
        {
            var recipient = words.Length == 3 ? population.Named(words[2]) : client;
            int amount = 0;
            Shop.ShopWallet? shop = shopNow();
            if (shop is null || words.Length > 3 || recipient?.Account is not { IsSimulated: false } owner || recipient.Character is not { } hero
                || (words.Length > 1 && (!int.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out amount) || amount <= 0)))
            {
                await SayAsync(client, shop is null ? Texts.NoShop(client.Language) : Texts.OgrinesUsage(client.Language));
                return true;
            }

            int balance = shop.Credit(owner.Id, amount);
            log($"staff: {character.Id} ogrines target={owner.Id} requested={amount} balance={balance}");
            await SayAsync(client, balance < 0 ? Texts.TooManyOgrines(client.Language, Shop.ShopWallet.Most) : $"{hero.Name}: {balance} Ogrines");
            return true;
        }

        if (words is [".present", ..])
        {
            WakfuConnection? to = words.Length == 4 ? population.Named(words[3]) : null;
            bool given = to is { IsSimulated: false } && int.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out int kind)
                && short.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out short many) && many > 0 && await PresentAsync(to, kind, many);
            if (given)
                log($"staff: {character.Id} gives {words[2]} of {words[1]} to {to!.Character?.Id}");
            await SayAsync(client, given ? Texts.PresentGiven(client.Language) : Texts.PresentUsage(client.Language));
            return true;
        }

        if (words is [".challenge", ..])
        {
            await ChallengeAsync(client, character, string.Join(' ', words.Skip(1)));
            return true;
        }

        if (words is [".staff", "on" or "off"])
        {
            await SetStaffAsync(client, words[1] == "on");
            return true;
        }

        if (words is [".lion"] or [".lion", "on" or "off"])
        {
            await looks.SetModeratorAsync(client, words.Length == 2 ? words[1] == "on" : client.ModeratorId != character.Id);
            await SayAsync(client, Texts.StaffLook(client.Language, client.ModeratorId == character.Id));
            return true;
        }

        if (words is [".whois" or ".join" or ".kick", var name])
        {
            var target = population.Named(name);
            if (target?.Character is not { } other || target.Account is not { } account)
            {
                await SayAsync(client, Texts.NoPlayer(client.Language));
                return true;
            }
            log($"staff: {character.Id} {words[0]} {other.Id}");
            if (words[0] == ".whois")
                await SayAsync(client, $"{other.Name} #{other.Id} · {Data.Experience.LevelAt(other.Experience)} · {other.Place.World} ({other.Place.X}, {other.Place.Y})");
            else if (words[0] == ".kick" && !account.Staff && !account.IsSimulated && target != client)
                target.HangUp();
            else if (words[0] == ".join" && MayJoin(client, target))
                await worlds.TravelAsync(client, other.Place);
            else
                await SayAsync(client, Texts.StaffUsage(client.Language));
            return true;
        }

        int[] numbers = [.. words.Skip(1).Select(word => int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number) ? number : 0)];
        if (words[0] == ".item" && numbers.Length is 1 or 2)
        {
            log($"staff: character {character.Id} gets item {numbers[0]}");
            await items.GiveAsync(client, numbers[0], numbers.ElementAtOrDefault(1) is > 0 and var many ? many : 1);
            return true;
        }

        if (words[0] == ".kamas" && numbers.Length == 1)
        {
            await items.PayAsync(client, numbers[0]);
            return true;
        }

        if (words[0] == ".strength" && numbers.Length == 1)
        {
            log($"staff: character {character.Id} strikes {numbers[0]} for each 100");
            client.Strength = Math.Clamp(numbers[0], 1, 1_000_000);
            return true;
        }

        if (words[0] == ".battle" && Battle(client, numbers.Length == 1 ? (BattleKind)numbers[0] : null))
            return true;

        if (words[0] != ".goto" || words.Length is not (2 or 4))
        {
            await SayAsync(client, Texts.StaffUsage(client.Language));
            return true;
        }

        if (!words.Skip(1).All(word => int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            || await Task.Run(() => PlaceOf([.. words.Skip(1).Select(int.Parse)])) is not { } place)
        {
            await SayAsync(client, walks.Maps?.Exists(numbers[0]) == false ? Texts.NoWorld(client.Language) : Texts.NoGround(client.Language));
            return true;
        }

        if (place.World == character.Place.World)
            place = place with { Copy = character.Place.Copy };
        else if (walks.Maps?.IsField(place.World) == true)
        {
            await SayAsync(client, Texts.OnlyInBattle(client.Language));
            return true;
        }

        log($"staff: character {character.Id} goes to {place}");
        await worlds.TravelAsync(client, place);
        return true;
    }

    /// <summary>The environmental quests of the territory one is in, or the one of them that is asked for: by its place in that list, or by how its name begins.</summary>
    private async Task ChallengeAsync(WakfuConnection client, Characters.WakfuCharacter character, string asked)
    {
        if (Challenges is not { } challenges || challenges.LandAt(client) is not { } land || challenges.ChoicesOf(land, client.Language) is not { Count: > 0 } all)
        {
            await SayAsync(client, Texts.NoChallengesHere(client.Language));
            return;
        }

        if (asked.Length == 0)
        {
            await SayAsync(client, Texts.ChallengeUsage(client.Language));
            foreach (var some in all.Index().Chunk(ChallengesInLine))
                await SayAsync(client, string.Join(" · ", some.Select(each => $"{each.Index + 1} {each.Item.Name}{LevelsOf(each.Item)}{(each.Item.Running ? " *" : "")}")));
            return;
        }

        // With what follows «Solo:», «Collaborative:» and the like too: it is what tells one from another.
        const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        bool Begins(string name) => CultureInfo.InvariantCulture.CompareInfo.IsPrefix(name, asked, loose);
        ChallengeChoice? chosen = int.TryParse(asked, NumberStyles.None, CultureInfo.InvariantCulture, out int place) ? all.ElementAtOrDefault(place - 1)
            : all.FirstOrDefault(each => Begins(each.Name)) ?? all.FirstOrDefault(each => each.Name.IndexOf(':') is > 0 and var colon && Begins(each.Name[(colon + 1)..].TrimStart()));
        if (chosen is null || !await challenges.BeginAsync(land.Id, chosen.Id))
        {
            await SayAsync(client, Texts.ChallengeUsage(client.Language));
            return;
        }

        log($"staff: {character.Id} begins challenge {chosen.Id} in territory {land.Id}");
        int level = Data.Experience.LevelAt(character.Experience);
        await SayAsync(client, Texts.ChallengeBegun(client.Language, chosen.Name + LevelsOf(chosen), level >= chosen.MinLevel && (chosen.MaxLevel <= 0 || level <= chosen.MaxLevel)));
    }

    private const int ChallengesInLine = 4;

    private static string LevelsOf(ChallengeChoice each) => each.MinLevel <= 1 && each.MaxLevel is 0 or >= WakfuRules.MostLevel ? "" : $" ({each.MinLevel}-{(each.MaxLevel > 0 ? each.MaxLevel : WakfuRules.MostLevel)})";

    /// <summary>The nearest place to stand to what was asked; without a cell, around the middle of the world.</summary>
    private Place? PlaceOf(int[] asked)
    {
        if (walks.Maps is not { } maps || !maps.Exists(asked[0]))
            return null;
        (int x, int y) = asked.Length == 3 ? (asked[1], asked[2]) : maps.MiddleOf(asked[0]);
        return maps.Nearest(asked[0], x, y);
    }

    /// <summary>In staff mode one looks like a moderator, and nobody can ask it for a duel, an exchange, its party or its guild.</summary>
    private async Task SetStaffAsync(WakfuConnection client, bool enabled)
    {
        if (client.Character is not { } hero)
            return;
        if (!client.Changes && !Fighting(client))
            await looks.SetModeratorAsync(client, enabled);
        if (client.Changes || (client.ModeratorId == hero.Id) != enabled)
        {
            await SayAsync(client, Texts.NotNow(client.Language));
            return;
        }

        client.StaffMode = enabled;
        log($"staff: {hero.Id} mode={(enabled ? 1 : 0)}");
        await SayAsync(client, Texts.StaffMode(client.Language, enabled));
    }

    /// <summary>A line of the server's own in the chat of one player.</summary>
    internal static Task SayAsync(WakfuConnection client, string text) =>
        client.SendAsync(Line(text));

    internal static VicinityChat Line(string text) => new(new Speaker(0, ServerName, 0, 0), text);
}
