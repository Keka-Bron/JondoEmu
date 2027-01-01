using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Looks;

/// <summary>The cosmetics of the accounts: learning them, putting looks together and wearing them.</summary>
public sealed class LooksHandler(IWakfuLooks store, Population population, Action<string> log)
{
    /// <summary>How many looks an account may keep, as in the client, and the longest name we take.</summary>
    private const int MostPresets = 100, LongestName = 100;

    /// <summary>Where the pieces are that some cosmetics change the looks of.</summary>
    private static readonly Dictionary<int, CosmeticKind> Covers = new()
    {
        [0] = CosmeticKind.Head, [3] = CosmeticKind.Shoulders, [5] = CosmeticKind.Chest, [12] = CosmeticKind.Boots, [13] = CosmeticKind.Back,
        [15] = CosmeticKind.FirstWeapon, [16] = CosmeticKind.SecondWeapon, [22] = CosmeticKind.Pet, [24] = CosmeticKind.Mount,
    };

    private static readonly CosmeticKind[] Seen = [CosmeticKind.Costume, CosmeticKind.Sprint, CosmeticKind.Aura, CosmeticKind.Title, CosmeticKind.Accessory];

    private IReadOnlyDictionary<int, Emote> _emotes = new Dictionary<int, Emote>();

    private IReadOnlyList<int> _guides = [];

    public void UseClient(string folder) => (_emotes, _guides) = (Emote.All(folder), Guide.All(folder));

    /// <summary>Whether somebody has its hands full, such as in a fight: then it looks as it did.</summary>
    public Func<WakfuConnection, bool> IsBusy { get; set; } = _ => false;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["EmoteRequest"] = (client, body) => EmoteAsync(client, EmoteRequest.Read(body));
        handlers["SitRequest"] = (client, _) => SitAsync(client);
        handlers["CosmeticsSeenRequest"] = (client, body) =>
        {
            var kind = (CosmeticKind)body.Int();
            for (int left = body.Int(); left > 0 && body.Left >= sizeof(int) && client.Account is { } account; left--)
                store.MarkSeen(account.Id, LessonOf(kind), body.Int());
            return Task.CompletedTask;
        };
        handlers["GuidesRequest"] = (client, body) =>
        {
            Lesson lesson = body.Bool() ? Lesson.GuideShown : Lesson.GuideRead;
            for (int left = body.Int(); left > 0 && body.Left >= sizeof(int) && client.Account is { } account; left--)
                if (body.Int() is var guide && _guides.Contains(guide))
                    store.Learn(account.Id, lesson, guide);
            return Task.CompletedTask;
        };
        handlers["PresetMakeRequest"] = (client, body) => MakeAsync(client, body.ShortText());
        handlers["PresetCopyRequest"] = (client, body) => CopyAsync(client, PresetCopyRequest.Read(body));
        handlers["PresetDropRequest"] = (client, body) => DropAsync(client, body.Int());
        handlers["PresetChangeRequest"] = (client, body) => ChangeAsync(client, PresetChangeRequest.Read(body));
        handlers["PresetFillRequest"] = (client, body) =>
        {
            PresetFillRequest asked = PresetFillRequest.Read(body);
            return FillAsync(client, asked.Id, _ => asked.Preset.Worn);
        };
        handlers["PresetPieceRequest"] = (client, body) =>
        {
            PresetPieceRequest asked = PresetPieceRequest.Read(body);
            return FillAsync(client, asked.Id, worn => With(worn, asked));
        };
        handlers["PresetUseRequest"] = (client, body) => UseAsync(client, body.Int(), body.Long(), body.Bool());
    }

    public Func<WakfuConnection, int, Task> Emoted { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Something makes it do an emote, whether it knows it or not.</summary>
    public Task DoAsync(WakfuConnection client, int emote) => EmoteAsync(client, new EmoteRequest(emote, 0), made: true);

    private async Task EmoteAsync(WakfuConnection client, EmoteRequest asked, bool made = false)
    {
        if (client.Character is not { } character || IsBusy(client) || !made && !KnowsEmote(client, asked.Emote))
            return;
        // Only those in sight can be told apart by the clients.
        long target = population.Around(client).Any(other => other.Character?.Id == asked.Target) ? asked.Target : 0;
        var emotes = new Emotes(character.Id, asked.Emote, target);
        client.Emote = asked.Emote;
        await client.SendAsync(emotes);
        await population.TellAroundAsync(client, emotes);
        await Emoted(client, asked.Emote);
        if (_emotes.GetValueOrDefault(asked.Emote) is { Lasts: false } kind)
            _ = EndAsync(client, asked.Emote, kind.Milliseconds);
    }

    /// <summary>The order that everybody has to sit down; the same one again gets up.</summary>
    private async Task SitAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || IsBusy(client))
            return;
        bool sitting = client is { Emote: Emote.Sit, Rests: true };
        await StopEmoteAsync(client);
        if (sitting)
            return;
        (client.Emote, client.Rests) = (Emote.Sit, true);
        var sits = new Rests(character.Id);
        await client.SendAsync(sits);
        await population.TellAroundAsync(client, sits);
        await Emoted(client, Emote.Sit);
    }

    private async Task EndAsync(WakfuConnection client, int emote, int milliseconds)
    {
        await Task.Delay(milliseconds);
        if (client.Emote != emote)
            return;
        try
        {
            await StopEmoteAsync(client);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // It has gone meanwhile.
        }
    }

    /// <summary>The emote is over, or the character does something else.</summary>
    /// <param name="itKnows">Its own client has said so.</param>
    public async Task StopEmoteAsync(WakfuConnection client, bool itKnows = false)
    {
        if (client is not { Character: { } character, Emote: { } emote })
            return;
        IToClient over = client.Rests ? new Rests(character.Id, Occupation.Cancelled) : new Emotes(character.Id, emote) { State = Occupation.Cancelled };
        (client.Emote, client.Rests) = (null, false);
        if (!itKnows)
            await client.SendAsync(over);
        await population.TellAroundAsync(client, over);
    }

    // A session-only wardrobe entry. It never grants tradable items or changes the saved preset.
    internal const int ModeratorPreset = 1_000_138;
    private static bool Reserved(CosmeticKind kind, int id) =>
        (kind, id) is (CosmeticKind.Costume, 27345 or 14787) or (CosmeticKind.Title, 138);

    private IEnumerable<CosmeticPreset> Available(WakfuConnection client, long account)
    {
        foreach (var preset in store.Presets(account))
            yield return preset;
        if (client.Moderates)
            yield return new CosmeticPreset(ModeratorPreset, NoIcon, Texts.In(client.Language,
                "Moderator", "Moderador", "Modérateur", "Moderador", "Модератор"))
            {
                HidesHat = false,
                Worn = new Dictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>>
                {
                    [CosmeticKind.Costume] = [new(27345)],
                    [CosmeticKind.Title] = [new(138)],
                },
            };
    }

    /// <summary>All the account has to look like something, before its client shows any of its characters.</summary>
    public Task TellAsync(WakfuConnection client) => client.Account is not { Id: var account } ? Task.CompletedTask : client.SendAsync(new KnownLooks(
        Enum.GetValues<CosmeticKind>().SelectMany(kind => store.Learnt(account, LessonOf(kind)).Select(id => (kind, id))),
        Available(client, account), store.InUse(account).Select(each => (each.Key, each.Value)), EmotesOf(account), store.Learnt(account, Lesson.Furniture))
        {
            Guides = (store.Learnt(account, Lesson.GuideShown), [.. store.Learnt(account, Lesson.GuideShown).Except(store.Learnt(account, Lesson.GuideRead))]),
            Unseen = store.Unseen(account) is { Count: > 0 } news ? Enum.GetValues<CosmeticKind>().SelectMany(kind => news.Where(each => each.Lesson == LessonOf(kind)).Select(each => (kind, each.Id))).ToLookup(each => each.kind, each => each.Id) : null,
        });

    public OutfitSheet OutfitOf(long account, long character) => PresetOf(account, character) is not { } preset ? OutfitSheet.None : new OutfitSheet
    {
        Costume = preset.First(CosmeticKind.Costume)?.Id ?? 0,
        Sprint = preset.First(CosmeticKind.Sprint)?.Id ?? 0,
        Aura = preset.First(CosmeticKind.Aura)?.Id ?? 0,
        Title = preset.First(CosmeticKind.Title)?.Id ?? 0,
        ShowsHat = !preset.HidesHat,
        Accessories = [.. preset.Worn.GetValueOrDefault(CosmeticKind.Accessory)?.Select(piece => piece.Id) ?? []],
    };

    /// <summary>What it wears with the looks it has chosen for each piece.</summary>
    public IReadOnlyList<WornPiece> Dress(long account, long character, IReadOnlyList<WornPiece> worn) => PresetOf(account, character) is not { } preset ? worn
        : [.. worn.Select(piece => Covers.TryGetValue(piece.Position, out CosmeticKind kind) && preset.First(kind) is { } over ? piece with { Look = over.Id } : piece)];

    public async Task LearnAsync(WakfuConnection client, CosmeticKind kind, params IReadOnlyList<int> ids)
    {
        if (client.Account is { } account && ids.Where(id => !Reserved(kind, id) && store.Learn(account.Id, LessonOf(kind), id)).ToList() is { Count: > 0 } news)
        {
            foreach (int id in news)
                store.MarkUnseen(account.Id, LessonOf(kind), id);
            await client.SendAsync(new CosmeticsLearnt(kind, news));
        }
    }

    public bool Knows(WakfuConnection client, CosmeticKind kind, int id) =>
        client.Account is { } account && store.Learnt(account.Id, LessonOf(kind)).Contains(id);

    /// <summary>Whether it has a cosmetic, of whatever kind but the accessories (eQq).</summary>
    public bool KnowsCosmetic(WakfuConnection client, int id) => Enum.GetValues<CosmeticKind>().Any(kind => kind != CosmeticKind.Accessory && Knows(client, kind, id));

    public bool KnowsEmote(WakfuConnection client, int emote) => client.Account is { } account && EmotesOf(account.Id).Contains(emote);

    private int[] EmotesOf(long account) => [.. Emote.FromTheStart.Union(store.Learnt(account, Lesson.Emote))];

    public bool KnowsRecipe(WakfuConnection client, int recipe) => client.Account is { } account && store.Learnt(account.Id, Lesson.Recipe).Contains(recipe);

    public bool KnowsFurniture(WakfuConnection client, int item) => client.Account is { } account && store.Learnt(account.Id, Lesson.Furniture).Contains(item);

    public async Task LearnFurnitureAsync(WakfuConnection client, IEnumerable<int> items)
    {
        if (client.Account is { } account && items.Where(item => store.Learn(account.Id, Lesson.Furniture, item)).ToList() is { Count: > 0 } news)
            await client.SendAsync(new FurnitureLearnt(news));
    }

    public Task<bool> LearnEmoteAsync(WakfuConnection client, int emote) => TryAsync(client, Lesson.Emote, emote, known => new EmoteLearnt(emote, !known));

    public Task<bool> LearnRecipeAsync(WakfuConnection client, int craft, int recipe) =>
        TryAsync(client, Lesson.Recipe, recipe, known => known ? null : new RecipeLearnt(craft, recipe));

    public IReadOnlyList<int> RecipesOf(long account) => store.Learnt(account, Lesson.Recipe);

    private async Task<bool> TryAsync(WakfuConnection client, Lesson lesson, int id, Func<bool, IToClient?> news)
    {
        if (client.Account is not { } account)
            return false;
        bool learnt = store.Learn(account.Id, lesson, id);
        if (news(!learnt) is { } told)
            await client.SendAsync(told);
        return learnt;
    }

    private static Lesson LessonOf(CosmeticKind kind) => Lesson.Cosmetic + (int)kind;

    private CosmeticPreset? PresetOf(long account, long character) =>
        store.InUse(account).TryGetValue(character, out int id) ? store.Presets(account).FirstOrDefault(preset => preset.Id == id) : null;

    private long Now => Clock.GetUtcNow().ToUnixTimeMilliseconds();

    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    private static string Named(string name) => name.Trim() is { Length: > LongestName } text ? text[..LongestName] : name.Trim();

    private async Task MakeAsync(WakfuConnection client, string name)
    {
        if (client.Account is not { } account)
            return;
        IReadOnlyList<CosmeticPreset> presets = store.Presets(account.Id);
        if (presets.Count >= MostPresets)
        {
            await client.SendAsync(new PresetMade(PresetResult.NoRoom, 0, ""));
            return;
        }

        var made = new CosmeticPreset(IdAfter(presets), NoIcon, Named(name)) { Changed = Now };
        store.Save(account.Id, made);
        await client.SendAsync(new PresetMade(PresetResult.Done, made.Id, made.Name));
    }

    private const int NoIcon = -1;

    private static int IdAfter(IReadOnlyList<CosmeticPreset> presets) => presets.Select(preset => preset.Id).DefaultIfEmpty(0).Max() + 1;

    private async Task CopyAsync(WakfuConnection client, PresetCopyRequest asked)
    {
        if (client.Account is not { } account)
            return;
        IReadOnlyList<CosmeticPreset> presets = store.Presets(account.Id);
        CosmeticPreset? copied = presets.FirstOrDefault(preset => preset.Id == asked.Id);
        PresetResult result = copied is null ? PresetResult.UnknownPreset : presets.Count >= MostPresets ? PresetResult.NoRoom : PresetResult.Done;
        CosmeticPreset? copy = result == PresetResult.Done ? copied! with { Id = IdAfter(presets), Icon = asked.Icon, Name = Named(asked.Name), Changed = Now } : null;
        if (copy is not null)
            store.Save(account.Id, copy);
        await client.SendAsync(new PresetCopied(result, copy));
    }

    private async Task DropAsync(WakfuConnection client, int id)
    {
        if (client.Account is not { } account)
            return;
        IReadOnlyList<CosmeticPreset> presets = store.Presets(account.Id);
        PresetResult result = presets.All(preset => preset.Id != id) ? PresetResult.UnknownPreset : presets.Count == 1 ? PresetResult.NeedsOne
            : IsBusy(client) ? PresetResult.InFight : PresetResult.Done;
        CosmeticPreset? before = client.Character is { } character ? PresetOf(account.Id, character.Id) : null;
        if (result == PresetResult.Done)
            store.Drop(account.Id, id);
        await client.SendAsync(new PresetDropped(result, id));
        if (result == PresetResult.Done && before?.Id == id)
            await ShowAsync(client, before, null);
    }

    private async Task ChangeAsync(WakfuConnection client, PresetChangeRequest asked)
    {
        if (client.Account is not { } account || store.Presets(account.Id).FirstOrDefault(each => each.Id == asked.Id) is not { } preset)
            return;
        CosmeticPreset now = preset with
        {
            Icon = asked.Icon ?? preset.Icon, HidesHat = asked.HidesHat ?? preset.HidesHat, Changed = Now,
            Name = asked.Name is { } name && Named(name) is { Length: > 0 } given ? given : preset.Name,
        };
        store.Save(account.Id, now);
        await client.SendAsync(new PresetChanged(now));
        if (now.HidesHat != preset.HidesHat && Wears(client, now.Id))
            await ShowAsync(client, preset, now);
    }

    private static IReadOnlyDictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>> With(IReadOnlyDictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>> worn, PresetPieceRequest asked)
    {
        // Only of accessories may one have several.
        IEnumerable<CosmeticPiece> others = asked.Piece is null || (asked.Puts && asked.Kind != CosmeticKind.Accessory) ? []
            : worn.GetValueOrDefault(asked.Kind)?.Where(piece => piece.Id != asked.Piece.Id) ?? [];
        return new Dictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>>(worn) { [asked.Kind] = asked is { Puts: true, Piece: { } more } ? [.. others, more] : [.. others] };
    }

    /// <summary>Changes what there is in a preset, unless it is with something the account has not learnt.</summary>
    private async Task FillAsync(
        WakfuConnection client, int id, Func<IReadOnlyDictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>>, IReadOnlyDictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>>> how)
    {
        if (client.Account is not { } account)
            return;
        CosmeticPreset? preset = store.Presets(account.Id).FirstOrDefault(each => each.Id == id);
        var wanted = how(preset?.Worn ?? new Dictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>>());
        PresetResult result = preset is null ? PresetResult.UnknownPreset : IsBusy(client) && Wears(client, id) ? PresetResult.InFight : PresetResult.Done;
        if (result == PresetResult.Done && wanted.Any(worn => worn.Value.Any(piece => Reserved(worn.Key, piece.Id) || !store.Learnt(account.Id, LessonOf(worn.Key)).Contains(piece.Id))))
        {
            log($"account {account.Id} fills preset {id} with cosmetics it has not learnt");
            result = PresetResult.UnknownCosmetic;
        }

        if (result != PresetResult.Done)
        {
            await client.SendAsync(new PresetFilled(result, null));
            return;
        }

        CosmeticPreset now = preset! with { Worn = wanted.Where(worn => worn.Value.Count > 0).ToDictionary(), Changed = Now };
        store.Save(account.Id, now);
        await client.SendAsync(new PresetFilled(result, now));
        if (Wears(client, now.Id))
            await ShowAsync(client, preset, now);
    }

    private bool Wears(WakfuConnection client, int preset) =>
        client is { Account: { } account, Character: { } character } && store.InUse(account.Id).GetValueOrDefault(character.Id, NoIcon) == preset;

    private async Task UseAsync(WakfuConnection client, int id, long characterId, bool on)
    {
        if (client is not { Account: { } account, Character: { } character } || characterId != character.Id)
            return;
        if (id == ModeratorPreset)
        {
            var status = !client.Moderates ? PresetResult.UnknownPreset
                : IsBusy(client) ? PresetResult.InFight : PresetResult.Done;
            await client.SendAsync(new PresetInUse(status, id, characterId));
            if (status == PresetResult.Done)
                await SetModeratorAsync(client, on);
            return;
        }
        CosmeticPreset? before = PresetOf(account.Id, character.Id), now = on ? store.Presets(account.Id).FirstOrDefault(preset => preset.Id == id) : null;
        PresetResult result = on && now is null ? PresetResult.UnknownPreset : IsBusy(client) ? PresetResult.InFight : PresetResult.Done;
        if (result == PresetResult.Done)
        {
            store.Use(account.Id, character.Id, now?.Id);
            if (client.ModeratorId == character.Id)
                await SetModeratorAsync(client, false);
        }
        await client.SendAsync(new PresetInUse(result, id, character.Id));
        if (result == PresetResult.Done)
            await ShowAsync(client, before, now);
    }

    internal async Task SetModeratorAsync(WakfuConnection client, bool on)
    {
        if (client.Account is not { Staff: true, IsSimulated: false } || client.Character is not { } character || IsBusy(client))
            return;
        client.ModeratorId = on ? character.Id : null;
        log($"staff: {character.Id} moderator appearance {on}");
        OutfitSeen seen = new(character.Id, client.Outfit);
        await client.SendAsync(seen);
        await population.TellAroundAsync(client, seen);
    }

    /// <summary>Everybody around, and the player, see its character as it is now.</summary>
    private async Task ShowAsync(WakfuConnection client, CosmeticPreset? before, CosmeticPreset? now)
    {
        if (client is not { Account: { } account, Character: { } character })
            return;
        client.Outfit = OutfitOf(account.Id, character.Id);

        CosmeticKind[] kinds = [.. Enum.GetValues<CosmeticKind>().Where(kind => !Pieces(before, kind).SequenceEqual(Pieces(now, kind)))];
        List<IToClient> news = [];
        if (kinds.Any(kind => Seen.Contains(kind)) || before?.HidesHat != now?.HidesHat)
            news.Add(new OutfitSeen(character.Id, client.Outfit));
        if (kinds.Any(Covers.ContainsValue))
            news.Add(new WornSeen(character.Id, client.Builds?.Seen ?? []));
        if (kinds.Any(k => k is CosmeticKind.Pet or CosmeticKind.Mount))
        {
            var visible = Pets.PetHandler.Visible(client.Builds);
            news.Add(new PetsSeen(character.Id, visible.Pet, visible.Mount));
        }
        foreach (IToClient each in news)
        {
            await client.SendAsync(each);
            await population.TellAroundAsync(client, each);
        }

        if (kinds.Length > 0)
            await client.SendAsync(new LooksChanged(character.Id, kinds));
    }

    private static IReadOnlyList<CosmeticPiece> Pieces(CosmeticPreset? preset, CosmeticKind kind) => preset?.Worn.GetValueOrDefault(kind) ?? [];
}
