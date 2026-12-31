namespace Jondo.Wakfu.Server.Shop;

/// <summary>What whoever runs the server sends to an account: it waits where what has been bought does, whether there is a shop or not.</summary>
public sealed partial class ShopWallet
{
    /// <summary>What a gift is kept as that nobody has bought.</summary>
    internal const string FromTheServer = "@server";

    public const int MostSent = 9999;

    /// <summary>Whether something that was sent has not been taken yet.</summary>
    internal bool HasSent(long account)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT 1 FROM ShopGifts WHERE Account=$account AND Offer=$offer AND Quantity>0 LIMIT 1";
        command.Parameters.AddWithValue("$account", account);
        command.Parameters.AddWithValue("$offer", FromTheServer);
        return command.ExecuteScalar() is not null;
    }

    internal void Send(long account, int item, int quantity)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO ShopGifts(Account,Offer,Item,Quantity) VALUES($account,$offer,$item,$quantity)";
        command.Parameters.AddWithValue("$account", account);
        command.Parameters.AddWithValue("$offer", FromTheServer);
        command.Parameters.AddWithValue("$item", item);
        command.Parameters.AddWithValue("$quantity", quantity);
        command.ExecuteNonQuery();
    }
}
