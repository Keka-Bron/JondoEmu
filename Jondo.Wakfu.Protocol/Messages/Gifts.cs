using System.Text;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Some things given together, by the name the player reads.</summary>
/// <param name="Things">Each with the name by which its client asks for it.</param>
public sealed record GiftPackage(string Title, string Words, IReadOnlyList<(string Id, int Item, int Quantity)> Things);

/// <summary>
/// What waits under the client's Gift Items, which is where it sends whoever has bought something in its shop («refer to the gift interface to
/// collect your items», shop.purchaseSuccessWarning). What is won goes under Rewards, with <see cref="PrizesWaiting"/>.
/// </summary>
public sealed record GiftList(IReadOnlyList<GiftPackage> Packages) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Short(Packages.Count);
        foreach (GiftPackage package in Packages)
        {
            Text(writer, package.Title);
            Text(writer, package.Words);
            writer.Short(package.Things.Count);
            foreach (var (id, item, quantity) in package.Things)
            {
                Text(writer, id);
                writer.Int(item).Short(quantity);
            }
        }

        writer.Bool(false);                              // whether there are more than fit
    }

    private static void Text(WireWriter writer, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        writer.Short(bytes.Length).Raw(bytes);
    }
}

/// <summary>Whether the gift that has been asked for has been given. The client answers its own requests in the order it made them.</summary>
public sealed record GiftTaken(bool Given) : IToClient
{
    public void Write(WireWriter writer) => writer.Bool(Given);
}

/// <summary>Somebody takes one of a gift, or all there are of it.</summary>
public sealed record GiftTakeRequest(string Id, bool All)
{
    public static GiftTakeRequest Read(WireReader reader)
    {
        string id = Encoding.UTF8.GetString(reader.Raw(reader.Short()));
        return new GiftTakeRequest(id, reader.Byte() != 0);
    }
}
