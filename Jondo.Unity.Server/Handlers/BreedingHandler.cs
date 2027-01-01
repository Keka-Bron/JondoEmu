using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Core;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The breeding window: the stable, the paddocks and their gauges, read off the client in Ghidra.
    /// </summary>
    /// <remarks>
    /// THE WINDOW (BreedingUi) asks for its content as it is built (hqx → hql: the open paddock's
    /// content and the stable); its paddock tab (PaddockUi) for the paddocks the breeder may open
    /// (hue → hus, then hrl → hrc for the one it selects: OnPaddockSelected sends its index + 1).
    /// A paddock's gate opens the window on it (hsb).
    ///
    /// THE RIDES move between the bag, the stable and a paddock by dragging them or by the lines'
    /// menus ("Transferir al establo", "al cercado", "al inventario"): items of the bag go in with
    /// hse (BreedingLine.DragAndDropReceived → dfz) and are answered with hty; rides go back to the
    /// bag with hsn (dge) → hti; and from one line to the other with huh (dga) → hur. The paddock
    /// line is locked unless the character is on that paddock's map (OpenPaddockState GaugeOnly:
    /// "Debes estar en el mapa de un cercado para poder transferir monturas").
    ///
    /// THE GAUGES: a click on one switches it on (hun → htr) or off (hqw → hsh); fuel dropped on the
    /// paddock or poured from the fill window goes in (hub → htf), and that window previews it first
    /// (htl → hum). While the paddock tab is shown its content follows the gauges (hua).
    /// </remarks>
    public static class BreedingHandler
    {
        /// <summary>The paddock each character has the window open on.</summary>
        private static readonly ConcurrentDictionary<long, int> _openOn = new();

        /// <summary>The characters with a paddock tab shown, which the clock keeps up to date.</summary>
        private static readonly ConcurrentDictionary<long, (Guid SessionId, int Paddock)> _watching = new();

        private static Timer? _clock;

        /// <summary>The fuels' effects, by the paddock gauge they fill: BoostPaddockSlapper (3810) to BoostPaddockFeeder (3820).</summary>
        public static readonly IReadOnlyDictionary<int, int> FuelEffects = new Dictionary<int, int>
        {
            [3810] = Stable.Slapper,
            [3812] = Stable.Patter,
            [3814] = Stable.Blaster,
            [3816] = Stable.DrinkingTrough,
            [3818] = Stable.DragoButt,
            [3820] = Stable.Feeder,
        };

        /// <summary>A fuel's cap travels in hundreds: "+#3 (máx. #2)", 400 for an extract, up to 40,000.</summary>
        public const int FuelCapUnit = 100;

        private static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // ─── Opening ─────────────────────────────────────────────────────────────────────

        /// <summary>A paddock's gate used: its paddock opens, if the breeder's level reaches it.</summary>
        public static async Task UseGateAsync(GameSession session, int elementId, int skillId)
        {
            var paddock = Breeding.PaddockBySkill(skillId);
            if (paddock == null) return;
            int level = session.State.JobLevel(Breeding.BreederJob);
            if (!Breeding.Opens(paddock, level))
            {
                await session.SendAsync(new Jondo.Unity.Protocol.Game.TextInformationEvent(
                    Jondo.Unity.Protocol.Game.TextInformationType.TextInformationError, InfoMessages.JobLevelTooLow, []));
                Console.WriteLine($"[Breeding] {session.State.CharacterName} is breeder level {level}: " +
                                  $"«{paddock.Name}» asks for {paddock.MinLevel}.");
                return;
            }

            _openOn[session.CharacterId] = paddock.Id;
            await session.SendAsync(InteractiveUseMessages.Started(session, elementId, skillId));
            await session.SendAsync(new Jondo.Unity.Protocol.Game.PaddockBreedingOpenEvent(paddock.Id));
            Console.WriteLine($"[Breeding] {session.State.CharacterName} opens «{paddock.Name}».");
        }

        /// <summary>hqx: the window is built and asks for its content.</summary>
        public static async Task WindowOpenedAsync(GameSession session)
        {
            int paddock = OpenPaddock(session);
            Stable.Advance(session.CharacterId, paddock, NowMs);
            var stable = BreedingMessages.RidesById(Stable.In(session.CharacterId, Stable.StablePlace));
#if JONDO_MODERN_PROTOCOL
            await session.SendAsync(new PaddockBreedingContentEvent(BreedingMessages.Content(session.CharacterId, paddock), new(stable)));
#else
            await session.SendAsync(new PaddockBreedingContentEvent(BreedingMessages.Content(session.CharacterId, paddock), stable));
#endif
        }

        /// <summary>hue: the paddock tab is shown; it gets the paddocks and the one open.</summary>
        public static async Task PaddockTabShownAsync(GameSession session)
        {
            int level = session.State.JobLevel(Breeding.BreederJob);
            await session.SendAsync(new PaddockAccessibleListEvent(Breeding.Paddocks.ToDictionary(p => p.Id, p => Breeding.Opens(p, level))));
            int paddock = OpenPaddock(session);
            _watching[session.CharacterId] = (session.Id, paddock);
            EnsureClock();
            // No snapshot here: the client answers the list with a select (hrl), and that reply carries
            // it. Sending one now as well put the same hrc twice on every opening of the tab.
        }

        /// <summary>hrl: a paddock picked in the tab.</summary>
        public static async Task PaddockPickedAsync(GameSession session, int number, int requestUid)
        {
            var paddock = Breeding.PaddockOf(number);
            if (paddock == null) return;
            if (!Breeding.Opens(paddock, session.State.JobLevel(Breeding.BreederJob))) return;
            _openOn[session.CharacterId] = paddock.Id;
            if (_watching.TryGetValue(session.CharacterId, out var watch) && watch.SessionId == session.Id)
                _watching.TryUpdate(session.CharacterId, (session.Id, paddock.Id), watch);
            await SendPaddockAsync(session, paddock.Id, requestUid);
        }

        /// <summary>hqq: the paddock tab is hidden; its clock stops.</summary>
        public static void PaddockTabHidden(GameSession session)
        {
            if (_watching.TryGetValue(session.CharacterId, out var watch) && watch.SessionId == session.Id)
                _watching.TryRemove(new KeyValuePair<long, (Guid, int)>(session.CharacterId, watch));
        }

        private static int OpenPaddock(GameSession session)
            => _openOn.TryGetValue(session.CharacterId, out int paddock) ? paddock
             : Breeding.PaddockOnMap(session.MapId)?.Id ?? Breeding.Paddocks.FirstOrDefault()?.Id ?? 1;

        /// <summary>Whether the character may move rides in and out of a paddock: on its map.</summary>
        public static bool OnPaddock(long mapId, int paddock) => Breeding.PaddockOf(paddock)?.MapId == mapId && mapId != 0;

        private static async Task SendPaddockAsync(GameSession session, int paddock, int requestUid)
        {
            Stable.Advance(session.CharacterId, paddock, NowMs);
            var state = OnPaddock(session.MapId, paddock) ? PaddockAccessState.FullAccess : PaddockAccessState.GaugeOnly;
            var selected = new PaddockSelectedCaseSuccess(new(state, BreedingMessages.Content(session.CharacterId, paddock)));
#if JONDO_MODERN_PROTOCOL
            await session.SendAsync(new PaddockSelectedResponse(selected), requestUid);
#else
            await session.SendAsync(new PaddockSelectedEvent(paddock, selected));
#endif
        }

        // ─── The rides ───────────────────────────────────────────────────────────────────

        /// <summary>The place a line is: the stable, or the paddock the window is open on.</summary>
        private static int PlaceOf(GameSession session, PaddockLine line)
            => line == PaddockLine.Stable ? Stable.StablePlace : OpenPaddock(session);

        private static int CapacityOf(int place) => place == Stable.StablePlace ? Breeding.StableSize : Breeding.RidesPerPaddock;

        /// <summary>Whether rides may go in or out of a place now: the stable always, a paddock only from its map.</summary>
        private static bool CanUse(GameSession session, int place) => place == Stable.StablePlace || OnPaddock(session.MapId, place);

        /// <summary>
        /// �Action impossible. You are not authorised to interact with a paddock.� (info message 718, an
        /// error). The client draws nothing for any result code of hur, hse or hsn (its hur handler sends
        /// all six to the same branch), so a ride refused off the paddock map needs this line to be explained.
        /// The client's own �You must be on a paddock map to transfer mounts� (text 1183247) is a window
        /// text, not an info message, so the server cannot send it.
        /// </summary>
        public const int NotAuthorisedOnPaddock = 718;

        private static Task WarnOffPaddockAsync(GameSession session) => session.SendAsync(InfoMessages.Error(NotAuthorisedOnPaddock));

        /// <summary>hse: rides of the bag put in the stable or the open paddock.</summary>
        public static async Task TransferFromBagAsync(GameSession session, PaddockRideInsertRequest request, int requestUid)
        {
            var (items, line) = request;
            int place = PlaceOf(session, line);
            bool usable = CanUse(session, place);
            int room = usable ? CapacityOf(place) - Stable.In(session.CharacterId, place).Count : 0;

            var added = new List<(long, Stable.StoredRide)>();
            var failed = new List<long>();
            foreach (long uid in items.Distinct())
            {
                var item = Equipment.ByUid(session, uid);
                if (item == null || item.Position != Equipment.Bag || !Rides.IsRide(item.Template) || room <= 0)
                {
                    failed.Add(uid);
                    continue;
                }
                var ride = new Stable.StoredRide
                {
                    Uid = uid,
                    CharacterId = session.CharacterId,
                    Place = place,
                    Gid = item.Template,
                    Effects = Rides.Normalized(item.Template, item.Effects, Random.Shared),
                };
                if (!DatabaseManager.DestroyCharacterItem(session.CharacterId, uid, item.Quantity) || !Stable.Save(ride))
                {
                    failed.Add(uid);
                    continue;
                }
                Equipment.Remove(session, uid, item.Quantity);
                await session.SendAsync(new ObjectDeletedEvent(checked((int)uid)));
                added.Add((uid, ride));
                room--;
            }
            if (place != Stable.StablePlace && added.Count > 0) Stable.Advance(session.CharacterId, place, NowMs);
            if (added.Count > 0) await InventoryMessages.WeighAsync(session);
            await session.SendAsync(new PaddockRideInsertResponse(added.ToDictionary(pair => checked((int)pair.Item1),
                pair => new PaddockRideInsertData(BreedingMessages.Ride(pair.Item2), pair.Item2.Uid.ToString())),
                failed.ToDictionary(uid => checked((int)uid), _ => PaddockRideInsertError.Unknown1)), requestUid);
            if (!usable && failed.Count > 0) await WarnOffPaddockAsync(session);
            Console.WriteLine($"[Breeding] {session.State.CharacterName} puts {added.Count} ride(s) in place {place}" +
                              (failed.Count > 0 ? $", {failed.Count} refused." : "."));
        }

        /// <summary>hsn: rides of a line sent back to the bag.</summary>
        public static async Task SendToBagAsync(GameSession session, PaddockRideReturnRequest request, int requestUid)
        {
            var (ids, line) = request;
            int place = PlaceOf(session, line);
            if (place != Stable.StablePlace) Stable.Advance(session.CharacterId, place, NowMs);
            var rides = Stable.In(session.CharacterId, place);
            bool usable = CanUse(session, place), offPaddock = false;
            var results = new List<(string, bool)>();
            foreach (string id in ids.Distinct())
            {
                var ride = long.TryParse(id, out long uid) ? rides.FirstOrDefault(r => r.Uid == uid) : null;
                offPaddock |= ride != null && !usable;
                bool done = ride != null && usable && await ToBagAsync(session, ride);
                results.Add((id, done));
            }
            await session.SendAsync(new PaddockRideReturnResponse(results.ToDictionary(r => r.Item1,
                r => r.Item2 ? PaddockRideReturnResult.Success : PaddockRideReturnResult.Unknown1)), requestUid);
            if (offPaddock) await WarnOffPaddockAsync(session);
        }

        /// <summary>A ride back in the bag, the same item it was.</summary>
        private static async Task<bool> ToBagAsync(GameSession session, Stable.StoredRide ride)
        {
            string effects = Forgemagic.Serialize(ride.Effects);
            if (!DatabaseManager.InsertCharacterItem(ride.Uid, session.CharacterId, ride.Gid, 1, Equipment.Bag, effects)) return false;
            if (!Stable.Remove(session.CharacterId, ride.Uid))
            {
                DatabaseManager.DestroyCharacterItem(session.CharacterId, ride.Uid, 1);
                return false;
            }
            Equipment.Add(session, ride.Uid, ride.Gid, 1, Equipment.Bag, effects);
            var legacy = new PlayerItem { Uid = ride.Uid, ItemId = ride.Gid, Quantity = 1, Position = Equipment.Bag, RawEffects = effects };
            foreach (var effect in ride.Effects)
            {
                legacy.Effects.TryGetValue(effect.Effect, out int had);
                legacy.Effects[effect.Effect] = had + (int)effect.Value;
            }
            session.State.AddInventoryItem(legacy);
            await session.SendAsync(new ObjectAddedEvent(ObjectOrigin.Unknown3,
                InventoryMessages.FromCatalogue.InventoryItem(Equipment.ByUid(session, ride.Uid)!, session.State.Language)));
            return true;
        }

        /// <summary>huh: rides moved into the other line, the stable or the open paddock.</summary>
        public static async Task MoveAsync(GameSession session, PaddockRideMoveRequest request, int requestUid)
        {
            var (ids, line) = request;
            int place = PlaceOf(session, line);
            int paddock = OpenPaddock(session);
            Stable.Advance(session.CharacterId, paddock, NowMs);
            var all = Stable.Of(session.CharacterId);
            int room = CapacityOf(place) - all.Count(r => r.Place == place);
            var results = new List<(string, bool)>();
            bool offPaddock = false;
            foreach (string id in ids.Distinct())
            {
                var ride = long.TryParse(id, out long uid) ? all.FirstOrDefault(r => r.Uid == uid) : null;
                bool reachable = ride != null && CanUse(session, place) && CanUse(session, ride.Place);
                offPaddock |= ride != null && ride.Place != place && !reachable;
                bool done = ride != null && ride.Place != place && room > 0 && reachable;
                if (done)
                {
                    ride!.Place = place;
                    done = Stable.Save(ride);
                    if (done) room--;
                }
                results.Add((id, done));
            }
            await session.SendAsync(new PaddockRideMoveResponse(results.ToDictionary(r => r.Item1,
                r => r.Item2 ? PaddockRideMoveResult.Success : PaddockRideMoveResult.Unknown1)), requestUid);
            if (offPaddock) await WarnOffPaddockAsync(session);
        }

        /// <summary>
        /// A ride's name as the client's rules have it (ui.mount.renameInfoTooltip): up to twenty
        /// characters, unaccented Latin letters or Cyrillic ones, spaces and hyphens. Empty takes the name off.
        /// </summary>
        public static bool IsValidName(string name)
            => name.Length <= 20 && Regex.IsMatch(name, "^" + NameLetters.InEither("[A-Za-z -]*") + @"\z");

        /// <summary>hut: a ride renamed.</summary>
        public static async Task RenameAsync(GameSession session, PaddockRideRenameRequest request, int requestUid)
        {
            string name = request.NewName.Trim();
            var ride = FindRide(session, request.RideId);
            var result = ride == null ? PaddockRideRenameResult.Unknown1
                       : !IsValidName(name) ? PaddockRideRenameResult.InvalidName
                       : PaddockRideRenameResult.Success;
            if (result == PaddockRideRenameResult.Success)
            {
                ride!.Effects = name.Length == 0 ? Rides.Without(ride.Effects, Rides.Name) : Rides.With(ride.Effects, Rides.Name, 0, name);
                if (!Stable.Save(ride)) result = PaddockRideRenameResult.Unknown1;
            }
            await session.SendAsync(new PaddockRideRenameResponse(result), requestUid);
        }

        // ─── The gauges ──────────────────────────────────────────────────────────────────

        /// <summary>Whether a gauge may be switched on beside the ones on: two at most, and the slapper never with the patter.</summary>
        public static bool CanEnable(IReadOnlyList<int> active, int gauge)
        {
            if (Breeding.GaugeOf(gauge) == null || active.Contains(gauge)) return false;
            if (active.Count >= Breeding.ActiveGauges) return false;
            int opposite = gauge == Stable.Slapper ? Stable.Patter : gauge == Stable.Patter ? Stable.Slapper : 0;
            return opposite == 0 || !active.Contains(opposite);
        }

        /// <summary>hun: a gauge switched on.</summary>
        public static async Task EnableGaugeAsync(GameSession session, int gauge, int requestUid)
        {
            int paddock = OpenPaddock(session);
            Stable.Advance(session.CharacterId, paddock, NowMs);
            var gauges = Stable.GaugesOf(session.CharacterId, paddock);
            PaddockGaugeEnableCase result = new PaddockGaugeEnableCaseRefusal(PaddockGaugeEnableError.Unknown1);
            if (CanEnable(gauges.Active, gauge))
            {
                gauges.Active.Add(gauge);
                if (gauges.TickedMs <= 0) gauges.TickedMs = NowMs;
                Stable.SaveGauges(session.CharacterId, paddock, gauges);
                result = new PaddockGaugeEnableCaseSuccess(new(gauges.Active.Select(BreedingMessages.Gauge).ToArray()));
            }
            await session.SendAsync(new PaddockGaugeEnableResponse(result), requestUid);
        }

        /// <summary>hqw: a gauge switched off.</summary>
        public static async Task DisableGaugeAsync(GameSession session, int gauge, int requestUid)
        {
            int paddock = OpenPaddock(session);
            Stable.Advance(session.CharacterId, paddock, NowMs);
            var gauges = Stable.GaugesOf(session.CharacterId, paddock);
            bool was = gauges.Active.Remove(gauge);
            if (was) Stable.SaveGauges(session.CharacterId, paddock, gauges);
            await session.SendAsync(new PaddockGaugeDisableResponse(was ? PaddockGaugeDisableResult.Success : PaddockGaugeDisableResult.Unknown1), requestUid);
        }

        /// <summary>
        /// The paddock gauge a fuel fills, what one unit adds and the most it fills it to, from its
        /// template ("Extracto de aporreadora": +3000, up to 400 hundreds; an elixir up to the top);
        /// null for no fuel.
        /// </summary>
        public static (int Gauge, int Amount, int Cap)? FuelOf(int gid)
        {
            foreach (var effect in DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(gid)))
            {
                if (!FuelEffects.TryGetValue(effect.EffectId, out int gauge)) continue;
                int top = Stable.GaugeMax(gauge);
                int cap = effect.DiceSide > 0 ? effect.DiceSide * FuelCapUnit : top;
                return (gauge, effect.Value, Math.Min(cap, top));
            }
            return null;
        }

        /// <summary>
        /// Fuel poured into a paddock's gauges: unit by unit, while each fills its gauge below its
        /// cap. What each item spends, by uid.
        /// </summary>
        private static Dictionary<long, int> Pour(GameSession session, Stable.Gauges gauges, IReadOnlyDictionary<int, int> fuel)
        {
            var used = new Dictionary<long, int>();
            foreach (var (uid, asked) in fuel)
            {
                var item = Equipment.ByUid(session, uid);
                if (item == null || item.Position != Equipment.Bag) continue;
                var data = FuelOf(item.Template);
                if (data is not { } f || f.Amount <= 0) continue;
                long units = Math.Min(asked, item.Quantity);
                int spent = 0;
                while (spent < units && gauges.ValueOf(f.Gauge) < f.Cap)
                {
                    gauges.Values[f.Gauge] = Math.Min(f.Cap, gauges.ValueOf(f.Gauge) + f.Amount);
                    spent++;
                }
                if (spent > 0) used[uid] = spent;
            }
            return used;
        }

        /// <summary>hub: fuel poured in, dropped on the paddock or from the fill window.</summary>
        public static async Task FillGaugesAsync(GameSession session, IReadOnlyDictionary<int, int> fuel)
        {
            int paddock = OpenPaddock(session);
            Stable.Advance(session.CharacterId, paddock, NowMs);
            var gauges = Stable.GaugesOf(session.CharacterId, paddock);
            if (fuel.Keys.Any(uid => Equipment.ByUid(session, uid) == null))
            {
                await session.SendAsync(new PaddockGaugeValuesEvent(new PaddockGaugeValuesCaseRefusal(PaddockGaugeFillError.MissingItem)));
                return;
            }
            var used = Pour(session, gauges, fuel);
            if (used.Count == 0)
            {
                await session.SendAsync(new PaddockGaugeValuesEvent(new PaddockGaugeValuesCaseRefusal(PaddockGaugeFillError.NoChange)));
                return;
            }
            foreach (var (uid, count) in used) await SpendAsync(session, uid, count);
            await InventoryMessages.WeighAsync(session);
            if (gauges.TickedMs <= 0) gauges.TickedMs = NowMs;
            Stable.SaveGauges(session.CharacterId, paddock, gauges);
            await session.SendAsync(new PaddockGaugeValuesEvent(new PaddockGaugeValuesCaseSuccess(new(BreedingMessages.Values(gauges)))));
            Console.WriteLine($"[Breeding] {session.State.CharacterName} pours {used.Values.Sum()} fuel unit(s) into paddock {paddock}.");
        }

        /// <summary>htl: what the fill window's fuel would do, previewed.</summary>
        public static async Task SimulateFuelAsync(GameSession session, IReadOnlyDictionary<int, int> fuel)
        {
            int paddock = OpenPaddock(session);
            Stable.Advance(session.CharacterId, paddock, NowMs);
            var gauges = Stable.GaugesOf(session.CharacterId, paddock);
            var used = Pour(session, gauges, fuel);
#if JONDO_MODERN_PROTOCOL
            var simulation = new PaddockGaugeSimulationData(BreedingMessages.Values(gauges));
#else
            var simulation = new PaddockGaugeSimulationData(BreedingMessages.Values(gauges), used.ToDictionary(x => checked((int)x.Key), x => x.Value));
#endif
            await session.SendAsync(new PaddockGaugeSimulationEvent(new PaddockGaugeSimulationCaseSuccess(simulation)));
        }

        /// <summary>
        /// Units of an item of the bag spent: gone when none are left, its count told otherwise. The
        /// bag's weight goes after (InventoryMessages.WeighAsync): without it the open bag keeps drawing
        /// an item gone -- the paddock's fuel stayed there.
        /// </summary>
        private static async Task SpendAsync(GameSession session, long uid, int count)
        {
            var item = Equipment.ByUid(session, uid);
            if (item == null || count <= 0) return;
            bool whole = count >= item.Quantity;
            if (!DatabaseManager.DestroyCharacterItem(session.CharacterId, uid, count)) return;
            Equipment.Remove(session, uid, count);
            await session.SendAsync(InventoryMessages.StackRemaining(uid, whole ? 0 : item.Quantity));
        }

        // ─── Extraction, cloning and mating ──────────────────────────────────────────────

        /// <summary>A ride of the character's by the id the window knows it by, in the stable or a paddock.</summary>
        private static Stable.StoredRide? FindRide(GameSession session, string id)
            => long.TryParse(id, out long uid) ? Stable.Get(session.CharacterId, uid) : null;

        /// <summary>hsv: rides extracted, destroyed for their species' resource.</summary>
        public static async Task ExtractAsync(GameSession session, IReadOnlyList<string> rideIds)
        {
            var items = new Dictionary<int, int>();
            var gone = new List<string>();
            foreach (string id in rideIds.Distinct())
            {
                var ride = FindRide(session, id);
                if (ride == null || !CanUse(session, ride.Place)) continue;
                if (Mating.ExtractionOf(ride) is not { } reward) continue;
                if (!Stable.Remove(session.CharacterId, ride.Uid)) continue;
                items[reward.Item] = (items.TryGetValue(reward.Item, out int had) ? had : 0) + reward.Quantity;
                gone.Add(id);
            }
            if (gone.Count == 0)
            {
                await session.SendAsync(new PaddockRideExtractResultEvent(new PaddockRideExtractCaseRefusal(PaddockRideExtractError.Unknown1)));
                return;
            }
            foreach (var (item, quantity) in items) await Equipment.GiveAsync(session, item, quantity);
            await session.SendAsync(new PaddockRideExtractResultEvent(new PaddockRideExtractCaseSuccess(new(items, gone))));
            Console.WriteLine($"[Breeding] {session.State.CharacterName} extracts {gone.Count} ride(s).");
        }

        /// <summary>hqv: two rides cloned into one, the first's, in the stable.</summary>
        public static async Task CloneAsync(GameSession session, PaddockRideCloneRequest request, int requestUid)
        {
            var a = FindRide(session, request.OriginalRideId);
            var b = FindRide(session, request.SecondRideId);
            var refusal = Mating.CheckClone(a, b);
            if (refusal == Mating.CloneRefusal.None && !Stable.Remove(session.CharacterId, b!.Uid)) refusal = Mating.CloneRefusal.Unknown;
            if (refusal != Mating.CloneRefusal.None)
            {
                await session.SendAsync(new PaddockRideCloneResponse(new PaddockRideCloneCaseRefusal((PaddockRideCloneError)refusal)), requestUid);
                return;
            }
            a!.Effects = Mating.CloneOf(a);
            a.Place = Stable.StablePlace;
            Stable.Save(a);
            await session.SendAsync(new PaddockRideCloneResponse(new PaddockRideCloneCaseSuccess(new(BreedingMessages.Ride(a), a.Uid.ToString()))), requestUid);
            Console.WriteLine($"[Breeding] {session.State.CharacterName} clones ride {a.Uid} out of {b!.Uid}.");
        }

        /// <summary>The mákina of the bag the mating tab holds, if any.</summary>
        private static (Equipment.Item Item, Mating.Makina Makina)? MakinaIn(GameSession session, int? uid)
        {
            if (uid is null or < 0) return null;
            var item = Equipment.ByUid(session, uid.Value);
            if (item == null) return null;
            var makina = Mating.MakinaOf(item.Template);
            return makina == null ? null : (item, makina);
        }

        private static long BreederExperience(GameSession session)
            => session.State.Jobs.TryGetValue(Breeding.BreederJob, out var progress) ? progress.Experience : 0;

        /// <summary>hsa: what two rides would give, previewed in the mating tab.</summary>
        public static async Task PreviewMatingAsync(GameSession session, PaddockMatingPreviewRequest request)
        {
            var (first, second, makinaUid) = request;
            var a = FindRide(session, first);
            var b = FindRide(session, second);
            if (Mating.Check(a, b) != Mating.Refusal.None)
            {
                await session.SendAsync(new PaddockMatingPreviewEvent(new PaddockMatingPreviewCaseRefusal(PaddockMatingPreviewError.Unknown1)));
                return;
            }
            var preview = Mating.PreviewOf(a!, b!, MakinaIn(session, makinaUid)?.Makina);
            await session.SendAsync(new PaddockMatingPreviewEvent(new PaddockMatingPreviewCaseSuccess(BreedingMessages.Preview(preview, BreederExperience(session)))));
        }

        /// <summary>htu: two rides bred: their children in the stable, the parents sterile, the rewards given.</summary>
        /// <summary>A child's capacity: its mákina's, or else the one today's Almanax gives the mounts born today.</summary>
        private static int CapacityOf(Mating.Preview preview, Random dice)
        {
            int capacity = Mating.DrawCapacity(preview.Capacities, dice);
            return capacity != 0 ? capacity : Almanax.NewbornCapacity(dice);
        }

        public static async Task BreedAsync(GameSession session, PaddockMatingRequest request)
        {
            var (first, second, makinaUid) = request;
            var a = FindRide(session, first);
            var b = FindRide(session, second);
            var refusal = Mating.Check(a, b);
            var makina = MakinaIn(session, makinaUid);
            var preview = refusal == Mating.Refusal.None ? Mating.PreviewOf(a!, b!, makina?.Makina) : null;
            if (preview != null && Breeding.StableSize - Stable.In(session.CharacterId, Stable.StablePlace).Count < preview.Children)
                refusal = Mating.Refusal.StableFull;
            if (refusal != Mating.Refusal.None || preview == null)
            {
                await session.SendAsync(new PaddockMatingResultEvent(new PaddockMatingResultCaseRefusal((PaddockMatingError)refusal)));
                return;
            }

            if (makina is { } m && preview.MakinaFits) await SpendAsync(session, m.Item.Uid, 1);
            var dice = Random.Shared;
            var children = new List<Stable.StoredRide>();
            bool target = false;
            for (int i = 0; i < preview.Children; i++)
            {
                int colour = Mating.DrawColour(preview, dice);
                target |= colour == preview.TargetRide && colour != 0;
                var ride = Breeding.RideOf(colour);
                if (ride == null || ride.Item <= 0) continue;
                var child = new Stable.StoredRide
                {
                    Uid = DatabaseManager.NextItemUid(),
                    CharacterId = session.CharacterId,
                    Place = Stable.StablePlace,
                    Gid = ride.Item,
                    Effects = Mating.ChildOf(colour, a!, b!, CapacityOf(preview, dice), dice),
                };
                if (Stable.Save(child)) children.Add(child);
            }
            a!.Effects = Mating.AfterBreeding(a.Effects);
            b!.Effects = Mating.AfterBreeding(b.Effects);
            Stable.Save(a);
            Stable.Save(b);

            await Achievements.CountAsync(session, "EB", 0, children.Count, defer: !session.HasTransport);   // «Hacer que nazcan 10 monturas»
            int tokens = target ? preview.Tokens : 0;
            if (tokens > 0) await Equipment.GiveAsync(session, Mating.Geneticha, tokens);
            if (preview.Experience > 0) await WorkshopHandler.GiveJobExperienceAsync(session, Breeding.BreederJob, preview.Experience);
            await session.SendAsync(new PaddockMatingResultEvent(new PaddockMatingResultCaseSuccess(new(tokens,
                BreedingMessages.RidesById(children), preview.Experience, target, BreedingMessages.RidesById([a, b])))));
            Console.WriteLine($"[Breeding] {session.State.CharacterName} breeds {a.Uid} and {b.Uid}: " +
                              $"{children.Count} child(ren){(target ? ", the target generation" : "")}, {tokens} genetichas.");
        }

        // ─── The clock ───────────────────────────────────────────────────────────────────

        internal static async Task RefreshWatchedPaddockAsync(GameSession session, int paddock)
        {
            if (_watching.TryGetValue(session.CharacterId, out var watch)
                && watch.SessionId == session.Id && watch.Paddock == paddock)
                await session.SendAsync(new PaddockContentUpdateEvent(BreedingMessages.Content(session.CharacterId, paddock)));
        }

        private static void EnsureClock()
        {
            if (_clock != null) return;
            lock (_watching)
            {
                _clock ??= new Timer(_ => _ = TickAsync(), null, TimeSpan.FromSeconds(Breeding.TickSeconds),
                                     TimeSpan.FromSeconds(Breeding.TickSeconds));
            }
        }

        /// <summary>Every ten seconds, each shown paddock brought up to now and sent again if it moved.</summary>
        internal static async Task TickAsync()
        {
            foreach (var entry in _watching.ToArray())
            {
                var (character, watch) = entry;
                int paddock = watch.Paddock;
                try
                {
                    var session = SessionRegistry.FindByCharacter(character);
                    if (session == null || session.Id != watch.SessionId)
                    {
                        _watching.TryRemove(entry);
                        continue;
                    }
                    using var turn = await session.EnterTurnAsync();
                    if (session.CharacterId != character || SessionRegistry.FindByCharacter(character) != session ||
                        !_watching.TryGetValue(character, out var current) || current != watch) continue;
                    if (!Stable.Advance(character, paddock, NowMs)) continue;
                    using var actor = SessionContext.Push(session);
                    await session.SendAsync(new PaddockContentUpdateEvent(BreedingMessages.Content(character, paddock)));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Breeding] Could not bring paddock {paddock} of {character} up to now: {ex.Message}");
                }
            }
        }
    }
}
