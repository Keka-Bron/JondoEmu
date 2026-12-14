using Google.Protobuf;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Managers;
using Wire = Jondo.Unity.Protocol.Game.Wire.Messages;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// The native Unity BaK creates listings over its game socket, not HAAPI HTTP.
/// Its 3.6.10.10 'lrm' message is not yet a stable generated GameRequest, so
/// inspect the exact protobuf Any type and decode the known canonical fields.
/// Keep this handler account-bound and under the existing session packet turn.
/// </summary>
internal static class BakNativePacket
{
    internal sealed record Listing(long Kamas, int Action, int Rate, long Ogrines);

    internal static Listing? Read(byte[] payload)
    {
        if (payload is null || payload.Length > 512) return null;
        GameWireEnvelope envelope;
        try { envelope = GameBindings.ReadEnvelope(payload); }
        catch (Exception ex) when (ex is InvalidProtocolBufferException or GameConversionException)
        { return null; }
        if (envelope.Kind != GameMessageKind.Request || envelope.Uid is null || envelope.Alias != "lrm")
            return null;
#if JONDO_MODERN_PROTOCOL
        // 'lrm' was verified on 3.6.10.10 only; the modern profiles do not carry it.
        return null;
#else
        try
        {
            var wire = (Wire.lrm)GameBindings.DecodeRawPayload("lrm", envelope.Content.Value.Span);
            return new(wire.Gcuc, (int)wire.Gcud, wire.Gcue, wire.Gcuf);
        }
        catch (Exception ex) when (ex is InvalidProtocolBufferException or GameConversionException)
        { return null; }
#endif
    }

    /// <summary>False for unrelated packets; true for every recognized native BaK listing request.</summary>
    internal static async Task<bool> TryHandleAsync(GameSession session, byte[] payload)
    {
        var request = Read(payload);
        if (request is null) return false;

        if (!session.IsAuthenticated || !session.IsInWorld || session.AccountId <= 0 ||
            session.CharacterId <= 0 || session.ServerId <= 0 ||
            !session.HasTransport || session.State.Trade is not null ||
            session.State.Commission is not null || session.State.Barter is not null)
        {
            Program.LogDebug("[BaK] Listing refused: no active, eligible game session.");
            return true;
        }

        // Verified live Dofus 3.6.10.10 packets:
        // 3 = create Kama offer, 4 = create Ogrine offer,
        // 6 = buy Ogrines immediately.
        // All four wire fields = [Kamas, action, rate, Ogrines].
        // Other action IDs, including an unverified reverse direct-buy ID,
        // are never guessed or charged.
        if (request.Action is not (3 or 4 or 6))
        {
            Program.LogDebug($"[BaK] Native action {request.Action} is unsupported.");
            return true;
        }

        if (request.Kamas < 1 || request.Kamas > BakExchangeStore.MaximumKamas
            || request.Ogrines < 1 || request.Ogrines > BakExchangeStore.MaximumOgrines
            || request.Rate < 1 || request.Rate > BakExchangeStore.MaximumRate)
        {
            Program.LogDebug("[BaK] Native request rejected: invalid quantities.");
            return true;
        }

        bool spendingCharacterKamas = request.Action is 3 or 6;
        try
        {
            long before = session.State.Kamas;
            if (spendingCharacterKamas)
            {
                // Instant purchases may execute below the user's limit price.
                // Only a fixed Kama listing needs the full declared amount up front.
                if (request.Action == 3 && before < request.Kamas)
                    throw new ShopException(402, "insufficient_kamas");
                // The caller already owns this session's packet turn and SessionContext;
                // DO NOT reenter it via BakExchangeService.TransferAsync.
                // Persist outstanding gameplay awards before the atomic BaK debit.
                DatabaseManager.SaveCurrentCharacter();
            }

            var market = BakExchangeStore.Live;
            if (request.Action is 3 or 4)
            {
                bool sellOgrines = request.Action == 4;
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
        }
        catch (ShopException ex)
        {
            Program.LogDebug($"[BaK] Native action {request.Action} refused ({ex.Code}).");
        }
        catch (OverflowException)
        {
            Program.LogDebug("[BaK] Native request refused (amount_overflow).");
        }
        return true;
    }
}
