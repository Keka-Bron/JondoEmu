using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// The native kama exchange (BaK) lists, buys and collects over the game socket, not over HAAPI HTTP.
/// Keep this handler account-bound and under the existing session packet turn.
/// </summary>
internal static class BakNativePacket
{
    /// <summary>The kamas of the account waiting in the exchange: a sale, or an offer called off.</summary>
    internal static Task SendBuffersAsync(GameSession session)
    {
        if (!session.IsAuthenticated || session.AccountId <= 0 || session.ServerId <= 0) return Task.CompletedTask;
        var buffer = BakExchangeStore.Live.Buffer(session.AccountId, session.ServerId);
        return session.SendAsync(new KamaExchangeBuffersEvent(
            buffer.Kamas > 0 ? [new KamaExchangeBuffer(buffer.Id, buffer.Kamas)] : []));
    }

    /// <summary>Sends every kama waiting to the account's bank, and tells the client how it went.</summary>
    internal static async Task CollectAsync(GameSession session)
    {
        if (!Eligible(session)) return;
        var result = KamaExchangeResult.Refused0;
        try
        {
            if (BakExchangeStore.Live.CollectToBank(session.AccountId, session.ServerId) > 0)
            {
                result = KamaExchangeResult.Success;
                await Handlers.BankHandler.RefreshWindowsAsync(new AccountOnServer(session.AccountId, session.ServerId), null);
            }
        }
        catch (ShopException ex) { Program.LogDebug($"[BaK] Collecting refused ({ex.Code})."); }
        await session.SendAsync(new KamaExchangeResultEvent(KamaExchangeAction.CollectKamas, result));
        await SendBuffersAsync(session);
    }

    private static bool Eligible(GameSession session)
    {
        if (session.IsAuthenticated && session.IsInWorld && session.AccountId > 0 && session.CharacterId > 0
            && session.ServerId > 0 && session.HasTransport && session.State.Trade is null
            && session.State.Commission is null && session.State.Barter is null) return true;
        Program.LogDebug("[BaK] Refused: no active, eligible game session.");
        return false;
    }

    internal static async Task HandleAsync(GameSession session, KamaExchangeOrderRequest request)
    {
        if (!Eligible(session)) return;

        // Verified live Dofus 3.6.10.10 packets:
        // 3 = create Kama offer, 4 = create Ogrine offer,
        // 6 = buy Ogrines immediately.
        // All four wire fields = [Kamas, action, rate, Ogrines].
        // Other action IDs, including an unverified reverse direct-buy ID,
        // are never guessed or charged.
        if (request.Action is not (KamaExchangeAction.OfferKamas or KamaExchangeAction.OfferOgrines or KamaExchangeAction.BuyOgrines))
        {
            Program.LogDebug($"[BaK] Native action {request.Action} is unsupported.");
            return;
        }

        if (request.Kamas < 1 || request.Kamas > BakExchangeStore.MaximumKamas
            || request.Ogrines < 1 || request.Ogrines > BakExchangeStore.MaximumOgrines
            || request.Rate < 1 || request.Rate > BakExchangeStore.MaximumRate)
        {
            Program.LogDebug("[BaK] Native request rejected: invalid quantities.");
            return;
        }

        var result = KamaExchangeResult.Refused0;
        long bought = 0;
        bool spendingCharacterKamas = request.Action is KamaExchangeAction.OfferKamas or KamaExchangeAction.BuyOgrines;
        try
        {
            long before = session.State.Kamas;
            if (spendingCharacterKamas)
            {
                // Instant purchases may execute below the user's limit price.
                // Only a fixed Kama listing needs the full declared amount up front.
                if (request.Action == KamaExchangeAction.OfferKamas && before < request.Kamas)
                    throw new ShopException(402, "insufficient_kamas");
                // The caller already owns this session's packet turn and SessionContext;
                // DO NOT reenter it via BakExchangeService.TransferAsync.
                // Persist outstanding gameplay awards before the atomic BaK debit.
                DatabaseManager.SaveCurrentCharacter();
            }

            var market = BakExchangeStore.Live;
            if (request.Action is KamaExchangeAction.OfferKamas or KamaExchangeAction.OfferOgrines)
            {
                bool sellOgrines = request.Action == KamaExchangeAction.OfferOgrines;
                var bid = market.CreateBid(session.AccountId, session.ServerId,
                    sellOgrines, request.Ogrines, request.Kamas, request.Rate,
                    payerCharacterId: spendingCharacterKamas ? session.CharacterId : 0);
                Program.LogDebug($"[BaK] Native {(sellOgrines ? "Ogrine" : "Kama")} listing #{bid.Id} created.");
            }
            else
            {
                var sales = market.Buy(session.AccountId, session.ServerId,
                    buyOgrines: true, request.Ogrines, request.Kamas, request.Rate,
                    payerCharacterId: session.CharacterId);
                Program.LogDebug($"[BaK] Native Ogrine purchase completed with {sales.Count} fill(s).");
                bought = sales.Sum(s => s.BuyAmount);
            }

            if (spendingCharacterKamas)
            {
                // Read the committed amount rather than subtracting the requested
                // price: matching may execute below its rate limit and an exact
                // retry may return a previously committed receipt without a debit.
                long committed = market.CharacterKamas(session.AccountId, session.ServerId, session.CharacterId);
                if (committed > before)
                    throw new ShopException(409, "kamas_balance_changed");
                try
                {
                    session.State.Kamas = committed;
                    await session.SendAsync(new KamasUpdateEvent(committed));
                }
                catch
                {
                    // A stale local snapshot must never overwrite a committed
                    // transaction on disconnect. Force a fresh session reload.
                    session.Stream?.Dispose();
                    throw new ShopException(503, "trade_committed_reconnect_required");
                }
            }
            result = KamaExchangeResult.Success;
        }
        catch (ShopException ex)
        {
            Program.LogDebug($"[BaK] Native action {request.Action} refused ({ex.Code}).");
        }
        catch (OverflowException)
        {
            Program.LogDebug("[BaK] Native request refused (amount_overflow).");
        }
        if (session.HasTransport) await session.SendAsync(request.Action == KamaExchangeAction.BuyOgrines
            ? new KamaExchangeBuyResultEvent(new(request.Action, result), bought, "")
            : new KamaExchangeResultEvent(request.Action, result));
    }
}
