using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ShopCharacterSlotsTests
{
    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        CharacterSlotEntitlements.EnsureSchema(connection);
        return connection;
    }

    [Theory]
    [InlineData(5, 27)]
    [InlineData(8, 24)]
    [InlineData(20, 12)]
    public void Purchased_slots_raise_only_the_buyers_limit_and_never_exceed_32(int baseSlots, int purchases)
    {
        using var connection = Open();
        using (var transaction = connection.BeginTransaction())
        {
            CharacterSlotEntitlements.Grant(connection, transaction, 101, purchases, baseSlots);
            transaction.Commit();
        }
        Assert.Equal(32, CharacterSlotEntitlements.LimitFor(connection, null, 101, baseSlots));
        Assert.Equal(baseSlots, CharacterSlotEntitlements.LimitFor(connection, null, 202, baseSlots));

        using var refused = connection.BeginTransaction();
        var error = Assert.Throws<ShopException>(() =>
            CharacterSlotEntitlements.Grant(connection, refused, 101, 1, baseSlots));
        Assert.Equal(409, error.StatusCode);
        Assert.Equal("character_slot_limit", error.Code);
        refused.Rollback();
        Assert.Equal(32, CharacterSlotEntitlements.LimitFor(connection, null, 101, baseSlots));
    }

    [Fact]
    public void A_failed_checkout_rolls_back_the_slots_with_the_receipt_and_debit()
    {
        using var connection = Open();
        using (var transaction = connection.BeginTransaction())
        {
            CharacterSlotEntitlements.Grant(connection, transaction, 101, 2, 8);
            Assert.Equal(10, CharacterSlotEntitlements.LimitFor(connection, transaction, 101, 8));
            transaction.Rollback();
        }
        Assert.Equal(8, CharacterSlotEntitlements.LimitFor(connection, null, 101, 8));
    }

    [Fact]
    public void Multiple_lines_in_one_transaction_share_the_same_remaining_allowance()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        CharacterSlotEntitlements.Grant(connection, transaction, 101, 23, 8);
        CharacterSlotEntitlements.Grant(connection, transaction, 101, 1, 8);
        Assert.Throws<ShopException>(() =>
            CharacterSlotEntitlements.Grant(connection, transaction, 101, 1, 8));
        Assert.Equal(32, CharacterSlotEntitlements.LimitFor(connection, transaction, 101, 8));
        transaction.Rollback();
        Assert.Equal(8, CharacterSlotEntitlements.LimitFor(connection, null, 101, 8));
    }

    [Theory]
    [InlineData(101, 0, 8)]
    [InlineData(101, -1, 8)]
    [InlineData(0, 1, 8)]
    [InlineData(101, 25, 8)]
    [InlineData(101, 1, 32)]
    public void Invalid_or_excessive_grants_do_not_create_entitlements(long account, int count, int baseSlots)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        Assert.Throws<ShopException>(() =>
            CharacterSlotEntitlements.Grant(connection, transaction, account, count, baseSlots));
        Assert.Equal(baseSlots, CharacterSlotEntitlements.LimitFor(connection, transaction, account, baseSlots));
    }
}
