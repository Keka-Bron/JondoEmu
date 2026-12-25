using System.Text.Json;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Presents: the blank label takes a name, the wrapping table puts things in the box the paper makes, with the label
/// if there is one, and whoever the present is for finds them inside.
/// </summary>
internal static class Dofus2Wraps
{
    // Effects.d2o
    public const int WrappedBy = 1082, WrapsInto = 1083, For = 1086;

    /// <summary>This server's own effect: the row of what a present holds.</summary>
    public const int Contents = -21;

    public const int WrittenLabel = 13014;

    /// <summary>The client tells both limits (information 1/341) and no data gives them.</summary>
    internal const int MostObjects = 100, MostPods = 1000;

    private sealed record Inside(int Gid, int Quantity, int[][] Effects);

    /// <summary>Makes sure of the table of the presents.</summary>
    private static void Ready() =>
        Dofus2Ledger.Open("CREATE TABLE IF NOT EXISTS Dofus2Presents (Id INTEGER PRIMARY KEY AUTOINCREMENT, Content TEXT NOT NULL);").Dispose();

    /// <summary>The present a paper makes, or 0.</summary>
    public static int PresentOf(int gid) => Dofus2Items.Template(gid) is { } template
        ? Dofus2ItemUse.LinesOf(template).Where(l => l.Id == WrapsInto).Select(l => l.Value).FirstOrDefault(Dofus2Items.Exists) : 0;

    /// <summary>A blank label used on somebody becomes one with the name.</summary>
    public static void WriteLabel(Dofus2ItemUse.Use use, int gid)
    {
        if (use.Target == use.Player || !Dofus2Items.Exists(gid))
        {
            use.Refuse(1, 238);
            return;
        }
        use.Spent = use.Done = true;
        var label = new Dofus2Item { Gid = gid, Quantity = 1, Effects = [(For, Dofus2JobStore.SignatureOf(use.Target.Character.Name))] };
        var (item, created) = Dofus2Items.Receive(use.Player.Character.Id, use.Player.Inventory, label, 1);
        use.Messages.Add(created ? new ObjectAddedMessage { Object = item.ToObjectItem() }
            : new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity });
    }

    /// <summary>The box, with its contents kept apart.</summary>
    public static Dofus2Item Wrap(int present, string wrapper, int recipient, IEnumerable<(Dofus2Item Item, int Quantity)> inside)
    {
        Ready();
        string content = JsonSerializer.Serialize(inside.Select(i =>
            new Inside(i.Item.Gid, i.Quantity, i.Item.Effects.Select(e => new[] { e.EffectId, e.Value }).ToArray())).ToList());
        int row = (int)Dofus2EstateDb.Run("INSERT INTO Dofus2Presents (Content) VALUES ($1);", content);
        List<(int EffectId, int Value)> effects = [(WrappedBy, Dofus2JobStore.SignatureOf(wrapper)), (Contents, row)];
        if (recipient != 0) effects.Add((For, recipient));
        return new Dofus2Item { Gid = present, Quantity = 1, Effects = effects };
    }

    /// <summary>Opens a present somebody wrapped; false when the item is none.</summary>
    public static async Task<bool> OpenAsync(Dofus2Player player, Dofus2Item present)
    {
        int row = Dofus2ItemEffects.Get(present, Contents);
        if (row == 0) return false;
        string recipient = Dofus2ItemEffects.Get(present, For) is > 0 and var name ? Dofus2JobStore.NameOf(name) : "";
        if (recipient.Length > 0 && !string.Equals(recipient, player.Character.Name, StringComparison.OrdinalIgnoreCase))
        {
            await player.Connection.SendAsync(Dofus2Belongings.Line(1, 340, recipient));
            return true;
        }
        var messages = Open(player, present, row);
        await player.Connection.SendAsync([.. messages, Dofus2World.WeightOf(player)]);
        return true;
    }

    /// <summary>The present goes and what it holds comes, in one move.</summary>
    internal static List<NetworkMessage> Open(Dofus2Player player, Dofus2Item present, int row) => Dofus2Ledger.Together(() =>
    {
        Ready();
        string content = Dofus2EstateDb.Read("SELECT Content FROM Dofus2Presents WHERE Id = $1;", r => r.GetString(0), row).FirstOrDefault() ?? "[]";
        Dofus2EstateDb.Run("DELETE FROM Dofus2Presents WHERE Id = $1;", row);
        var messages = new List<NetworkMessage>();
        Dofus2Inventory.Take(player, present, 1, messages);
        foreach (var inside in JsonSerializer.Deserialize<List<Inside>>(content)!)
        {
            var given = new Dofus2Item { Gid = inside.Gid, Quantity = 1, Effects = inside.Effects.Select(e => (e[0], e[1])).ToList() };
            var (item, created) = Dofus2Items.Receive(player.Character.Id, player.Inventory, given, inside.Quantity);
            messages.Add(created ? new ObjectAddedMessage { Object = item.ToObjectItem() }
                : new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity });
            messages.Add(Dofus2Belongings.Line(0, 21, inside.Quantity, inside.Gid));
        }
        return messages;
    }, player);
}

/// <summary>The wrapping table (skill 209): no recipe, the paper says what it makes.</summary>
internal sealed partial class Dofus2Jobs
{
    private static async Task WrapAsync(Bench bench)
    {
        var papers = bench.Table.Where(s => Dofus2Wraps.PresentOf(s.Item.Gid) != 0).ToList();
        var labels = bench.Table.Where(s => s.Item.Gid == Dofus2Wraps.WrittenLabel).ToList();
        var inside = bench.Table.Except(papers).Except(labels).ToList();
        if (papers is not [{ Quantity: 1 } paper] || labels.Count > 1 || labels.Any(l => l.Quantity != 1) || inside.Count == 0
            || bench.Table.Any(s => !s.Holds()) || inside.Any(s => Dofus2ItemEffects.IsLinked(s.Item)))
        {
            await ImpossibleAsync(bench);
            return;
        }
        if (inside.Sum(s => s.Quantity) > Dofus2Wraps.MostObjects
            || inside.Sum(s => (Dofus2Items.Template(s.Item.Gid)?.Weight ?? 0) * s.Quantity) > Dofus2Wraps.MostPods)
        {
            await ImpossibleAsync(bench, Info(1, 341, Dofus2Wraps.MostObjects, Dofus2Wraps.MostPods));
            return;
        }
        // Everything changes hands before anything is sent: a bag may change while a message goes out.
        var wrapped = Dofus2Ledger.Together(() =>
        {
            if (bench.Table.Any(s => !s.Holds())) return null;
            var box = Dofus2Wraps.Wrap(Dofus2Wraps.PresentOf(paper.Item.Gid), bench.Crafter.Character.Name,
                labels.Count == 0 ? 0 : Dofus2ItemEffects.Get(labels[0].Item, Dofus2Wraps.For), inside.Select(s => (s.Item, s.Quantity)));
            var from = bench.Table.Select(s => (s.Owner, Message: Consume(s.Owner, s.Item, s.Quantity))).ToList();
            return new { Present = box, Taken = from, Given = Put(bench.Beneficiary, box, 1) };
        }, [.. bench.Both]);
        if (wrapped is null)
        {
            await ImpossibleAsync(bench);
            return;
        }
        var (present, taken, given) = (wrapped.Present, wrapped.Taken, wrapped.Given);
        foreach (var (owner, message) in taken) await owner.Connection.SendAsync(message);
        await bench.Beneficiary.Connection.SendAsync(given, Dofus2World.WeightOf(bench.Beneficiary));
        await bench.SendAsync(new ExchangeCraftResultWithObjectDescMessage { CraftResult = Success, ObjectInfo = Described(present) });
        await ShowResultAsync(bench.Crafter, Success, present.Gid);
        await ClearTableAsync(bench);
    }
}
