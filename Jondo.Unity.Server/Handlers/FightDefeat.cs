using System;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// What happens to a player who loses a fight against monsters.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Measured on the four defeats against monsters of the captures -- the numbers are in
    /// <see cref="DefeatPenalty"/> -- whose end all runs the same way. "ruta muy larga zonas
    /// pandala-sidimote", frames 8824-8844:
    /// </para>
    /// <code>
    ///   kuf, jyg, jxo                          the end screen, as for any fight
    ///   kub                                    energy 10000 -> 8000, 97 (life missing) -6192 -> -3096
    ///   lqn { f2: 34, f4: "2000" }             "Has perdido 2000 puntos de energía."
    ///   kml, kmp, ktz 5                        back to roleplay, regeneration starting
    ///   jru 73400320, lqu, kub                 the map of his saved zaap
    ///   jss                                    and him on cell 299, beside its zaap
    /// </code>
    /// <para>
    /// Where he comes back is where the zaap window says his position is saved: 73400320, the
    /// Pueblo de los ganaderos zaap, is the hjj's f2 in the eight zaap captures wherever they are
    /// opened from, and it is where the defeats in Tainela, in the Foggernaut temple, on the
    /// Peldaños magmáticos and against the collector all send him -- jss frames 303, 2516, 8844
    /// and 6359 -- on cell 299, the step of (0, -1) off the zaap's 286, the same side the zaap itself
    /// lands its travellers on (272 off 259 in the Castillo de Amakna, 286 off 272, and 315 off
    /// Bonta's 300, where (0, -1) is not floor). The client's help says the same: "es
    /// teletransportado a su última posición guardada" (Translations 1183174).
    /// </para>
    /// <para>
    /// How a position is saved is in no capture -- the zaaps of 3.6.10 offer skill 114 only, never 44
    /// "Guardar la posición" --: it is the zaap window's «Guardar» button, hip, read in the client
    /// (SavedPositions). Until a character presses it his save point is Astrub's zaap,
    /// <see cref="CharacterCreationHandler.StartingMap"/>, or Incarnam's while he is still there. The order of the zaap's neighbours past
    /// the first two is inferred.
    /// </para>
    /// <para>
    /// NOT DONE: the anomaly's defeat, which sends the loser back to the anomaly's vestige
    /// (54162249 in its capture) and not to his save point; the collector's, which is a fight of
    /// its own kind; the ghost, the tomb and the phoenix, which the energy never reaches.
    /// </para>
    /// </remarks>
    public static partial class FightHandler
    {
        /// <summary>What a lost fight took from one player, for the frames that tell him.</summary>
        internal sealed record DefeatOutcome(int EnergyLost, int EnergyLeft, int MissingLife,
                                             long SavePointMap, int SavePointCell);

        /// <summary>
        /// Whether losing this fight costs anything: the rulebook says, and a dream never does --
        /// "entrar a sueño nuevo nivel Sueño III-pelear-morir" loses its room's fight with the
        /// energy at 10000 and the life full, back in the dream (DreamHandler decides where).
        /// Nor in the rooms of the guided tutorial: a beginner stays on the map he fought on. INFERRED, no
        /// capture loses there; sent to the village's zaap he was out of it for good, its quests open.
        /// </summary>
        internal static bool DefeatCostsIn(FightInstance fight)
            => fight != null && fight.Reglas.DefeatCosts && !fight.DefeatFree && !Dreams.IsDreamMap(fight.RoleplayMapId)
               && MapManager.GetMapInfo(fight.RoleplayMapId)?.SubAreaId != GuidedTutorialSubarea;

        /// <summary>«Incarnam (Guided Tutorial)», the seven rooms of the tutorial and their fight boards.</summary>
        private const int GuidedTutorialSubarea = 536;

        /// <summary>
        /// The defeat, applied to the character of the session being served: the energy spent
        /// and stored, half his life missing from now on, and where he goes back to.
        /// </summary>
        /// <param name="session">The defeated character, including for a scripted NPC death.</param>
        /// <param name="lostOn">The map of the world he lost on, never the fight's board.</param>
        internal static DefeatOutcome ApplyDefeat(GameSession session, long lostOn = 0)
        {
            long character = session.CharacterId;
            int energy = Energy.Of(character);
            int lost = ServerSettings.Current.NoEnergyLoss ? 0 : DefeatPenalty.EnergyLost(session.State.CharacterLevel, energy);
            Energy.Set(character, energy - lost);

            int missing = DefeatPenalty.MissingLifeAfter(session.Combat.GetPlayerMaxHp());
            RestingLife.Set(character, missing, DateTime.UtcNow);

            var (map, cell) = SavePointOf(character, lostOn);
            Program.LogDebug($"[Fight] {character} lost: -{lost} energy ({energy - lost} left), " +
                             $"{missing} life missing.");
            return new DefeatOutcome(lost, energy - lost, missing, map, cell);
        }

        /// <summary>
        /// The life a won fight leaves short, out of <paramref name="maxLife"/>: the fighter goes
        /// back to the map with the life he ended the fight with, never above his maximum out of
        /// the fight -- erosion and the fight's vitality buffs move the fighter's own maximum,
        /// not the character's --, and a winner who fell in the fight comes back with one.
        /// </summary>
        internal static int MissingLifeAfterWin(Fighter fighter, int maxLife)
        {
            if (fighter == null || maxLife <= 1) return 0;
            int life = fighter.IsAlive ? Math.Min(fighter.CurrentHP, maxLife) : 1;
            return maxLife - Math.Max(1, life);
        }

        /// <summary>
        /// The victory, applied to the character of the session being served: the life he ended
        /// the fight with is the life he has from now on, and the regeneration the fight's end
        /// starts brings back the rest (RestingLife), as after a defeat. An incarnation fought
        /// with its own life, not his, and leaves his whole.
        /// </summary>
        internal static int ApplyVictory(GameSession session, FightInstance fight)
        {
            long character = session.CharacterId;
            var fighter = fight?.Buscar(character);
            if (fighter == null || fighter.IncarnatedMonster != 0)
            {
                RestingLife.Clear(character);
                return 0;
            }
            int missing = MissingLifeAfterWin(fighter, session.Combat.GetPlayerMaxHp());
            RestingLife.Set(character, missing, DateTime.UtcNow);
            Program.LogDebug($"[Fight] {character} won: {missing} life missing.");
            return missing;
        }

        /// <summary>
        /// Where a character's position is saved: the zaap he saved it at from its window
        /// (SavedPositions), or the zaap a character without one goes to until he does: Astrub's, or
        /// Incarnam's for a beginner who has not left it yet (<paramref name="here"/>, the map he is on).
        /// </summary>
        /// <remarks>
        /// INFERRED: no capture shows a defeat in Incarnam. Sent to Astrub, a beginner beaten in his first
        /// fight was out of the celestial island with none of its quests done.
        /// </remarks>
        internal static (long Map, int Cell) SavePointOf(long characterId, long here = 0)
        {
            long map = Managers.SavedPositions.Of(characterId);
            if (map <= 0 || MapManager.GetMapInfo(map) == null)
                map = IsInIncarnam(here) && MapManager.GetMapInfo(IncarnamZaap) != null ? IncarnamZaap : CharacterCreationHandler.StartingMap;
            return (map, ZaapArrivalCell(map));
        }

        /// <summary>The zaap of Incarnam's village (waypoint 49), a map away from the Celestial Temple's door.</summary>
        internal const long IncarnamZaap = 154010371;

        private static bool IsInIncarnam(long map)
            => MapManager.GetMapInfo(map) is { } here && MapManager.GetMapInfo(IncarnamZaap) is { } zaap
               && Managers.Interactives.AreaOfSubArea(here.SubAreaId) is > 0 and var area
               && area == Managers.Interactives.AreaOfSubArea(zaap.SubAreaId);

        /// <summary>
        /// The cell beside a map's zaap one lands on: the first walkable of its neighbours in the
        /// order (0, -1), (1, 0), (-1, 0), (0, 1). The first two are measured -- four zaap
        /// arrivals and four defeats on (0, -1), the two arrivals at Bonta on (1, 0), where
        /// (0, -1) is not floor --, the last two are the order left.
        /// </summary>
        internal static int ZaapArrivalCell(long mapId)
        {
            var zaaps = Interactives.ZaapElements(mapId);
            if (zaaps.Count == 0) return MapManager.GetNearestWalkableCell(mapId, TeleportHandler.MapCentre);
            return CellBeside(mapId, zaaps[0].Cell);
        }

        /// <summary>
        /// The cell beside an element one lands on, in the measured order: (0, -1) and (1, 0) are the
        /// two cells in front of it, a row further down the screen, so whoever lands is drawn before
        /// the element and not hidden behind it; (-1, 0) and (0, 1), behind, only when neither in
        /// front is floor.
        /// </summary>
        internal static int CellBeside(long mapId, int anchor)
        {
            var (x, y) = MapGeometry.CellToPoint(anchor);
            foreach (var (dx, dy) in new[] { (0, -1), (1, 0), (-1, 0), (0, 1) })
            {
                int cell = MapGeometry.PointToCell(x + dx, y + dy);
                if (cell >= 0 && MapManager.IsCellWalkable(mapId, cell)) return cell;
            }
            return MapManager.GetNearestWalkableCell(mapId, anchor);
        }
    }
}
