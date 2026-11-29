using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using Google.Protobuf;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game.Wire;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Network
{
    public static class GameNodeProxy
    {
        private static TcpListener? _tcpListener;
        private static bool _isRunning;
        // Raw aliases, packet builders, and the initial hello belong to this profile only.
        private static bool UsesLegacyRouting => GameCodec.JondoVersion == "3.6.10.10";

        private static CancellationTokenSource? _cts;

        public static void Start(int port)
        {
            if (_isRunning) return;
            _isRunning = true;
            _cts = new CancellationTokenSource();

            _tcpListener = new TcpListener(ServerBinding.TcpAddress, port);
            _tcpListener.Start();

            Console.WriteLine($"[+] Emulating Game Node on TCP port {port} (Online)");

            _ = Task.Run(async () =>
            {
                while (_isRunning && _tcpListener != null)
                {
                    try
                    {
                        var client = await _tcpListener.AcceptTcpClientAsync(_cts.Token);
                        // NAGLE OFF. A cast goes out as a burst of a dozen small frames written in
                        // five milliseconds -- jto, jwe 300, the sheet, the AP, the blows, jwi --
                        // and with Nagle on, the first left at once and the rest waited for its ACK,
                        // which Windows holds back up to 200 ms: the animation and the damage came
                        // that much after the click, against the bots and the monsters alike.
                        client.NoDelay = true;
                        _ = HandleGameNodeConnection(client);
                    }
                    catch (Exception ex)
                    {
                        if (!_isRunning) break;
                        Console.WriteLine($"[Game Node Accept Error] {ex.Message}");
                    }
                }
            });
        }

        public static void Stop()
        {
            if (!_isRunning) return;
            _isRunning = false;
            _cts?.Cancel();
            _tcpListener?.Stop();
            _tcpListener = null;
        }

        private static async Task HandleGameNodeConnection(TcpClient client)
        {
            using (client)
            {
                try
                {
                    Console.WriteLine($"[+] Client connected to Game Node! ({client.Client.RemoteEndPoint})");
                    var stream = client.GetStream();

                    // The session of THIS connection, bound to the thread before reading anything.
                    //
                    // Without this nothing worked: there are 295 places asking for SessionContext.State and
                    // there was not a single Push in the whole project, so the first one asking for
                    // the state got an exception thrown at it and the connection closed. It is
                    // the "No game session is bound to the current async flow" that came out right after
                    // choosing a character.
                    //
                    // It goes here and wrapping the whole loop because AsyncLocal is inherited
                    // inwards: everything awaited from this point sees the same session without
                    // having to pass it by hand through two hundred signatures.
                    var sesion = new GameSession(stream);
                    // Counted against its address until it presents a ticket, and given a time to
                    // do it: a place in the registry is the server's capacity (ConnectionGuard).
                    sesion.State.ClientIp = ConnectionGuard.AddressOf(client.Client);
                    if (!ConnectionGuard.MayOpenSession(sesion.State.ClientIp))
                    {
                        Console.WriteLine($"[Game Node] Rejected {sesion.State.ClientIp}: too many sessions with no ticket.");
                        return;
                    }
                    if (!SessionRegistry.Register(sesion))
                    {
                        Console.WriteLine($"[Game Node] Rejected connection: the {Jondo.Unity.Launcher.Contract.ClientesEnTotal}-client limit is reached.");
                        return;
                    }
                    ConnectionGuard.CloseUnless(client.Client, ConnectionGuard.Authentication, () => sesion.IsAuthenticated, "no ticket");

                    try
                    {
                        using (SessionContext.Push(sesion))
                        {
                            byte[] payload = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(
                                stream, ConnectionGuard.UnauthenticatedFrame);
                            if (payload == null) return;

                            string payloadStr = Encoding.UTF8.GetString(payload);
                            await HandleGameNodeSessionAsync(sesion, stream, payload, payloadStr);
                        }
                    }
                    finally
                    {
                        // Saving on close, off a fight's arena, out of whatever was left half
                        // done: the same way out as port 5555's (SessionTeardown).
                        await SessionTeardown.LeaveAsync(sesion, "Game Node");
                        Console.WriteLine($"[Game Node] Session {sesion.Id} closed; " +
                                          $"{SessionRegistry.Count} still connected.");
                    }
                }
                catch (Exception e)
                {
                    Console.WriteLine($"[-] Game Node Connection Closed: {e.Message}");
                }
            }
        }

        public static async Task HandleGameNodeSessionAsync(GameSession session, NetworkStream stream,
                                                            byte[] firstPayload, string firstPayloadStr)
        {
            if (!ReferenceEquals(session.Stream, stream))
                throw new InvalidOperationException("The game stream does not belong to this session.");

            byte[] payload = firstPayload;
            string payloadStr = UsesLegacyRouting ? RoutingTextOf(payload, firstPayloadStr) : string.Empty;
            var entryService = new GameEntryService(session, new GameEntryBackend());

            if (payloadStr.Contains(Op.Uri(Op.Lqu)) || payloadStr.Contains(Op.Uri(Op.Hoy)) || payloadStr.Contains(Op.Uri(Op.Hmt)) || payloadStr.Contains("type.ankama.com/knx"))
            {
                byte[] hoyFrame = NetworkEnvelope.ConvertHexStringToByteArray("1D-1A-1B-0A-19-0A-13-74-79-70-65-2E-61-6E-6B-61-6D-61-2E-63-6F-6D-2F-68-6F-79-12-04-08-1E-10-01");
                await Jondo.Protocol.NetworkMessage.WriteRawFrameAsync(stream, hoyFrame);
                Console.WriteLine("[Game Node 3.6.10.10] Sent Game Server Hello (hoy)");
            }

            while (_isRunning)
            {
                // Never trust a context inherited across the lifetime of a connection here.
                // Several connections execute this loop concurrently, and every packet must be
                // rebound from the GameSession that OWNS this exact NetworkStream before any
                // GameState/SessionContext facade is read. This is deliberately repeated for
                // every packet rather than relying on the outer connection scope.
                using var packetSession = SessionContext.Push(session);

                // And the session's turn, for the whole packet. It was taken only for the fight's
                // packets, so what runs beside this loop on the same character -- a gathering that
                // finishes, the jail, the monsters' aggression, the control API -- could change his
                // bag or his sheet while a packet was halfway through it. It is given back before
                // waiting for the next packet, never held across it.
                using var packetTurn = await session.EnterTurnAsync();

                GameServerProxy.LogTraffic("GAME_C->S", payload, payload.Length);

                if (await DispatchPacketAsync(session, payload, entryService, DispatchLegacyAsync) == GameEntryResult.Close)
                    return;

                packetTurn.Dispose();
                // With no account behind it, a frame is small: the 8 MB ceiling is for who plays.
                payload = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(stream,
                    session.IsAuthenticated ? Jondo.Protocol.NetworkMessage.MaxFrameLength : ConnectionGuard.UnauthenticatedFrame);
                if (payload == null) break;
                if (UsesLegacyRouting) payloadStr = RoutingTextOf(payload, Encoding.UTF8.GetString(payload));
            }

            // Only requests without a typed handler (or without a decodable request frame)
            // reach compatibility routing. Called under the owning session's packet turn.
            async Task DispatchLegacyAsync()
            {
                // Legacy feature handlers use these per-packet views; the owning session is
                // the only source of account/authentication state.
                bool isAuthenticated = session.IsAuthenticated;
                long sessionAccountId = session.AccountId;
                if (payloadStr.Contains("type.ankama.com/krt"))
                {
                    // Comes along with kqz and expects no response of its own.
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Luy)))
                {
                    // Accepting or declining the koliseo match just found. It is NOT
                    // signing up: its field 2 is a boolean, not a mode index.
                    await KoliseoHandler.AnswerOfferAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Lsm)))
                {
                    // The same, but with a party already formed.
                    await KoliseoHandler.EnrolPartyAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Lte)))
                {
                    await KoliseoHandler.ReturnAsync(session, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Lsi)))
                {
                    // The Koliseo window's "leave the queue".
                    await KoliseoHandler.LeaveQueueAsync(stream);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lux)))
                {
                    // The client asks for the koliseo modes.
                    await KoliseoHandler.SendModesAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hph)))
                {
                    // Challenging another player.
                    await ChallengeDuelHandler.OfferAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hpu)))
                {
                    // And its answer: with f2 it accepts, without it it declines.
                    await ChallengeDuelHandler.AnswerAsync(stream, payload);
                }
                // ─── 3.6.10.10 world messages. The joi/jos/jpp branches further down belong to
                // an earlier version of the protocol and this client never sends them.
                // The friends window's in-game lists, and adding to and removing from them. kpa used
                // to be the character list request of an earlier protocol; in 3.6 it is «ignore».
                else if (payloadStr == Op.Uri("kny")) await FriendsHandler.SendBlockedAsync(stream);
                else if (payloadStr == Op.Uri("koq")) await FriendsHandler.AddContactAsync(session, payload);
                else if (payloadStr == Op.Uri("kog")) await FriendsHandler.RemoveContactAsync(stream, payload);
                else if (payloadStr == Op.Uri("kok")) await FriendsHandler.BlockAsync(stream, payload);
                else if (payloadStr == Op.Uri("kqd")) await FriendsHandler.UnblockAsync(stream, payload);
                else if (payloadStr == Op.Uri(Op.Kpa)) await FriendsHandler.IgnoreAsync(stream, payload);
                else if (payloadStr == Op.Uri("kpl")) await FriendsHandler.UnignoreAsync(stream, payload);
                // The alliance's nugget pot: its tab opening (mdw) and closing (mdt), and handing it out.
                else if (payloadStr == Op.Uri("mdw")) await RecycleHandler.ShowPotAsync(stream);
                else if (payloadStr == Op.Uri("meb")) await RecycleHandler.DistributeAsync(stream, payload);
                else if (payloadStr == Op.Uri("mdt"))
                {
                    // The nuggets tab closing. Nothing to answer.
                }
                // The map panel's «leave the dungeon» and «leave the haven bag».
                else if (payloadStr == Op.Uri("kjw")) await DungeonHandler.LeaveAsync(stream);
                else if (payloadStr == Op.Uri("jaq")) await MerkasakoHandler.ExitAsync(stream);
                else if (payloadStr == Op.Uri("jlh"))
                {
                    // The guild window closing. Nothing to answer.
                }
                // The shop's gifts: one, or all of them, to a character.
                else if (payloadStr == Op.Uri("jwm")) await GiftHandler.ClaimAsync(stream, payload);
                else if (payloadStr == Op.Uri("jth")) await GiftHandler.ClaimAllAsync(stream, payload);
                // A quest no longer followed.
                else if (payloadStr == Op.Uri("idv")) QuestHandler.Unfollow(payload);
                else if (payloadStr == Op.Uri("iek")) QuestHandler.Reorder(payload);
                // The «Cours du marché» window, an item's price history.
                else if (payloadStr == Op.Uri(Op.Itj)) await MarketplaceHandler.PriceHistoryAsync(stream, payload);
                // The zaap window's «Guardar»: the position saved at that zaap.
                // The guidebook's suggestions: the cards asked for, and a card locked.
                else if (payloadStr == Op.Uri("hmo")) await ActivitySuggestionHandler.SuggestAsync(stream, payload);
                else if (payloadStr == Op.Uri("hmp")) await ActivitySuggestionHandler.LockAsync(stream, payload);
                // A shortcut bar emptied whole.
                else if (payloadStr == Op.Uri("iuz")) await ItemBarHandler.ClearAsync(stream, payload);
                // The party leader's «que me sigan».
                else if (payloadStr == Op.Uri("ikb")) await Handlers.PartyFollowHandler.LeaderSwitchAsync(stream, payload);
                // A party invitation withdrawn, and the party window's lock.
                else if (payloadStr == Op.Uri("inq")) await PartyHandler.CancelInvitationAsync(stream, payload);
                else if (payloadStr == Op.Uri("ila")) await PartyHandler.PledgeLoyaltyAsync(stream, payload);
                // A guild's new name or emblem, with its potion.
                else if (payloadStr == Op.Uri(Op.Jhv)) await GuildHandler.RenameAsync(stream, payload);
                else if (payloadStr == Op.Uri(Op.Jhz)) await GuildHandler.ReEmblemAsync(stream, payload);
                // The alignment tab's PvP switch.
                else if (payloadStr == Op.Uri("hnu")) await AlignmentHandler.PvpAsync(stream, payload);
                // A player's card («Mostrar perfil»).
                else if (payloadStr == Op.Uri("kxh")) await PlayerCardHandler.ShowAsync(stream, payload);
                else if (payloadStr == Op.Uri("lag")) await PlayerCardHandler.TabAsync(stream, payload);
                // The jobs it shows, picked in its general tab.
                else if (payloadStr == Op.Uri("kxs")) await PlayerCardHandler.SetJobsAsync(payload);
                // «Informaciones» on a player's menu: the date and who he is, in the chat.
                else if (payloadStr == Op.Uri("lqw")) await WhoisHandler.AskAsync(stream, payload);
                // A ping on somebody standing on the map.
                else if (payloadStr == Op.Uri(Op.Ijg)) await EntityPingHandler.PingAsync(stream, payload);
                // Its background, picked in the card's own window.
                else if (payloadStr == Op.Uri("kye")) await PlayerCardHandler.SetBackgroundAsync(stream, payload);
                // The cosmetics collection: items into it and back out.
                else if (payloadStr == Op.Uri("lyn")) await CosmeticCollectionHandler.AddAsync(stream, payload);
                else if (payloadStr == Op.Uri("lxh")) await CosmeticCollectionHandler.RemoveAsync(stream, payload, sessionAccountId);
                else if (payloadStr == Op.Uri(Op.Hmj)) await MimicryHandler.CreateAsync(stream, payload);
                // The «Conjuntos» window: the character's builds.
                else if (payloadStr == Op.Uri("ifg")) await PresetHandler.PlayerStateAsync(stream, payload);
                else if (payloadStr == Op.Uri("igp")) await PresetHandler.CreateAsync(stream, payload);
                else if (payloadStr == Op.Uri("ihf")) await PresetHandler.RenameAsync(stream, payload);
                else if (payloadStr == Op.Uri("iid")) await PresetHandler.IconAsync(stream, payload);
                else if (payloadStr == Op.Uri("igy")) await PresetHandler.SpellsAsync(stream, payload);
                else if (payloadStr == Op.Uri("iha")) await PresetHandler.PointsAsync(stream, payload);
                else if (payloadStr == Op.Uri("ify")) await PresetHandler.PlaceItemAsync(stream, payload);
                else if (payloadStr == Op.Uri("ihs")) await PresetHandler.SaveAsync(stream, payload);
                else if (payloadStr == Op.Uri("igo")) await PresetHandler.DiscardAsync(stream, payload);
                else if (payloadStr == Op.Uri("iin")) await PresetHandler.UpdateAsync(stream, payload);
                else if (payloadStr == Op.Uri("iiy")) await PresetHandler.DeleteAsync(stream, payload);
                else if (payloadStr == Op.Uri("iio")) await PresetHandler.EquipAsync(session, payload);
                else if (payloadStr == Op.Uri("ihg")) await PresetHandler.OutfitAsync(stream, payload);
                // The Rename window's new name, after a name change potion.
                else if (payloadStr == Op.Uri("lvw")) await RemodelHandler.RenameAsync(stream, payload, sessionAccountId);
                else if (payloadStr == Op.Uri("hom"))
                {
                    // The spouse's information, asked with the contact lists: nobody here is
                    // married, and the real server answers nothing to a player who is not.
                }
                else if (payloadStr == Op.Uri("kon"))
                {
                    // The window's own setting, sent as it opens. The real server answers nothing.
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kts)))
                {
                    await ExperienceLimitHandler.SetAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Iuk)))
                {
                    await EquipmentHandler.MoveAsync(stream, payload, sessionAccountId);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Ktm)))
                {
                    // Chat. With one player on the server there is nobody else to hand it to, so
                    // it comes straight back to whoever said it — which is also what the real
                    // server does with your own lines, and what makes them appear in the window.
                    byte[]? ktm = ConnectionProtocol.ReadPayload(payload, Op.Ktm);
                    if (ktm != null)
                    {
                        string text = "";
                        int channel = 0;
                        foreach (var f in ProtoMessage.Parse(ktm).Fields)
                        {
                            if (f.FieldNumber == 2 && f.WireType == 2) text = Encoding.UTF8.GetString(f.BytesValue);
                            else if (f.FieldNumber == 3 && f.WireType == 0) channel = (int)f.VarIntValue;
                        }

                        // Administration commands are written through here, on any channel,
                        // and they are NOT published: if the handler recognises them, the line stays on the
                        // server and never goes out through the chat. It holds for all channels
                        // because what decides is not the channel, it is the text.
                        bool consumed = text.Length > 0 &&
                            await CommandHandler.TryHandleAsync(stream, text, channel, sessionAccountId);

                        // A prisoner speaks on the general channel only; private messages come by
                        // ktb and are not stopped. See Managers.Jail.
                        bool gagged = text.Length > 0 && !consumed
                                      && Managers.Sanctions.IsMuted(SessionContext.State.CharacterId);
                        bool muted = gagged || (text.Length > 0 && !consumed
                                     && !Managers.Jail.MaySpeakOn(SessionContext.State.CharacterId, channel));
                        if (muted)
                        {
                            // A moderator's mute (".mute") silences every channel; the prison's only
                            // the ones beyond the general one, each with its own notice.
                            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                                ConnectionProtocol.Push(Op.Lqn, ConnectionProtocol.BuildNotice(
                                    Handlers.CommandTexts.Get(gagged ? "sanction.muted_now" : "jail.channel",
                                        gagged ? new object[] { Managers.Sanctions.MinutesLeft(SessionContext.State.CharacterId) }
                                               : Array.Empty<object>()))));
                        }

                        // Trade and recruitment take a line every two minutes (ChatChannels): one
                        // written sooner stays with whoever wrote it, told how long is left.
                        int wait = text.Length > 0 && !consumed && !muted
                            ? Handlers.ChatChannels.WaitLeft(GameState.CharacterId, channel,
                                  DatabaseManager.GetAccountRole(sessionAccountId), DateTime.UtcNow)
                            : 0;
                        if (wait > 0)
                        {
                            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                                ConnectionProtocol.Push(Op.Lqn, ConnectionProtocol.BuildInfoMessage(
                                    Managers.InfoMessages.Info, Managers.InfoMessages.ChannelRestricted, wait.ToString())));
                        }

                        if (text.Length > 0 && !consumed && !muted && wait == 0)
                        {
                            // A monster group shared goes as its id alone: what it is goes with the
                            // line, for the clients that draw the link (ChatLinks).
                            byte[] linea = ConnectionProtocol.Push(Op.Kti,
                                ConnectionProtocol.BuildChatLine(GameState.CharacterName,
                                    GameState.CharacterId, sessionAccountId, text, channel,
                                    ChatLinks.Of(text, GameState.MapId)));
                            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, linea);

                            // And to the others, by the channel (ChatChannels). The line is the same
                            // for everyone --it carries inside the name and id of whoever speaks--,
                            // so it is handed out as is.
                            int oidos = await Handlers.ChatChannels.SayAsync(SessionContext.Current, channel, linea);
                            Console.WriteLine($"[Chat] channel {channel}: {text}" +
                                              (oidos > 0 ? $"   (heard by {oidos} more)" : ""));
                        }
                    }
                }
                // Parties. One invites by name and accepts by party id, so each one
                // has its message; see Handlers.PartyHandler.
                else if (payloadStr.Contains(Op.Uri(Op.Ime)))
                {
                    await Handlers.PartyHandler.InviteAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Ijx)))
                {
                    await Handlers.PartyHandler.AcceptAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Iki)))
                {
                    await Handlers.PartyHandler.RefuseAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Inh)))
                {
                    await Handlers.PartyHandler.LeaveAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Ili)))
                {
                    await Handlers.PartyHandler.KickAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Imd)))
                {
                    // The invitation's «Detalles».
                    await Handlers.PartyHandler.DetailsAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Ima)))
                {
                    await Handlers.PartyHandler.PromoteAsync(stream, payload);
                }
                // Following the party leader: see Handlers.PartyFollowHandler.
                else if (payloadStr.Contains(Op.Uri(Op.Imh)))
                {
                    await Handlers.PartyFollowHandler.FollowAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Imo)))
                {
                    await Handlers.PartyFollowHandler.UnfollowAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Imr)))
                {
                    await Handlers.PartyFollowHandler.FollowMemberAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Ikx)))
                {
                    await Handlers.PartyFollowHandler.UnfollowMemberAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Ktb)))
                {
                    await Handlers.PrivateMessageHandler.WhisperAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Kus)))
                {
                    await Handlers.ChatStatusHandler.SetAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jjg)))
                {
                    // Creating a guild.
                    await Handlers.GuildHandler.CreateAsync(session, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jho)))
                {
                    // Leaving the guild.
                    await Handlers.GuildHandler.LeaveAsync(stream, payload);
                }
                // The breeding window: see Handlers.BreedingHandler.
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hqx)))
                    await Handlers.BreedingHandler.WindowOpenedAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hue)))
                    await Handlers.BreedingHandler.PaddockTabShownAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hrl)))
                    await Handlers.BreedingHandler.PaddockPickedAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hqq)))
                    Handlers.BreedingHandler.PaddockTabHidden();
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hse)))
                    await Handlers.BreedingHandler.TransferFromBagAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hsn)))
                    await Handlers.BreedingHandler.SendToBagAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Huh)))
                    await Handlers.BreedingHandler.MoveAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hut)))
                    await Handlers.BreedingHandler.RenameAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hun)))
                    await Handlers.BreedingHandler.EnableGaugeAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hqw)))
                    await Handlers.BreedingHandler.DisableGaugeAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hub)))
                    await Handlers.BreedingHandler.FillGaugesAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Htl)))
                    await Handlers.BreedingHandler.SimulateFuelAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hsv)))
                    await Handlers.BreedingHandler.ExtractAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hqv)))
                    await Handlers.BreedingHandler.CloneAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hsa)))
                    await Handlers.BreedingHandler.PreviewMatingAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Htu)))
                    await Handlers.BreedingHandler.BreedAsync(session, payload);
                // The alliance: see Handlers.AllianceHandler.
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mdk)))
                    await Handlers.AllianceHandler.CreateAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mac)))
                    await Handlers.AllianceHandler.JoinAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mcc)))
                    await Handlers.AllianceHandler.ExpelAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mcf)))
                    await Handlers.AllianceHandler.SheetAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mah)))
                    await Handlers.AllianceHandler.ApplicationsAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mai)))
                    await Handlers.AllianceHandler.ApplyAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mae)))
                    await Handlers.AllianceHandler.RewriteApplicationAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mau)))
                    await Handlers.AllianceHandler.DeleteApplicationAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Maf)))
                    await Handlers.AllianceHandler.AnswerApplicationAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mbg)))
                    await Handlers.AllianceHandler.RanksAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mbj)))
                    await Handlers.AllianceHandler.CreateRankAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mbd)))
                    await Handlers.AllianceHandler.EditRankAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mbk)))
                    await Handlers.AllianceHandler.RemoveRankAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mbn)))
                    await Handlers.AllianceHandler.ReorderRanksAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mbl)))
                    await Handlers.AllianceHandler.SetRightsAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mbo)))
                    await Handlers.AllianceHandler.SetMemberRankAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mcs)))
                    await Handlers.AllianceHandler.SetMessageAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mdg)))
                    await Handlers.AllianceHandler.SetBulletinAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mas)))
                    await Handlers.AllianceHandler.RecruitmentCardAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Lzy)))
                    await Handlers.AllianceHandler.SetRecruitmentAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mck)))
                    await Handlers.AllianceHandler.CardAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mcg)))
                    await Handlers.AllianceHandler.RenameAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mcz)))
                    await Handlers.AllianceHandler.ReEmblemAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mcy)))
                    await Handlers.AllianceHandler.ModifyAllAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mbr)))
                    await Handlers.AllianceHandler.InviteAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mbu)))
                    await Handlers.AllianceHandler.AnswerInvitationAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mdj)))
                    Handlers.AllianceHandler.SetConnectionWarnings(true);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mda)))
                    Handlers.AllianceHandler.SetConnectionWarnings(false);
                // The friends window's «Avertir quand mes amis se connectent».
                else if (isAuthenticated && payloadStr == Op.Uri("koe"))
                    Handlers.FriendsHandler.SetConnectionWarnings(payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mes)))
                    await Handlers.AllianceHandler.AvaSwitchAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mba)))
                    await Handlers.AllianceHandler.DirectoryOpenedAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mde)))
                    await Handlers.AllianceHandler.DirectoryAsync(stream, payload);
                // The tax collectors and the alliance's fights: see Handlers.TaxCollectorHandler.
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hkc)))
                    await Handlers.TaxCollectorHandler.AttackAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Kbu)))
                    await Handlers.TaxCollectorHandler.CollectAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hkt)))
                    await Handlers.TaxCollectorHandler.ConsultAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ker)))
                    await Handlers.TaxCollectorHandler.ModifyAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hle)))
                    await Handlers.TaxCollectorHandler.SetSpellAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hjx)))
                    await Handlers.TaxCollectorHandler.RemoveSpellAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hke)))
                    await Handlers.TaxCollectorHandler.MoveSpellAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hjy)))
                    await Handlers.TaxCollectorHandler.PresetsAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hko)))
                    await Handlers.TaxCollectorHandler.SetPresetSpellAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hli)))
                    await Handlers.TaxCollectorHandler.RemovePresetSpellAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hkw)))
                    await Handlers.TaxCollectorHandler.MovePresetSpellAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hkl)))
                {
                    // The personalization tab closed: nothing to answer, each change was saved as made.
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Meq)))
                    await Handlers.AllianceFights.ListenAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mdy)))
                {
                    // The fights tab closed: the list keeps coming to every member all the same.
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mer)))
                    await Handlers.AllianceFights.JoinAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mea)))
                    await Handlers.AllianceFights.LeaveAsync(stream, payload);
                // The prisms: see Handlers.PrismHandler.
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iez)))
                    await Handlers.PrismHandler.AttackAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ifd)))
                    await Handlers.PrismHandler.TeleportListAsync(session);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iey)))
                    await Handlers.PrismHandler.CrystalWindowAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Med)))
                    await Handlers.AllianceFights.SwapAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Kug)))
                    await Handlers.ConquestHandler.FreeSoulAsync(stream);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Mab)))
                {
                    // Listening to the applications: nothing is answered in the capture.
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jlx)))
                {
                    // The applications tab. It goes before the jml on opening the window.
                    await Handlers.GuildHandler.ApplicationsAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jml)))
                {
                    // The guild window's members.
                    await Handlers.GuildHandler.MembersAsync(session, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jlk)))
                {
                    // The guild window opens: the chest's tabs and the header. The window used to
                    // come out black when the client sent jlk and jii and waited: it was waiting
                    // for these, and for the jfp's jff as an answer.
                    await Handlers.GuildHandler.OpenWindowAsync(stream);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jii)))
                {
                    // A tab of the guild window: the real server never answers it (26 of 28
                    // captured, the other two answered by their neighbours). It was answered with
                    // the guild again, jgw first, and every tab printed "acabas de unirte".
                }
                // The guild window's tabs whose contents this server does not keep, answered empty
                // as the captures of a new guild answer them (see Op.Jfv to Op.Hxm).
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jfv)))
                    await Handlers.GuildHandler.EmptyTabAsync(stream, payload, Op.Jfs, 0);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jeu)))
                    await Handlers.GuildHandler.MissionsAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jeq)))
                    await Handlers.GuildHandler.RerollMissionAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jej)))
                    await Handlers.GuildHandler.InterestAsync(stream, payload);
                // A divine dimension's world portal crossed (DimensionPortalHandler).
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hhu)))
                    await Handlers.DimensionPortalHandler.UseAsync(stream, payload);
                // The treasure hunts: flags, digs and give-ups (TreasureHuntHandler).
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hhv)))
                    await Handlers.TreasureHuntHandler.FlagAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hhh)))
                    await Handlers.TreasureHuntHandler.RemoveFlagAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hgj)))
                    await Handlers.TreasureHuntHandler.DigAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hgn)))
                    await Handlers.TreasureHuntHandler.GiveUpAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hhn)))
                    await Handlers.TreasureHuntHandler.LegendaryAskedAsync(stream, payload);
                // The automatic dungeon search (MatchmakingHandler).
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Kjx)))
                    await Handlers.MatchmakingHandler.StateAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Kke)))
                    await Handlers.MatchmakingHandler.SearchAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Kkm)))
                    await Handlers.MatchmakingHandler.StopAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Kkl)))
                    await Handlers.MatchmakingHandler.AcceptAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Kij)))
                    await Handlers.MatchmakingHandler.RefuseAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Kjs)))
                    await Handlers.MatchmakingHandler.SurrenderAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ikn)))
                    await Handlers.MatchmakingHandler.KickNoAsync(stream, payload);
                // The party search's board and announcements (LobbyHandler).
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jmu)))
                    await Handlers.LobbyHandler.BoardAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jop)))
                    await Handlers.LobbyHandler.CloseAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jpr)))
                    await Handlers.LobbyHandler.MineAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jnv)))
                    await Handlers.LobbyHandler.PostAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jov)))
                    await Handlers.LobbyHandler.EditAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jog)))
                    await Handlers.LobbyHandler.DeleteAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Joc)))
                    await Handlers.LobbyHandler.ApplyAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jny)))
                    await Handlers.LobbyHandler.LeaveAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jom)))
                    await Handlers.LobbyHandler.AnswerAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Joh)))
                    await Handlers.LobbyHandler.FreeAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jga)))
                    await Handlers.GuildHandler.WeeklyRewardsAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jfy)))
                    await Handlers.GuildHandler.CollectWeeklyRewardsAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jgr)))
                    await Handlers.GuildHandler.MissionPreferencesAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jet)))
                    await Handlers.GuildHandler.ChooseTierAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jjz)))
                    await Handlers.GuildHallHandler.ChooseHallAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jjw)))
                    await Handlers.GuildHallHandler.ChooseThemeAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jha)))
                    await Handlers.GuildHandler.WarnConnectionsAsync(true);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jhf)))
                    await Handlers.GuildHandler.WarnConnectionsAsync(false);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jhn)))
                    await Handlers.GuildHandler.JoinDirectlyAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jhp)))
                    await Handlers.GuildHandler.ShowGuildAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jey)))
                    await Handlers.GuildHandler.SaveTierAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jgg)))
                    await Handlers.GuildHandler.SaveMissionPreferencesAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jfw)))
                    await Handlers.GuildHandler.EmptyTabAsync(stream, payload, Op.Jfr, 0);
                // The Raids tab and the raids' own requests (see GuildRaidHandler).
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hzc)))
                    await Handlers.GuildRaidHandler.ShowAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Idm)))
                    await Handlers.GuildRaidHandler.PurchaseAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hzi)))
                    await Handlers.GuildRaidHandler.JoinAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hym)))
                    await Handlers.GuildRaidHandler.LeaveAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hxu)))
                    await Handlers.GuildRaidHandler.UpdateCaptainAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hzk)))
                    await Handlers.GuildRaidHandler.UpdateDescriptionAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hyb)))
                    await Handlers.GuildRaidHandler.RemoveParticipantAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ida)))
                    await Handlers.GuildRaidHandler.UnblockAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hyt)))
                    await Handlers.GuildRaidHandler.MoveGroupAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ibr)))
                    await Handlers.GuildRaidHandler.StartAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hzd)))
                    await Handlers.GuildRaidHandler.AnswerAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iaz)))
                    await Handlers.GuildRaidHandler.ShowRunningAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hvw)))
                    await Handlers.GuildRaidHandler.StopListeningAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Icm)))
                    await Handlers.GuildRaidHandler.FinishAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ibz)))
                    await Handlers.GuildRaidHandler.RestartAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ibf)))
                    await Handlers.GuildRaidHandler.RunningLeaveAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iaj)))
                    await Handlers.GuildRaidHandler.RunningCaptainAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hvx)))
                    await Handlers.GuildRaidHandler.PlayerRaidsAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Icn)))
                    await Handlers.GuildRaidHandler.StopListeningPlayerAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ibw)))
                    await Handlers.GuildRaidHandler.ClaimRewardsAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hzq)))
                    await Handlers.GuildRaidHandler.LadderAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ibl)))
                    await Handlers.GuildRaidHandler.StopLadderAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ipz)))
                    await Handlers.LadderHandler.ExperienceListAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iqa)))
                    await Handlers.LadderHandler.ExperienceOwnAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iqd)))
                    await Handlers.LadderHandler.ExperienceSearchAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Irg)))
                    await Handlers.LadderHandler.AchievementListAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Irj)))
                    await Handlers.LadderHandler.AchievementOwnAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Irb)))
                    await Handlers.LadderHandler.AchievementSearchAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iqy)))
                    await Handlers.LadderHandler.KoliseoListAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iqu)))
                    await Handlers.LadderHandler.KoliseoOwnAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iqz)))
                    await Handlers.LadderHandler.KoliseoSearchAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iqq)))
                    await Handlers.LadderHandler.DreamListAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iql)))
                    await Handlers.LadderHandler.DreamOwnAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iqk)))
                    await Handlers.LadderHandler.DreamSearchAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hfz)))
                    await Handlers.LadderHandler.WorldEventsAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hfv)))
                    await Handlers.LadderHandler.WorldEventInstancesAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hwg)))
                    await Handlers.GuildRaidHandler.InviteAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iag)))
                    await Handlers.GuildRaidHandler.InvitationAnswerAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jiy)))
                {
                    // The directory sheet or the contributions left, depending on the tab.
                    await Handlers.GuildHandler.TabAsync(session, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jfp)))
                {
                    await Handlers.GuildHandler.WeekAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jcs)))
                {
                    await Handlers.GuildHandler.RanksAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jct)))
                {
                    await Handlers.GuildHandler.EditRankAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jck)))
                {
                    await Handlers.GuildHandler.SetRightsAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jcv)))
                {
                    await Handlers.GuildHandler.CreateRankAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jcn)))
                {
                    await Handlers.GuildHandler.DeleteRankAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jcu)))
                {
                    await Handlers.GuildHandler.UpdateRanksAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jjd)))
                {
                    await Handlers.GuildHandler.SetMessageOfTheDayAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jik)))
                {
                    await Handlers.GuildHandler.SetBulletinAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jjj)))
                {
                    await Handlers.GuildHandler.NoteAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jim)))
                {
                    await Handlers.GuildHandler.LogAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jcc)))
                {
                    await Handlers.GuildHandler.SetProfileAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jjm)))
                {
                    await Handlers.GuildHandler.SearchAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jlt)))
                {
                    // Accepting or refusing an application.
                    await Handlers.GuildHandler.AnswerApplicationAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jjn)))
                {
                    // Inviting somebody to the guild.
                    await Handlers.GuildHandler.InviteFromClientAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jgv)))
                {
                    // A member's rank, from the members window.
                    await Handlers.GuildHandler.AssignRankAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jlv)))
                {
                    // Withdrawing one's own application.
                    await Handlers.GuildHandler.WithdrawApplicationAsync(stream);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jlw)))
                {
                    // Applying to a guild from the directory.
                    await Handlers.GuildHandler.ApplyFromClientAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jmo)))
                {
                    // Rewriting one's own application.
                    await Handlers.GuildHandler.RewriteApplicationAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jlu)))
                {
                    // One's own pending application, on opening the directory.
                    await Handlers.GuildHandler.OwnApplicationAsync(stream);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jiz)))
                {
                    // Answering a guild invitation.
                    await Handlers.GuildHandler.AnswerInvitationAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jki)))
                {
                    // Opening the guild shop.
                    await Handlers.GuildHandler.OpenShopAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jkw)))
                {
                    // Buying an oracle.
                    await Handlers.GuildHandler.BuyOracleAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jky)))
                {
                    // Activarlo.
                    await Handlers.GuildHandler.ActivateOracleAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jlb)))
                {
                    // Contributing to the guild.
                    await Handlers.GuildHandler.ContributeAsync(session, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iyc)))
                {
                    // The menu's Infinite Dreams button, and the T key: to the Astral Plane.
                    await DreamHandler.ToAstralPlaneAsync(session);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ixf)))
                {
                    // Starting a dream, or discarding the one there was.
                    await DreamHandler.StartOrDiscardAsync(session, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iym)))
                {
                    // Buying at the fountain (inferred).
                    await DreamHandler.BuyAsync(session, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ixq)))
                {
                    // The loot table of the dream's room.
                    await DreamHandler.DropTableAsync(session, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Izh)))
                {
                    // The astral storm.
                    await DreamHandler.AstralStormAsync(session);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iyx)))
                {
                    // Leaving the dream.
                    await DreamHandler.LeaveAsync(session, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Iwt)))
                    await DreamHandler.InviteGroupAsync(session);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ixk)))
                    await DreamHandler.AnswerInvitationAsync(session, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Ixn)))
                    await DreamHandler.ChooseRoomAsync(session, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jab)))
                {
                    // «Ir» from a list of houses: one's own, or the guild's.
                    await HouseHandler.GoToHouseAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Jai)))
                {
                    // The guild house window asking a house's guild rights.
                    await HouseHandler.GuildRightsAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Jao)))
                {
                    // A house shared with the guild, or not any more.
                    await HouseHandler.ShareWithGuildAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Jaj)))
                {
                    // The estate agency's search.
                    await EstateAgencyHandler.SearchAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Jam)))
                {
                    // Another page of it.
                    await EstateAgencyHandler.PageAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri("kgy")))
                {
                    // An item sent to another tab of the guild chest.
                    await GuildChestHandler.TransferAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jau)))
                    await MerkasakoHandler.ShareAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jbb)))
                    await MerkasakoHandler.InviteAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jas)))
                    await MerkasakoHandler.AnswerInvitationAsync(stream, payload);
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Jay)))
                    await MerkasakoHandler.KickAsync(stream, payload);
                else if (payloadStr.Contains(Op.Uri(Op.Jbn)))
                {
                    // The haven bag button, and the H key.
                    entryService.OnMapChange();
                    await MerkasakoHandler.EnterFromOutsideAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Jbl)))
                {
                    // Going to another room of the haven bag.
                    entryService.OnMapChange();
                    await MerkasakoHandler.ChangeRoomAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Jbt)))
                {
                    // The room's theme changed.
                    entryService.OnMapChange();
                    await MerkasakoHandler.ChangeThemeAsync(stream, payload);
                }
                else if (payloadStr.Contains("type.ankama.com/jbv"))
                {
                    // Opening the management menu, to place furniture.
                    await MerkasakoHandler.OpenEditorAsync(stream);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Jbg)))
                {
                    // A piece of the room, stored as it comes with the rest of its upload.
                    MerkasakoHandler.CollectFurniture(payload);
                }
                else if (payloadStr.Contains("type.ankama.com/jbk"))
                {
                    // Accepting the room: its upload starts, the pieces follow.
                    MerkasakoHandler.UploadStarts();
                }
                else if (payloadStr.Contains("type.ankama.com/jav")
                         || payloadStr.Contains("type.ankama.com/jaw"))
                {
                    // Closing the management menu.
                    await MerkasakoHandler.CloseEditorAsync(stream);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kcr)))
                {
                    // Moving an item between the bag and the chest. The same kcr lays a stack on a
                    // commission's offer, on a workshop's bench, or on a magus table.
                    // And in a marketplace open to sell, it takes a lot back off sale.
                    // And a house chest, a bin or the guild chest.
                    // And a tax collector's equipment open to be modified.
                    if (!await MoveBeforeMarketplaceAsync(session, payload) && session.State.Marketplace?.Selling != true)
                        await ChestHandler.MoveAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kew)))
                {
                    // A recipe picked in the workshop's list.
                    await WorkshopHandler.SelectRecipeAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kdx)))
                {
                    // How many times to craft it.
                    await WorkshopHandler.CountAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kep)))
                {
                    // Ready: a commission's customer, or in a workshop the craft button.
                    if (!await CommissionHandler.ReadyAsync(stream, payload)
                        && !await TradeHandler.ReadyAsync(stream, payload)
                        && !await NpcBarterHandler.ReadyAsync(stream, payload))
                        await WorkshopHandler.CraftAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kcj)))
                {
                    // A rune on the magus table.
                    await WorkshopHandler.RuneAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kbj)))
                {
                    // Break what is on the grinder.
                    await WorkshopHandler.BreakAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kbl)))
                {
                    // An invitation to a commission, from the magus or from the customer.
                    await CommissionHandler.InviteAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kgi)))
                {
                    // Accepting it, or a trade.
                    if (!await CommissionHandler.AcceptAsync(stream)) await TradeHandler.AcceptAsync();
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kgd)))
                {
                    // The magus moves one of the customer's stacks onto the table or back.
                    await CommissionHandler.MoveAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Irl)))
                {
                    // A job's settings as an artisan.
                    await ArtisanHandler.SettingsAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kef)))
                {
                    // In or out of the public artisans' list.
                    await ArtisanHandler.ToggleListingAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Isr)))
                {
                    // One job's artisans.
                    await ArtisanHandler.ListAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kee)))
                {
                    // Kamas in an exchange: a commission's payment, the bank's, or a trade's.
                    if (!await CommissionHandler.PaymentAsync(stream, payload)
                        && !await BankHandler.KamasAsync(stream, payload)
                        && !await HouseHandler.KamasAsync(stream))
                        await TradeHandler.KamasAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Keu)))
                {
                    // Asking another player to trade.
                    await TradeHandler.RequestAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Itr)))
                {
                    // The client asks for its inventory again. Silenced until now; the real
                    // server answers ivx and hlm the twelve times it is captured.
                    await WorkshopHandler.InventoryAsync(SessionContext.Current);
                }
                else if (payloadStr.Contains("type.ankama.com/lyk"))
                {
                    // Opening the appearance window.
                    await AppearanceHandler.OpenAsync(stream, sessionAccountId);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lyy)))
                {
                    // Putting on an outfit; the worn one's is the window's state.
                    await AppearanceHandler.EquipAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lwk)))
                {
                    // A new outfit from the drafted one.
                    await AppearanceHandler.CreateOutfitAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lzd)))
                {
                    // A copy of an outfit.
                    await AppearanceHandler.DuplicateOutfitAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lxt)))
                {
                    // An outfit's name, icon or favourite mark.
                    await AppearanceHandler.UpdateOutfitAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lyr)))
                {
                    // Throwing an outfit away.
                    await AppearanceHandler.DeleteOutfitAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lys)))
                {
                    // Putting on a garment; the server resolves the slot.
                    await AppearanceHandler.WearAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lyf)))
                {
                    // Putting on or taking off at a specific slot.
                    await AppearanceHandler.AssignAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lxg)))
                {
                    // Showing or hiding a garment.
                    await AppearanceHandler.ToggleAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lxw)))
                {
                    // The aura.
                    await AppearanceHandler.AuraAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lyl)))
                {
                    // The colours tab.
                    await AppearanceHandler.ColorsAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lwu)))
                {
                    // An idle animation from the idles tab.
                    await AppearanceHandler.IdleAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lyo)))
                {
                    // A body from the bodies tab.
                    await AppearanceHandler.BodyAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lwl)))
                {
                    // A face from the faces tab.
                    await AppearanceHandler.FaceAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lww)))
                {
                    // The cosmetics window's draft switch.
                    await AppearanceHandler.DraftAsync(stream);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lze)))
                {
                    // Choosing a title in the appearance window. It only touches the draft.
                    await WardrobeHandler.ChooseTitleAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lwm)))
                {
                    // Choosing an ornament.
                    await WardrobeHandler.ChooseOrnamentAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Lxs)))
                {
                    // That window's Save button.
                    await WardrobeHandler.SaveAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Iuw)))
                {
                    // Destroying an inventory item.
                    await DestroyItemHandler.DestroyAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Itm)))
                {
                    // An item used on another character: the scissors of «Los mechones de la gloria».
                    await ItemOnCharacterHandler.UseAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Iuu)))
                {
                    // Using an item: a box, an alliance's potion or prism, a travel item.
                    await ItemUseHandler.UseAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Ivs)))
                {
                    // «Utiliser plusieurs»: the same item used several times.
                    await ItemUseHandler.UseSeveralAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Itw)))
                {
                    // A pet fed from the «Alimentar» window.
                    await PetFeedHandler.FeedAsync(stream, payload);
                }
                else if (payloadStr.Contains("type.ankama.com/kla"))
                {
                    // The dialogue's close button. It goes empty and expects an answer: khd if what
                    // is open is the chest or an NPC's shop, kld if it is the zaap list.
                    //
                    // The client sends the kla TWICE in a row on closing a shop, with less than
                    // a millisecond in between, and the real server answers a single khd. Since the
                    // first already leaves the shop closed, the second falls into the zaap and goes off with a
                    // kld the client ignores, the same as today.
                    //
                    // And THE CONVERSATION, which was missing here. There was a second branch for the kla further
                    // down, with NpcHandler.CloseAsync, and it was never reached: this one catches it
                    // first and it went off through the zaap, which sends the kld with reason 10. The one for closing
                    // a conversation is 1 —98 of the captured kld carry it— and with 10 the
                    // client leaves the window up. That is why the cross never closed.
                    //
                    // It goes BEFORE the zaap because the zaap is the default case and has no guard
                    // of its own: with the conversation open, any order that puts the zaap first
                    // takes the X that belonged to the dialogue.
                    if (await TaxCollectorHandler.CloseExchangeAsync(stream)) { }
                    else if (await PrismHandler.CloseCrystalWindowAsync(stream)) { }
                    else if (await CommissionHandler.CloseAsync()) { }
                    else if (await TradeHandler.CloseAsync()) { }
                    else if (await NpcBarterHandler.CloseAsync(stream)) { }
                    else if (session.State.Marketplace != null) await MarketplaceHandler.CloseAsync(session);
                    else if (WorkshopHandler.IsOpen) await WorkshopHandler.CloseAsync(SessionContext.Current);
                    else if (BankHandler.IsOpenFor(session)) await BankHandler.CloseAsync(session);
                    else if (await HouseHandler.CloseDialogAsync(session)) { }
                    else if (await EstateAgencyHandler.CloseAsync(stream)) { }
                    else if (StorageHandler.CurrentFor(session) != null) await StorageHandler.CloseAsync(session);
                    else if (session.State.IsChestOpen) await ChestHandler.CloseAsync(session);
                    else if (NpcHandler.IsShopOpen) await NpcHandler.CloseShopAsync(stream);
                    else if (NpcHandler.IsDialogueOpen) await NpcHandler.CloseAsync(session);
                    else if (await TaxCollectorHandler.CloseTalkAsync(stream)) { }
                    // A document -- a book, a notice -- closes with the empty kld of the book
                    // capture. Last but the zaap: a book left open must not take another window's X.
                    else if (await ReadingItemHandler.CloseAsync(session)) { }
                    else await ZaapTravelHandler.CloseAsync(session);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri(Op.Hmt)))
                {
                    // Swapping a spell for its variant. Before, it fell into the list of messages that
                    // are silently ignored, which is why choosing a variant did nothing.
                    await SpellHandler.HandleVariantAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Itz)))
                {
                    // Setting a slot of the shortcut bar. The server answers with the very same
                    // entry it was given, and it also records where it ended up: otherwise, the bar is
                    // rebuilt the same every session and whatever the player places is lost on leaving.
                    //
                    //   itz: f2 { f2: slot, f6 { f2: spell } }, f3: which bar
                    // Without f6 the slot is being emptied — answer with ivr, not an emptied ivk.
                    byte[]? itz = ConnectionProtocol.ReadPayload(payload, Op.Itz);
                    // The item bar's: an item, an emote or a build, kept as it came (ItemShortcuts).
                    if (itz != null && (ProtoMessage.Parse(itz).Fields
                            .FirstOrDefault(f => f.FieldNumber == 3 && f.WireType == 0)?.VarIntValue ?? 0) == Managers.ItemShortcuts.Bar)
                    {
                        await ItemBarHandler.SetAsync(stream, itz);
                    }
                    else if (itz != null)
                    {
                        int clearedSlot = RememberShortcut(itz);
                        if (clearedSlot >= 0)
                            await WriteShortcutRemovedAsync(stream, clearedSlot);
                        else
                            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                                ConnectionProtocol.Push(Op.Ivk, itz));
                    }
                }
                else if (payloadStr.Contains(Op.Uri(Op.Iul)))
                {
                    // Right-click → remove from the bar.
                    //
                    //   iul: f1: which bar, f2: slot
                    //   answer: ivr { f1: bar, f2: slot } — not an emptied ivk
                    await ClearShortcutAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Iuv)))
                {
                    // Drag one slot onto another.
                    //
                    //   iuv: f1: first slot, f2: second slot, f3: which bar
                    //   answer: ivk per filled slot, ivr per emptied one (ghost icon otherwise)
                    await SwapShortcutsAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kea)))
                {
                    // Buying something from the NPC with the shop open.
                    await NpcHandler.BuyAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kem)))
                {
                    // Selling to the NPC with the shop open: «Vendre» and «Tout vendre».
                    await NpcHandler.SellAsync(stream, payload);
                }
                else if (isAuthenticated && payloadStr.Contains(Op.Uri("mfb")))
                {
                    // A line typed in the client's own staff console.
                    await StaffConsoleHandler.HandleAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Idw)))
                {
                    // The client considers an objective met. It is the one who knows: the free-text
                    // ones ask for pressing something in the interface and nothing of that is seen here.
                    await QuestHandler.ObjectiveAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Iec)))
                {
                    // He asks about one of his quests, right after taking it.
                    await QuestHandler.DetailAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Mga)))
                {
                    // He has pressed the button to claim an achievement. -1 is «all the ones you owe me».
                    await AchievementHandler.ClaimAsync(session, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Mfe)))
                {
                    // The achievement window opening: the ones closest to being earned.
                    await AchievementHandler.OpenedAsync(stream);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Mfp)))
                {
                    await AchievementHandler.SecondRequestAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Mff)))
                {
                    // A category of the achievement window.
                    await AchievementHandler.CategoryAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Mfm)))
                {
                    await AchievementHandler.DetailsAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Khl)))
                {
                    // An emote from the emote bar, sitting included.
                    await EmoteHandler.PlayAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Hov)))
                {
                    await EmoteHandler.SmileyAsync(stream, payload);
                }
                else if (payloadStr.Contains(Op.Uri(Op.Hor)))
                {
                    await EmoteHandler.MoodAsync(stream, payload);
                }
                else if (payloadStr.Contains("type.ankama.com/kqn"))
                {
                    await ChatHandler.HandleChatMessage(stream, payload, sessionAccountId);
                }
                else if (payloadStr.Contains("type.ankama.com/itn"))
                {
                    byte[] rawItt = NetworkEnvelope.ConvertHexStringToByteArray("22-22-08-FF-FF-FF-FF-FF-FF-FF-FF-FF-01-12-15-0A-13-74-79-70-65-2E-61-6E-6B-61-6D-61-2E-63-6F-6D-2F-69-74-77");
                    await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, rawItt);
                }
                else if (payloadStr.Contains("type.ankama.com/jte"))
                {
                    byte[] rawJtf = NetworkEnvelope.ConvertHexStringToByteArray("0A-1B-12-19-0A-13-74-79-70-65-2E-61-6E-6B-61-6D-61-2E-63-6F-6D-2F-6A-74-6F-12-02-10-01");
                    await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, rawJtf);
                    Console.WriteLine("[Game Node] Sent jtf response");
                }
                else if (payloadStr.Contains(Op.Uri(Op.Kod)))
                {
                    Console.WriteLine("[Game Node] Received Heartbeat/Ping Request (kod) [3.6]");
                    byte[] rawKns = NetworkEnvelope.ConvertHexStringToByteArray("1A-1B-0A-19-0A-13-74-79-70-65-2E-61-6E-6B-61-6D-61-2E-63-6F-6D-2F-6B-6E-73-12-02-08-01");
                    await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream, rawKns);
                    Console.WriteLine("[Game Node] Sent Heartbeat/Pong Response (kns)");
                }
                else
                {
                    // Known client notifications that need no answer (UI logs, almanax requests,
                    // heartbeats, recipes), kept off the console.
                    if (Silenced.Contains(payloadStr))
                    {
                        // Silenced, but not lost. The Silenced list is opcodes written by hand a
                        // while ago so that the console would not flood, and there is no measurement
                        // behind none of them needing an answer: what there is is that one day they
                        // were a nuisance -- the jgv was among them, and it is a guild rank being
                        // given. Recording them apart allows looking at them again without filling
                        // the screen again.
                        UnknownPackets.RecordFrame(payload, UnknownPackets.Kind.Silenced);
                    }
                    else
                    {
                        UnknownPackets.RecordFrame(payload, UnknownPackets.Kind.Unhandled);

                        Console.ForegroundColor = ConsoleColor.Cyan;
                        Console.WriteLine($"\n======================================================================");
                        Console.WriteLine($"[Game Node] 🔍 UNHANDLED CLIENT PACKET DETECTED: {payloadStr.Replace("\n", " ").Replace("\r", "")}");
                        Console.WriteLine($"======================================================================");
                        try
                        {
                            var parsedMsg = ProtoMessage.Parse(payload);
                            Console.WriteLine(parsedMsg.DumpFieldsToString("  "));
                            ReportSpellIds(payload);
                        }
                        catch
                        {
                            string hex = BitConverter.ToString(payload).Replace("-", " ");
                            if (hex.Length > 120) hex = hex.Substring(0, 120) + "...";
                            Console.WriteLine($"  Raw Hex[{payload.Length} B]: {hex}");
                        }
                        Console.WriteLine($"======================================================================\n");
                        Console.ResetColor();
                    }
                }
            }
        }

        internal static async Task<GameEntryResult> DispatchPacketAsync(GameSession session, byte[] payload,
            GameEntryService entryService, Func<Task> dispatchLegacy)
        {
            var frame = DecodeRequest(session, payload);
            // The default shared move belongs to these other exchange windows before a seller can withdraw.
            if (UsesLegacyRouting && frame?.Content is Game.ExchangeObjectMoveRequest move && session.State.Marketplace?.Selling == true)
            {
                if (GameEntryDispatch.IsAllowed(session, move) && !await MoveBeforeMarketplaceAsync(session, payload))
                    await MarketplaceHandler.WithdrawAsync(session, move);
                return GameEntryResult.Handled;
            }
            // Only the default server historically accepts per-stack counts in this request.
            // Its reviewed mapping binds the UIDs but not the optional counts (kdd field 2).
            if (UsesLegacyRouting && frame?.Content is Game.ExchangeObjectTransferListFromInventoryRequest selected)
            {
                if (GameEntryDispatch.IsAllowed(session, selected))
                {
                    var body = GameBindings.ReadEnvelope(payload).Content.Value;
                    await BulkTransferAsync(session, selected, BankHandler.PackedOrSingle(ProtoMessage.Parse(body.ToByteArray()).Fields, 2));
                }
                return GameEntryResult.Handled;
            }
            var result = await DispatchTypedAsync(session, frame, entryService);
            if (result != GameEntryResult.Unhandled) return result;
            if (!UsesLegacyRouting)
            {
                if (frame?.Content is Game.GameRequest request)
                    Program.LogDebug($"[Game Node][ERROR] Unhandled typed request: {request.GetType().Name} (UID: {frame.Uid})");
                return result;
            }
            await dispatchLegacy();
            return GameEntryResult.Handled;
        }

        private static async Task<bool> MoveBeforeMarketplaceAsync(GameSession session, byte[] payload)
        {
            using var actor = SessionContext.Push(session); // The remaining shared-move handlers use the ambient actor.
            var stream = session.Stream!;
            return await TaxCollectorHandler.MoveItemAsync(stream, payload) || await PrismHandler.MoveCrystalAsync(stream, payload)
                || await CommissionHandler.OfferAsync(stream, payload) || await TradeHandler.MoveAsync(stream, payload)
                || await NpcBarterHandler.MoveAsync(stream, payload) || await WorkshopHandler.MoveAsync(stream, payload)
                || await BankHandler.MoveAsync(stream, payload) || await StorageHandler.MoveAsync(session, payload);
        }

        private static async Task BulkTransferAsync(GameSession session, Game.GameRequest request, IReadOnlyList<long> quantities)
        {
            if (!await TradeHandler.TransferAsync(session, request, quantities)
                && !await StorageHandler.TransferAsync(session, request, quantities))
                await BankHandler.TransferAsync(session, request, quantities);
        }

        /// <summary>Best-effort semantic decoding; only the August profile has a raw fallback.</summary>
        internal static Game.GameFrame? DecodeRequest(GameSession session, byte[] payload)
        {
            try
            {
                var frame = session.Decode(payload);
                if (frame.Content is not Game.GameRequest || frame.Uid is null) return null;
                return frame;
            }
            catch (Game.GameConversionException) when (
                NetworkEnvelope.GetMessageTypeUrl(payload) is { } typeUrl
                && typeUrl.StartsWith(ConnectionProtocol.UriPrefix, StringComparison.Ordinal)
                && GameBindings.StableName(typeUrl[ConnectionProtocol.UriPrefix.Length..]) is null)
            {
                // Missing semantic mappings are expected during migration; raw routing owns diagnostics.
                return null;
            }
            catch (Exception ex) when (ex is InvalidProtocolBufferException or Game.GameConversionException)
            {
                Program.LogDebug($"[Game Node] Typed request decode unavailable: {ex.Message}");
                return null;
            }
        }

        /// <summary>Routes already-decoded requests. Recognized handlers own refusals and no-ops too.</summary>
        internal static async Task<GameEntryResult> DispatchTypedAsync(GameSession session, Game.GameFrame? frame,
            GameEntryService entryService, CharacteristicsHandler? characteristics = null)
        {
            if (frame?.Content is not Game.GameRequest || frame.Uid is null) return GameEntryResult.Unhandled;
            switch (frame.Content)
            {
                case Game.IdentificationRequest or Game.CharacterListRequest or Game.CharacterSelectionRequest
                    or Game.CharacterFirstSelectionRequest or Game.CharacterForceSelectionReadyRequest
                    or Game.SequenceNumberRequest or Game.ContextCreationRequest or Game.ContextReadyRequest
                    or Game.MapInformationRequest or Game.FightPingsRequest or Game.PingRequest
                    or Game.ChatChannelSubscriptionRequest or Game.ReloginRequest:
                    return await entryService.HandleAsync(frame);
                case Game.CharacterCreationRequest create:
                    if (session.IsAuthenticated) await CharacterCreationHandler.CreateAsync(session, create);
                    break;
                case Game.NpcGenericActionRequest action:
                    if (GameEntryDispatch.IsAllowed(session, action)) await NpcHandler.InteractAsync(session, action);
                    break;
                case Game.InteractiveUseRequest use:
                    if (GameEntryDispatch.IsAllowed(session, use))
                    {
                        long source = session.MapId;
                        await InteractiveActionHandler.UseAsync(session, use);
                        if (session.MapId != source) entryService.OnMapChange();
                    }
                    break;
                case Game.TeleportRequest travel:
                    if (GameEntryDispatch.IsAllowed(session, travel))
                        await ZaapTravelHandler.TravelAsync(session, travel, entryService.OnMapChange);
                    break;
                case Game.HouseInformationRequest info:
                    if (GameEntryDispatch.IsAllowed(session, info)) await HouseHandler.InfoAsync(session, info, frame.Uid.Value);
                    break;
                case Game.HouseBuyRequest buy:
                    if (GameEntryDispatch.IsAllowed(session, buy)) await HouseHandler.ConfirmPurchaseAsync(session, buy.ProposedPrice);
                    break;
                case Game.HouseKickRequest kick:
                    if (GameEntryDispatch.IsAllowed(session, kick))
                        await HouseHandler.KickAsync(session, kick.PlayerId);
                    break;
                case Game.HouseSellRequest sell:
                    if (GameEntryDispatch.IsAllowed(session, sell)) await HouseHandler.SetSaleAsync(session, sell.Amount, sell.ForSale, sell.InstanceId);
                    break;
                case Game.LockableChangeCodeRequest change:
                    if (GameEntryDispatch.IsAllowed(session, change))
                        await HouseHandler.ChangeCodeAsync(session, change.Code);
                    break;
                case Game.LockableUseCodeRequest code:
                    if (GameEntryDispatch.IsAllowed(session, code))
                    {
                        long source = session.MapId;
                        await HouseHandler.UseCodeAsync(session, code.Code);
                        if (session.MapId != source) entryService.OnMapChange();
                    }
                    break;
                case Game.GuildChestTabSelectRequest tab:
                    if (GameEntryDispatch.IsAllowed(session, tab))
                        await GuildChestHandler.SelectTabAsync(session, tab.TabNumber);
                    break;
                case Game.GameRequest transfer and (Game.ExchangeObjectTransferAllFromInventoryRequest or Game.ExchangeObjectTransferAllToInventoryRequest
                    or Game.ExchangeObjectTransferExistingFromInventoryRequest or Game.ExchangeObjectTransferExistingToInventoryRequest
                    or Game.ExchangeObjectTransferListFromInventoryRequest or Game.ExchangeObjectTransferListToInventoryRequest):
                    if (GameEntryDispatch.IsAllowed(session, transfer)) await BulkTransferAsync(session, transfer, []);
                    break;
                // Keep the default multi-exchange precedence chain for shared move and close requests.
                case Game.ExchangeObjectMoveRequest move when !UsesLegacyRouting && (session.State.Storage != null || session.State.IsChestOpen || session.State.Marketplace?.Selling == true):
                    if (GameEntryDispatch.IsAllowed(session, move))
                    {
                        if (await StorageHandler.MoveInWindowAsync(session, move.Quantity, move.ObjectUid)) break;
                        if (session.State.Marketplace?.Selling == true) await MarketplaceHandler.WithdrawAsync(session, move);
                        else if (session.State.IsChestOpen)
                            await StorageHandler.MoveAsync(session, Managers.StorageStacks.HavenBag(session.CharacterId), move.Quantity, move.ObjectUid, true);
                    }
                    break;
                case Game.ExchangeObjectMovePricedRequest list:
                    if (GameEntryDispatch.IsAllowed(session, list)) await MarketplaceHandler.SellAsync(session, list);
                    break;
                case Game.ExchangeObjectModifyPricedRequest reprice:
                    if (GameEntryDispatch.IsAllowed(session, reprice)) await MarketplaceHandler.ChangePriceAsync(session, reprice);
                    break;
                case Game.ExchangeBidHouseBuyRequest purchase:
                    if (GameEntryDispatch.IsAllowed(session, purchase)) await MarketplaceHandler.BuyAsync(session, purchase);
                    break;
                case Game.ExchangeBidHouseTypeRequest type:
                    if (GameEntryDispatch.IsAllowed(session, type)) await MarketplaceHandler.TypeAsync(session, type);
                    break;
                case Game.ExchangeBidHouseSearchRequest search:
                    if (GameEntryDispatch.IsAllowed(session, search)) await MarketplaceHandler.ItemAsync(session, search);
                    break;
                case Game.ExchangeBidHousePriceRequest quote:
                    if (GameEntryDispatch.IsAllowed(session, quote)) await MarketplaceHandler.PriceAsync(session, quote);
                    break;
                case Game.SalesHistoryRequest history:
                    if (GameEntryDispatch.IsAllowed(session, history)) await MarketplaceHandler.SalesHistoryAsync(session);
                    break;
                case Game.ZaapRespawnSaveRequest save:
                    if (GameEntryDispatch.IsAllowed(session, save)) await ZaapTravelHandler.SaveAsync(session);
                    break;
#if !JONDO_PROTOCOL_3_8_1_2
                case Game.ZaapPriceRequest price:
                    if (GameEntryDispatch.IsAllowed(session, price)) await ZaapTravelHandler.TellCostAsync(session, price.MapId);
                    break;
#endif
                case Game.DialogLeaveRequest leave when session.State.TravelWindow != null:
                    if (GameEntryDispatch.IsAllowed(session, leave)) await ZaapTravelHandler.CloseAsync(session);
                    break;
                case Game.NpcDialogReplyRequest reply:
                    if (GameEntryDispatch.IsAllowed(session, reply)) await NpcHandler.ReplyAsync(session, reply);
                    break;
                case Game.DialogLeaveRequest leave when session.State.NoticeOffer.HasValue || session.State.DocumentOpen:
                    if (GameEntryDispatch.IsAllowed(session, leave)) await ReadingItemHandler.CloseAsync(session);
                    break;
                case Game.QuestStartRequest start:
                    if (GameEntryDispatch.IsAllowed(session, start)) await QuestHandler.StartFromDocumentAsync(session, start);
                    break;
                case Game.InventorySourceSelectionRequest { Context: Game.InventorySourceContext.Craft } inventory when session.State.Workshop != null:
                    if (GameEntryDispatch.IsAllowed(session, inventory)) await WorkshopHandler.InventoryAsync(session);
                    break;
                // Default closes exchanges through its shared precedence chain (trade, commission, bench, ...).
                case Game.DialogLeaveRequest leave when !UsesLegacyRouting && session.State.Workshop != null:
                    if (GameEntryDispatch.IsAllowed(session, leave)) await WorkshopHandler.CloseAsync(session);
                    break;
                case Game.DialogLeaveRequest leave when !UsesLegacyRouting && (session.State.HouseDialog != null || session.State.Storage != null || session.State.IsChestOpen || session.State.Marketplace != null || BankHandler.IsOpenFor(session)):
                    if (GameEntryDispatch.IsAllowed(session, leave))
                    {
                        if (session.State.Marketplace != null) await MarketplaceHandler.CloseAsync(session);
                        else if (BankHandler.IsOpenFor(session)) await BankHandler.CloseAsync(session);
                        else if (!await HouseHandler.CloseDialogAsync(session) && !await StorageHandler.CloseAsync(session) && session.State.IsChestOpen)
                            await ChestHandler.CloseAsync(session);
                    }
                    break;
                case Game.QuestStepInformationRequest step:
                    if (GameEntryDispatch.IsAllowed(session, step)) await Managers.Quests.SendStepAsync(session, step.QuestId);
                    break;
                case Game.GuideModQuitRequest quit:
                    if (GameEntryDispatch.IsAllowed(session, quit)) await Managers.Quests.LeaveTutorialAsync(session);
                    break;
                case Game.FriendListRequest:
                    await FriendsHandler.SendMutualAsync(session);
                    break;
                case Game.AcquaintanceListRequest:
                    await FriendsHandler.SendContactsAsync(session);
                    break;
                case Game.ObjectAveragePricesRequest:
                    await MarketplaceHandler.AveragePricesAsync(session);
                    break;
                case Game.AnomalySubareaInformationRequest:
                    await AlterationHandler.ListAsync(session);
                    await session.SendAsync(AnomalyHandler.BuildSubareaInformation(DateTimeOffset.UtcNow));
                    break;
                case Game.CharacterNameSuggestionRequest:
                    await CharacterCreationHandler.SuggestNameAsync(session);
                    break;
                case Game.PrepareCharacterDeletionRequest prepare:
                    if (session.IsAuthenticated) await CharacterDeletionHandler.AskAsync(session, prepare);
                    break;
                case Game.CharacterDeletionRequest delete:
                    if (session.IsAuthenticated) await CharacterDeletionHandler.DeleteAsync(session, delete);
                    break;
                case Game.CharacterDeletionCompletedRequest:
                    await CharacterDeletionHandler.CloseAsync(session);
                    break;
                case Game.ChatCommunitySelectionRequest:
                    // The server does not track the selection or echo it in the unmapped event fields.
                    await session.SendAsync(new Game.CommunityChannelEvent());
                    break;
                case Game.CharacterCharacteristicUpgradeRequest request:
                    await (characteristics ?? CharacteristicsHandler.Live).SpendAsync(session, request);
                    break;
                case Game.ResetCharacterCharacteristicsRequest:
                    await (characteristics ?? CharacteristicsHandler.Live).ResetAsync(session);
                    break;
                case Game.GuildWeeklyResetDateRequest request:
                    if (GameEntryDispatch.IsAllowed(session, request))
                        await GuildHandler.WeeklyResetAsync(session, frame.Uid.Value);
                    break;
                case Game.MapMovementRequest or Game.MapMovementCancelRequest
                    or Game.MapMovementConfirmRequest or Game.MapChangeRequest:
                    await MovementDispatch.TryHandleAsync(session, frame, entryService.OnMapChange);
                    break;
                case Game.AttackMonsterRequest attack:
                    await FightHandler.AttackAsync(session, attack);
                    break;
                case Game.FightJoinRequest join:
                    await FightHandler.JoinRequestAsync(session, join);
                    break;
                case Game.FightMapRequest preview:
                    if (GameEntryDispatch.IsAllowed(session, preview))
                        await DreamHandler.PositionsAsync(session, frame.Uid.Value);
                    break;
                case Game.MapRunningFightsRequest list:
                    if (GameEntryDispatch.IsAllowed(session, list))
                        await FightHandler.RunningFightsAsync(session, frame.Uid.Value);
                    break;
                case Game.MapRunningFightDetailsRequest details:
                    if (GameEntryDispatch.IsAllowed(session, details))
                        await FightHandler.FightDetailsAsync(session, details, frame.Uid.Value);
                    break;
                case Game.FightSpectatePlayerRequest spectate:
                    if (GameEntryDispatch.IsAllowed(session, spectate))
                        await FightHandler.WatchCharacterAsync(session, spectate);
                    break;
                case Game.ContextQuitRequest:
                    await FightHandler.QuitAsync(session);
                    break;
                case Game.FightOptionToggleRequest option:
                    await FightHandler.FightOptionAsync(session, option);
                    break;
                case Game.FightAutoJoinActivationRequest or Game.FightAutoJoinDeactivationRequest
                    or Game.FightAutoReadyActivationRequest or Game.FightAutoReadyDeactivationRequest:
                    await FightHandler.AutoOptionAsync(session, (Game.GameRequest)frame.Content, frame.Uid.Value);
                    break;
                case Game.ChallengeReadyRequest or Game.ChallengeSelectionRequest or Game.ChallengeValidateRequest or Game.ChallengeBonusChoiceRequest:
                    await FightHandler.HandleChallengeAsync(session, (Game.GameRequest)frame.Content);
                    break;
                case Game.ChallengeModSelectRequest or Game.ChallengeTargetsRequest:
                    break; // Placement panel mode and hover notifications have no reply.
                case Game.FightReadyRequest ready:
                    await FightHandler.HandleReadyAsync(session, ready);
                    break;
                case Game.ChoiceSelectedRequest choice:
                    if (GameEntryDispatch.IsAllowed(session, choice))
                    {
                        using var context = SessionContext.Push(session);
                        if (!await FightHandler.AnswerChoiceAsync(session, choice.Position) && !session.State.IsInFight)
                            await TravelItemHandler.ChooseAsync(session.Stream, choice.Position);
                    }
                    break;
                case Game.FightTurnReadyRequest or Game.GameActionAcknowledgementRequest:
                    await FightHandler.HandleCombatConfirmationAsync(session, (Game.GameRequest)frame.Content);
                    break;
                case Game.FightTurnFinishRequest or Game.GameActionFightCastRequest or Game.GameActionFightCastOnTargetRequest
                    or Game.SurrenderInfoRequest or Game.SurrenderVoteCastRequest:
                    await FightHandler.HandleLiveRequestAsync(session, (Game.GameRequest)frame.Content, frame.Uid.Value);
                    break;
                case Game.ShowCellRequest marker:
                    await FightHandler.MarkCellAsync(session, marker);
                    break;
                case Game.FightPlacementPositionRequest placement:
                    await FightHandler.HandlePlacementPositionAsync(session, placement);
                    break;
                case Game.FightPlacementSwapPositionsAcceptRequest accept:
                    await FightHandler.AcceptSwapAsync(session, accept);
                    break;
                case Game.FightPlacementSwapPositionsCancelRequest cancel:
                    await FightHandler.CancelSwapAsync(session, cancel);
                    break;
                default:
                    return GameEntryResult.Unhandled;
            }
            return GameEntryResult.Handled;
        }

        /// <summary>
        /// What a packet is routed by: the type of the message it carries, "type.ankama.com/xxx".
        /// </summary>
        /// <remarks>
        /// The routing looked for each type in the WHOLE frame, text and all, and so did the reading
        /// of the payload: a chat line saying "type.ankama.com/kqq" went to the branch that takes the
        /// player back to the character list, and the line itself was never said. The frame's own
        /// type goes alone now; a frame whose envelope cannot be read keeps the old whole text, so
        /// nothing that routed before stops routing.
        /// </remarks>
        /// <summary>
        /// The client's messages that are let go without an answer, by their exact type. kmv comes
        /// with jrh on every map load and expects nothing back; hnn is the client saying which spell
        /// the pointer is on. The list was searched for as three-letter pieces anywhere in the frame,
        /// and some entries had a branch of their own above it, so they never reached it.
        /// ijm goes with the kmv that follows a kmp, the client loading a fight's
        /// map: its jrk comes in the burst that kmv is answered with.
        /// </summary>
        private static readonly System.Collections.Generic.HashSet<string> Silenced = new()
        {
            Op.Uri(Op.Kmw), Op.Uri("klw"), Op.Uri("knb"), Op.Uri("klo"), Op.Uri("kmt"), Op.Uri(Op.Jfc),
            Op.Uri(Op.Kqk), Op.Uri(Op.Knc), Op.Uri("kna"), Op.Uri("lxi"), Op.Uri(Op.Kmv), Op.Uri(Op.Hnn),
            Op.Uri(Op.Ijm),
        };

        internal static string RoutingTextOf(byte[] payload, string wholeText)
        {
            string? type = NetworkEnvelope.GetMessageTypeUrl(payload);
            return type != null && type.StartsWith(ConnectionProtocol.UriPrefix, StringComparison.Ordinal) ? type : wholeText;
        }

        /// <summary>
        /// Says whether a message we do not know how to handle carries inside the id of a spell that is
        /// paired with another. The variant swap has to be one of these, and that way the
        /// message is identified the first time someone swaps a variant instead of guessing it.
        /// </summary>
        private static void ReportSpellIds(byte[] payload)
        {
            if (!Managers.SpellTable.IsLoaded) return;

            var found = new List<string>();
            foreach (long value in AllVarInts(payload))
            {
                if (value <= 0 || value > int.MaxValue) continue;
                var pair = Managers.SpellTable.PairOf((int)value);
                if (pair != null) found.Add($"{value} (pair {pair.Id}: {pair.Base}/{pair.Variant})");
            }

            if (found.Count == 0) return;
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"  ⇒ carries pair spells: {string.Join(", ", found)}");
            Console.WriteLine("     if this came out when changing a variant, this is the message that changes it.");
            Console.ResetColor();
        }

        /// <summary>All the message's numbers, going into the submessages that look like ones.</summary>
        private static IEnumerable<long> AllVarInts(byte[] message, int depth = 0)
        {
            if (depth > 6) yield break;

            List<ProtoField> fields;
            try { fields = new List<ProtoField>(ProtoMessage.Parse(message).Fields); }
            catch { yield break; }

            foreach (var field in fields)
            {
                if (field.WireType == 0) yield return field.VarIntValue;
                else if (field.WireType == 2 && field.BytesValue != null && field.BytesValue.Length > 0)
                {
                    foreach (long value in AllVarInts(field.BytesValue, depth + 1)) yield return value;
                }
            }
        }

        /// <summary>
        /// Records the bar slot the client has just set.
        ///
        ///   itz: f2 { f2: slot, f6 { f2: spell } }, f3: which bar
        ///
        /// Read from a real capture of dragging three spells from the panel to the bar: the client
        /// sends one itz for each and the server returns the same content in an ivk. Slot
        /// zero does not travel, like every zero in proto3, and an entry without f6 is a slot being emptied.
        /// Storing it is what keeps the bar the same in the next session.
        /// </summary>
        /// <returns>The cleared slot when the itz emptied one, otherwise -1.</returns>
        private static int RememberShortcut(byte[] itz)
        {
            try
            {
                int bar = 0;
                byte[]? shortcut = null;
                foreach (var field in ProtoMessage.Parse(itz).Fields)
                {
                    if (field.FieldNumber == 2 && field.WireType == 2) shortcut = field.BytesValue;
                    else if (field.FieldNumber == 3 && field.WireType == 0) bar = (int)field.VarIntValue;
                }

                if (shortcut == null || bar != ConnectionProtocol.SpellBar) return -1;

                int slot = 0, spellId = 0;
                bool hasSpell = false;
                foreach (var field in ProtoMessage.Parse(shortcut).Fields)
                {
                    if (field.FieldNumber == 2 && field.WireType == 0) slot = (int)field.VarIntValue;
                    else if (field.FieldNumber == 6 && field.WireType == 2)
                    {
                        hasSpell = true;
                        foreach (var inner in ProtoMessage.Parse(field.BytesValue).Fields)
                        {
                            if (inner.FieldNumber == 2 && inner.WireType == 0)
                                spellId = (int)inner.VarIntValue;
                        }
                    }
                }

                if (hasSpell)
                {
                    Managers.SpellChoices.PutInBar(slot, spellId);
                    return -1;
                }
                else
                {
                    Managers.SpellChoices.RemoveFromBar(slot);
                    return slot;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Game Node] Could not read the itz: {ex.Message}");
                return -1;
            }
        }

        /// <summary>
        /// Clears one spell-bar slot (iul) and tells the client with ivr.
        /// </summary>
        private static async Task ClearShortcutAsync(NetworkStream stream, byte[] frame)
        {
            try
            {
                byte[]? body = ConnectionProtocol.ReadPayload(frame, Op.Iul);
                if (body == null) return;

                // Proto iul / ShortcutBarRemoveRequest: f1 bar, f2 slot. Traffic always has
                // f1 = 1 (spell bar) and f2 = the slot being cleared. Reading them the other
                // way around made bar == slot and the handler bail out on every right-click.
                int bar = 0, slot = 0;
                foreach (var field in ProtoMessage.Parse(body).Fields)
                {
                    if (field.FieldNumber == 1 && field.WireType == 0) bar = (int)field.VarIntValue;
                    else if (field.FieldNumber == 2 && field.WireType == 0) slot = (int)field.VarIntValue;
                }

                if (bar == Managers.ItemShortcuts.Bar)
                {
                    await ItemBarHandler.RemoveAsync(stream, slot);
                    return;
                }
                if (bar != ConnectionProtocol.SpellBar) return;

                Managers.SpellChoices.RemoveFromBar(slot);
                await WriteShortcutRemovedAsync(stream, slot);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Game Node] Could not read the iul: {ex.Message}");
            }
        }

        /// <summary>
        /// Swaps two spell-bar slots (iuv). Filled slots get an ivk; emptied ones get an ivr
        /// so the source icon does not stay behind after a drag onto an empty slot.
        /// </summary>
        private static async Task SwapShortcutsAsync(NetworkStream stream, byte[] frame)
        {
            try
            {
                byte[]? body = ConnectionProtocol.ReadPayload(frame, Op.Iuv);
                if (body == null) return;

                int first = 0, second = 0, bar = 0;
                foreach (var field in ProtoMessage.Parse(body).Fields)
                {
                    if (field.FieldNumber == 1 && field.WireType == 0) first = (int)field.VarIntValue;
                    else if (field.FieldNumber == 2 && field.WireType == 0) second = (int)field.VarIntValue;
                    else if (field.FieldNumber == 3 && field.WireType == 0) bar = (int)field.VarIntValue;
                }

                if (bar == Managers.ItemShortcuts.Bar)
                {
                    await ItemBarHandler.SwapAsync(stream, first, second);
                    return;
                }
                if (bar != ConnectionProtocol.SpellBar) return;

                Managers.SpellChoices.SwapBarSlots(first, second);

                await WriteShortcutSlotAsync(stream, first);
                if (second != first) await WriteShortcutSlotAsync(stream, second);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Game Node] Could not read the iuv: {ex.Message}");
            }
        }

        private static async Task WriteShortcutSlotAsync(NetworkStream stream, int slot)
        {
            int? spell = Managers.SpellChoices.SpellInSlot(slot);
            if (spell == null)
            {
                await WriteShortcutRemovedAsync(stream, slot);
                return;
            }

            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                ConnectionProtocol.Push(Op.Ivk, ConnectionProtocol.BuildShortcutChanged(slot, spell.Value)));
        }

        private static async Task WriteShortcutRemovedAsync(NetworkStream stream, int slot)
        {
            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                ConnectionProtocol.Push(Op.Ivr, ConnectionProtocol.BuildShortcutRemoved(slot)));
        }

    }
}
