using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Hits a visible enemy, moving to a firing position if necessary.</summary>
public static class MonsterMind
{
    // A hard limit even if two different spells keep paying for each other.
    private const int MostCasts = 20;

    /// <summary>Does once each thing it can to whoever is after it, and goes as far from it as it gets.</summary>
    private static void Flee(Fight fight, Fighter self, Fighter enemy)
    {
        bool Chased() => !fight.Over && self.Present && enemy.Present && enemy.Team != self.Team
            && enemy.CarriedBy is null && enemy.Visible;
        foreach (FightSpell spell in self.Castable.ToList())
        {
            if (!Chased())
                return;
            if (self.Castable.Contains(spell))
                fight.Cast(self, spell, fight.NearestOf(enemy, self.Cell));
        }
        if (!Chased() || self.Has(FightProperty.DoesNotMove))
            return;
        if (Reachable(fight, self).MaxBy(step => Arena.Distance(step.Cell, enemy.Cell)) is { Previous: not null } away)
            WalkTo(fight, self, away);
    }

    private static void PlayBall(Fight fight, Fighter self, Fighter ball)
    {
        if (self == ball)
            return;
        bool Try(int id, Cell target) => self.Castable.FirstOrDefault(s => s.Id == id) is { } spell && fight.Cast(self, spell, target);
        bool receiver = self.Who.Breed is 2782 or 2791;
        if (receiver && Arena.Distance(self.Cell, ball.Cell) > self.MovementPoints)
            Try(4023, self.Cell);
        for (int step = 0; step < 3 && !fight.Over && self.Present; step++)
        {
            if (fight.BallHolder == self && (Try(4045, self.Cell) || Try(4044, ball.Cell)))
                return;
            if (fight.BallHolder?.Team != self.Team && Try(4026, ball.Cell))
                continue;
            var rival = fight.BallHolder is { } owner && owner.Team != self.Team ? owner
                : fight.Fighters.Where(f => f != ball && f.Team != self.Team && f.Present).MinBy(f => Arena.Distance(self.Cell, f.Cell));
            if (rival != null && Try(4024, rival.Cell))
                continue;
            Cell goal = fight.BallHolder == self ? new Cell(self.Team == 0 ? 8 : -8, 0, 0)
                : (!receiver || fight.BallHolder?.Team == self.Team) && rival != null ? rival.Cell : ball.Cell;
            if (Reachable(fight, self).MinBy(s => Arena.Distance(s.Cell, goal)) is not { Previous: not null } next || !WalkTo(fight, self, next))
                return;
        }
    }

    // Royal Tofu and Claud Sharpe share the native deck. Only the opening positions
    // decide whether the cry fires, even when a later move reaches the crowd.
    private static void RoyalTofu(Fight fight, Fighter self)
    {
        bool Enemy(Fighter f) => f.Team != self.Team && f.Present && f.Visible && f.CarriedBy is null;
        // In the state they come with (4414 of the client) the cry has been given already, as the turn began, and does not count as its one use.
        if (self.InState(4414) is null && fight.Fighters.Count(f => Enemy(f) && f.Who.Kind == ActorKind.Player && self.DistanceTo(f) <= 2) >= 2
            && self.Castable.FirstOrDefault(s => s.Id == 1155) is { } cry)
            fight.Cast(self, cry, self.Cell);

        bool moved = false;
        for (int i = 0; i < MostCasts && !fight.Over && self.Present; i++)
        {
            Fighter[] rivals = [.. fight.Fighters.Where(Enemy).OrderBy(self.DistanceTo)];
            if (rivals.Length == 0) return;
            Fighter nearest = rivals[0];
            if (!moved && self.DistanceTo(nearest) > 1 && self.MovementPoints > 0 && !self.Has(FightProperty.DoesNotMove))
            {
                moved = true;
                var step = Reachable(fight, self).MinBy(s => (nearest.DistanceTo(s.Cell), -s.Action, -s.Movement));
                if (step?.Previous != null && WalkTo(fight, self, step))
                    continue;
            }

            bool Try(int id) => self.Castable.FirstOrDefault(s => s.Id == id) is { } spell
                && rivals.Any(other => fight.Cast(self, spell, fight.NearestOf(other, self.Cell)));
            if (5L * self.Health <= 4L * self.MostHealth && Try(5786))
                continue;
            if (!Try(5791)) return;
        }
    }

    public static void Play(Fight fight, Fighter self)
    {
        self.HasWalkedLast = false;
        Act(fight, self);
        if (fight.Ball is not null)
            return;
        if (fight.Game is not { Flees: true })
            Settle(fight, self);
        fight.LookAtThem(self);
    }

    private static void Act(Fight fight, Fighter self)
    {
        if (fight.Ball is { } ball)
        {
            PlayBall(fight, self, ball);
            return;
        }
        // Flexington fires down the three lanes he was facing before choosing a target.
        if (self.Who is { Kind: ActorKind.Monster, Breed: 5400 } && self.Summoner is null)
        {
            if (self.Castable.FirstOrDefault(s => s.Id == 7683) is { } cannon)
                fight.Cast(self, cannon, self.Cell);
            // Deployment targets a free cell beside the farthest opponent, including summons.
            if (self.Present && !fight.Over && fight.Round >= 4 && fight.Round % 2 == 0
                && self.Castable.FirstOrDefault(s => s.Id == 7638) is { } deploy
                && fight.Fighters.Where(f => f.Team != self.Team && f.Present && f.Visible && f.CarriedBy is null)
                    .MaxBy(self.DistanceTo) is { } farthest)
            {
                foreach (var cell in fight.Arena.Nearest(farthest.Cell))
                    if (Arena.Distance(cell, farthest.Cell, farthest.Radius) <= 3
                        && fight.HasRoom(self, cell) && fight.Cast(self, deploy, cell))
                        break;
            }
        }
        // The vault glob has three vulnerable turns. Its own spell criterion
        // checks the shell's counter, so no separate AI timer is needed.
        if (self.Who is { Kind: ActorKind.Monster, Breed: 3170 }
            && self.Summoner is { Present: true, Who.Breed: 3121 } shell
            && self.Castable.FirstOrDefault(s => s.Id == 4473) is { } restore
            && fight.Cast(self, restore, shell.Cell))
            return;
        // Bilby Queen announces a sector for the next turn. Both spells cost
        // four AP and set up the other one, so only resolve the opening state.
        if (self.Who is { Kind: ActorKind.Monster, Breed: 2469 } && self.Summoner is null)
        {
            int sector = self.InState(2026) != null ? 3711 : self.InState(2025) != null ? 3670 : 0;
            if (sector != 0 && self.Castable.FirstOrDefault(s => s.Id == sector) is { } dance)
                fight.Cast(self, dance, self.Cell);
        }
        if (self.Who is { Kind: ActorKind.Monster, Breed: 1259 or 4101 } && self.Summoner is null
            && self.Castable.Any(s => s.Id == 5791))
        {
            RoyalTofu(fight, self);
            return;
        }
        // Linked Soul counts down on the carrier's turns. Prefer a skeleton
        // close to an opponent and never restart an existing countdown.
        if (self.Who is { Kind: ActorKind.Monster, Breed: 3216 } && self.Summoner is null
            && self.Castable.FirstOrDefault(s => s.Id == 4578) is { } link)
        {
            var enemiesInSight = fight.Fighters.Where(f => f.Team != self.Team && f.Present && f.Visible).ToArray();
            if (enemiesInSight.Length > 0 && fight.Fighters
                .Where(f => f != self && f.Team == self.Team && f.Present && f.CarriedBy is null
                    && f.Who.Kind == ActorKind.Monster && f.InState(3122) is null && fight.CanCast(self, link, self.Cell, f.Cell))
                .MinBy(f => enemiesInSight.Min(e => e.DistanceTo(f))) is { } carrier)
                fight.Cast(self, link, carrier.Cell);
        }
        // Edredon applies two states to other allies. Check its actual footprint
        // before spending the AP on a second Royal Peck or leaving the flock.
        if (self.Who is { Kind: ActorKind.Monster, Breed: 1187 } && self.Summoner is null
            && self.Castable.FirstOrDefault(s => s.Id == 1507) is { } quilt
            && quilt.Effects.FirstOrDefault() is { } aura && fight.CanCast(self, quilt, self.Cell, self.Cell)
            && new SpellRun(fight, quilt).ProjectedTargets(self, self.Cell, aura).Any(ally => ally.Present))
            fight.Cast(self, quilt, self.Cell);
        // Last Stand targets the caster but grants a team state. Reserve its AP
        // before selecting attacks, and let Cast enforce the four-turn cooldown.
        if (self.Who.Kind == ActorKind.Monster && self.Summoner is null && !IsTooSoon(self, LastRampart)
            && self.Castable.FirstOrDefault(s => s.Id == LastRampart) is { } shield)
            fight.Cast(self, shield, self.Cell);
        if (fight.DefendingMilo && self.Team == 0 && self.Who.Breed == 4152)
        {
            if (self.Castable.FirstOrDefault(spell => spell.Id == 5828) is { } work)
                fight.Cast(self, work, self.Cell);
            return;
        }
        if (fight.MayChooseArtifact(self))
        {
            // Search in movement order, keeping the attack budget and avoiding
            // paths that would walk over a different choice on the way.
            foreach (var step in Reachable(fight, self))
            {
                if (step.Previous == null || step.Action != self.ActionPoints || !fight.SafeArtifact(step.Cell))
                    continue;
                bool clear = true;
                for (Step? via = step.Previous; via?.Previous != null; via = via.Previous)
                    if (fight.Zones.Any(z => z.Covers(via.Cell)))
                    {
                        clear = false;
                        break;
                    }
                if (!clear)
                    continue;
                WalkTo(fight, self, step);
                break;
            }
        }
        bool moved = Obey(fight, self), away = self.Lasting.Exists(each => each.Effect.Action == EffectAction.OrderAboutSomebody && each.Value == EffectAction.KeepAway);
        bool withdraw = false;
        int left = MostCasts;
        while (left > 0 && !fight.Over && self.Alive && !self.Gone && !fight.IsCutShort)
        {
            // A blow can remove a target, swap teams or replace the caster's entire deck.
            Fighter[] enemies = [.. fight.Fighters.Where(other => other.Team != self.Team && other.Alive && !other.Gone
                && other.CarriedBy is null && other.Visible).OrderBy(self.DistanceTo)];
            if (enemies.Length == 0)
                return;
            if (fight.Game is { Flees: true })
            {
                Flee(fight, self, enemies[0]);
                return;
            }
            // The hideout guards follow players into the barrel rings, even the archer.
            if (!moved && fight.IsHideoutGuard(self))
            {
                moved = true;
                var nearest = enemies[0].Cell;
                if (Reachable(fight, self).MinBy(step => Arena.Distance(step.Cell, nearest)) is { Previous: not null } next
                    && WalkTo(fight, self, next))
                    continue;
            }
            // Recheck the flea ring after approaching, before spending AP on a bite.
            if (self.Who is { Kind: ActorKind.Monster, Breed: 1816 } && self.Summoner is null
                && self.Castable.FirstOrDefault(s => s.Id == 2784) is { } fleas
                && fleas.Effects.FirstOrDefault() is { } ring && fight.CanCast(self, fleas, self.Cell, self.Cell)
                && new SpellRun(fight, fleas).ProjectedTargets(self, self.Cell, ring).Any(f => f.Present && f.Visible)
                && fight.Cast(self, fleas, self.Cell))
            {
                left--;
                continue;
            }
            // The Shin Larva advances even when both spit spells are in range.
            // Its 3x3 body hits the outer ring, including the four diagonal corners.
            if (self.Who is { Kind: ActorKind.Monster, Breed: 2157 } && self.Summoner is null && !away
                && self.Castable.FirstOrDefault(s => s.Id == 3099) is { } stomp)
            {
                var run = new SpellRun(fight, stomp);
                int Hits(Cell at) => run.NetTargets(self, at, stomp.Effects);
                if (Hits(self.Cell) > 0)
                {
                    if (fight.Cast(self, stomp, self.Cell))
                    {
                        left--;
                        continue;
                    }
                }
                else if (!moved && self.MovementPoints > 0 && !self.Has(FightProperty.DoesNotMove))
                {
                    moved = true;
                    int Distance(Cell at) => enemies.Min(e => Arena.Distance(at, e.Cell, self.Radius + e.Radius));
                    var step = Reachable(fight, self, careful: true)
                        .MaxBy(s => (Hits(s.Cell), -Distance(s.Cell), s.Action, s.Movement));
                    if (step?.Previous != null && WalkTo(fight, self, step))
                        continue;
                }
            }
            var options = new Approaches();
            if (away && !moved && Farther(fight, self, enemies))
                (moved, options) = (true, new Approaches());
            if (fight.Over || !self.Present)
                return;
            if (Choose(fight, self, enemies, options) is { } shot)
            {
                var (target, spell) = shot;
                var before = (self.ActionPoints, self.MovementPoints, self.WakfuPoints);
                fight.CastChecked(self, spell, target);
                withdraw |= self.Who.Kind == ActorKind.Monster && (self.Who.Breed, spell.Id) is (4 or 5, 549) or (704 or 4092, 1434 or 1435);
                left--;
                // Reactions can refund the entire cost. Never repeat an unbounded cast for free.
                if (spell.PerTurn == 0 && spell.Cooldown == 0 && spell.PerTarget == 0
                    && self.ActionPoints >= before.ActionPoints && self.MovementPoints >= before.MovementPoints && self.WakfuPoints >= before.WakfuPoints)
                    return;
            }
            else
            {
                if (withdraw)
                {
                    if (self.MovementPoints > 0 && !self.Has(FightProperty.DoesNotMove))
                    {
                        // Flee the closest threat at the destination, not just the last target.
                        int Safety(Cell cell) => enemies.Min(enemy => enemy.DistanceTo(cell));
                        var step = Reachable(fight, self).MaxBy(s => (Safety(s.Cell), s.Movement));
                        if (step?.Previous != null && Safety(step.Cell) > Safety(self.Cell))
                            WalkTo(fight, self, step);
                    }
                    return;
                }
                if (moved || self.MovementPoints <= 0 || self.Has(FightProperty.DoesNotMove)
                    || !Reposition(fight, self, options, enemies, pursue: left == MostCasts))
                    return;
                moved = true;
            }
        }
    }

    /// <summary>What it has been told to do about a cell comes before anything else: it goes to it, or as far on the way as it can.</summary>
    private static bool Obey(Fight fight, Fighter self)
    {
        if (self.Lasting.FindLast(each => each.Effect.Action == EffectAction.OrderAboutCell && each.Value == EffectAction.GoThere)?.Goal is not { } goal || goal == self.Cell
            || self.MovementPoints <= 0 || self.Has(FightProperty.DoesNotMove) || fight.Arena.Way(self.Cell, cell => cell == goal, cell => cell != goal && !fight.HasRoom(self, cell)) is not { Count: > 1 } way)
            return false;
        for (int steps = Math.Min(way.Count, self.MovementPoints + 1); steps > 1; steps--)
            if (fight.HasRoom(self, way[steps - 1]))
                return fight.Walk(self, [.. way.Take(steps)]);
        return false;
    }

    /// <summary>To the cell in reach that is farthest from the nearest of its enemies, when that is farther than where it is.</summary>
    private static bool Farther(Fight fight, Fighter self, Fighter[] enemies)
    {
        if (self.MovementPoints <= 0 || self.Has(FightProperty.DoesNotMove))
            return false;
        int From(Cell cell) => enemies.Min(enemy => enemy.DistanceTo(cell));
        return Reachable(fight, self, careful: true).MaxBy(step => From(step.Cell)) is { Previous: not null } best && From(best.Cell) > From(self.Cell) && WalkTo(fight, self, best);
    }

    private sealed class Approaches
    {
        public List<(Cell Target, FightSpell Spell)> Attacks { get; } = [];
        public List<(Cell Target, FightSpell Spell)> Support { get; } = [];
    }

    private static (Cell Target, FightSpell Spell)? Choose(Fight fight, Fighter self, Fighter[] enemies, Approaches options)
    {
        if (self.Has(FightProperty.CannotCast))
            return null;
        bool tactical = self.Who.Client?.IsSimulated == true;
        if (tactical && Rescue(fight, self) is { } rescue)
            return rescue;
        if (Prepare(fight, self, enemies) is { } first)
            return first;
        (Cell, FightSpell)? best = null;
        double score = 0;
        Cell Aim(Fighter other) => fight.NearestOf(other, self.Cell);
        foreach (FightSpell known in self.Castable)
        {
            if (known.Id == 7638 && self.Who is { Kind: ActorKind.Monster, Breed: 5400 } && self.Summoner is null)
                continue;
            if (known.Others.Count == 0 && (!Limited(known) || known.PerTarget == 0 && !self.HasLeft(known, self.Cell)))
                continue;
            // A group on the caster can strike its neighbours. Its centre stays on
            // the caster even when the spell requires selecting an enemy in reach.
            SpellEffect[] bursts = known.Hurts ? [] : [.. CasterBlows(known)];
            if (!known.Hurts && bursts.Length == 0)
                continue;
            // Only project direct, unconditional hits. For scripted attacks, keep the nearest legal target.
            SpellEffect[] blows = [.. known.Effects.Where(e => e.DamageElement is not null && e.Targets.HasFlag(EffectTargets.InArea)
                && !e.Waits && e.Criterion.Length == 0 && e.IsAt(known.Level))];
            if (blows.Length == 0)
                blows = [.. known.Effects.Where(effect => StrikesAround(known, effect))];
            bool area = blows.Any(e => e.Area != AreaShape.Point);
            bool deterministic = Predictable(known);
            bool ground = area && deterministic && (known.OnFreeCellOnly || known.Criterion.Contains("IsTargetCellFree", StringComparison.OrdinalIgnoreCase));
            bool point = !area && blows.Length > 0 && blows.Length == known.Effects.Count;
            IEnumerable<Fighter> ordered = area || bursts.Length > 0 ? enemies.Append(self) : enemies;
            if (point && deterministic)
                ordered = enemies.OrderByDescending(other => (long)other.Health + other.Armor <= known.Power);
            IEnumerable<Cell> targets = ordered.Select(Aim);
            if (ground)
                targets = targets.Concat(fight.Arena.Nearest(self.Cell).Where(fight.IsFree));
            else if (area && deterministic && enemies.Length > 1 && known.PerTarget == 0
                && blows.All(hit => hit.Targets.HasFlag(EffectTargets.Enemies)))
                targets = targets.Concat(enemies.SelectMany(enemy => fight.Arena.Around(enemy.Cell)).Distinct().Where(fight.IsFree));
            foreach (Cell cell in targets)
            {
                var spell = fight.ResolveCast(self, known, cell);
                if (!Limited(spell) || !fight.CanPay(self, spell, cell))
                    continue;
                if (point && new SpellRun(fight, spell).NetTargets(self, cell, blows) <= 0)
                    continue;
                int burst = 0;
                if (bursts.Length > 0)
                {
                    // CastChecked turns before executing the group, except on a self cast.
                    int facing = cell == self.Cell ? self.Direction : Fight.Towards(self.Cell, cell);
                    var run = new SpellRun(fight, known);
                    burst = bursts.Sum(hit => run.NetTargets(self, self.Cell, [hit], facing)
                        * FightSpells.PowerOf(hit, known.Level, known.Inside));
                    if (burst <= 0)
                        continue;
                }
                if (!fight.InReach(self, spell, self.Cell, cell))
                {
                    if (!ground && cell != self.Cell && spell.MovementCost < self.MovementPoints && fight.StandingAt(cell) is not null)
                        options.Attacks.Add((cell, spell));
                    continue;
                }
                int hits = area ? new SpellRun(fight, spell).NetTargets(self, cell, blows) : 1;
                if (hits <= 0 || !fight.MeetsCondition(self, spell, cell))
                    continue;
                double value = hits * (double)(spell.Power + burst) / (spell.Cost + 1.0);
                if (tactical)
                {
                    if (area && blows.Any(hit => new SpellRun(fight, spell).ProjectedTargets(self, cell, hit)
                        .Any(victim => victim.Team == self.Team))) continue;
                    var victim = enemies.FirstOrDefault(e => Aim(e) == cell);
                    int left = self.ActionPoints - spell.Cost;
                    bool strands = left > 0 && !self.Castable.Any(s => s.Hurts && s.Cost > 0 && s.Cost <= left);
                    value = TacticalValue(value, spell, victim, strands);
                }
                if (value > score)
                    (best, score) = ((cell, spell), value);
                if (!tactical && bursts.Length == 0 && (!area || hits == enemies.Length && known.Others.Count == 0))
                    break;
            }
        }
        var leader = self.Summoner ?? self;
        if (best is null && leader.Summoner is null && leader.Who.Breed > 0 && fight.Against?.Area.Boss == leader.Who.Breed)
        {
            foreach (FightSpell known in self.Castable.Where(spell => !spell.Hurts))
                foreach (Fighter enemy in enemies)
                {
                    if (self != leader && known.Effects is not [{ Action: EffectAction.GroupByState }])
                        continue;
                    // Cast variants change cost and reach, not the effects. Leave
                    // support spells for Assist without rolling their variants here.
                    if (!new SpellRun(fight, known).CanAffect(self, enemy))
                        continue;
                    Cell aim = Aim(enemy);
                    var spell = fight.ResolveCast(self, known, aim);
                    if (!Limited(spell) || !fight.CanPay(self, spell, aim))
                        continue;
                    if (!fight.InReach(self, spell, self.Cell, aim))
                    {
                        if (spell.MovementCost < self.MovementPoints && spell.Criterion.Length == 0 && known.Others.Count == 0)
                            options.Attacks.Add((aim, spell));
                        continue;
                    }
                    if (fight.MeetsCondition(self, spell, aim))
                        return (aim, spell);
                }
        }
        return best ?? Assist(fight, self, enemies, options);
    }

    internal static double TacticalValue(double value, FightSpell spell, Fighter? victim, bool strands)
    {
        if (victim != null)
        {
            long remaining = (long)victim.Health + victim.Armor;
            value *= 1 + 0.6 * (1 - Math.Min(1, (double)remaining / Math.Max(1, victim.MostHealth)));
            if (remaining <= spell.Power) value *= 3;
        }
        return value * (strands ? 0.78 : 1) / (1 + 0.12 * spell.WakfuCost);
    }

    private static (Cell, FightSpell)? Rescue(Fight fight, Fighter self)
    {
        foreach (var ally in fight.Fighters.Where(f => f.Team == self.Team && f.Present && f.CarriedBy == null
            && (long)f.Health * 3 < f.MostHealth).OrderBy(f => (double)f.Health / f.MostHealth))
        {
            foreach (var spell in self.Castable.Where(s => !s.Hurts && s.Cost > 0)
                .OrderByDescending(s => s.Effects.Any(e => EffectAction.HealElement(e.Action) != null)))
            {
                if (spell.Effects is not [var effect] || effect.Waits || effect.Critical || !effect.IsAt(spell.Level)
                    || effect.Area != AreaShape.Point || effect.Values.Count == 0 || effect.Values[0].Rounded(spell.Level) <= 0
                    || EffectAction.HealElement(effect.Action) == null && (effect.Action is not (EffectAction.ArmorGain or EffectAction.ArmorGift) || ally.Armor > 0))
                    continue;
                var run = new SpellRun(fight, spell);
                if (fight.CanCast(self, spell, self.Cell, ally.Cell) && run.NeedsSupport(self, ally, effect)
                    && run.ProjectedTargets(self, ally.Cell, effect).SequenceEqual([ally]))
                    return (ally.Cell, spell);
            }
        }
        return null;
    }

    private const int LastRampart = 5781;

    /// <summary>
    /// Whether a spell is still kept for later. The Last Rampart comes with the fury of the royal Gobballs, which the client gives them at half of their health or
    /// less (state 4404); without this they opened the fight with it, as with anything else they only have now and then.
    /// </summary>
    // Chuchoku's state 7624 casts 3089 at TurnEnding every third round (342418/342419).
    // Choosing it as an opening move spends its five-turn cooldown before that trigger.
    private static bool IsTooSoon(Fighter self, int spell) => spell switch
    {
        LastRampart => 2L * self.Health > self.MostHealth,
        3089 => self.Who.Breed == 2100 && self.InState(7624) is not null,
        _ => false,
    };

    /// <summary>How many turns a spell takes to be ready again for a boss to have it for the moments of its fight, and not for every turn.</summary>
    private const int Long = 3;

    /// <summary>
    /// Ours: a boss begins with what it only has now and then and is no blow, when it has whom or where to do it. Going by the harm alone, Vampyro spent all he had in his
    /// two dearest blows of each turn, and never blinded anybody, called his ghouls or took somebody to his platform, which is what players tell of his first turn.
    /// </summary>
    private static (Cell, FightSpell)? Prepare(Fight fight, Fighter self, Fighter[] enemies)
    {
        if (self.Summoner is not null || self.Who.Breed <= 0 || fight.Against?.Area.Boss != self.Who.Breed)
            return null;
        foreach (FightSpell known in self.Castable.Where(spell => !spell.Hurts && (spell.Cooldown >= Long || spell.Cooldown == -1) && self.HasLeft(spell, self.Cell) && !Slays(spell) && !IsTooSoon(self, spell.Id)))
        {
            IEnumerable<Cell> aims = known.OnFreeCellOnly ? fight.Arena.Nearest(enemies[0].Cell).Where(fight.IsFree) : enemies.Select(enemy => fight.NearestOf(enemy, self.Cell)).Prepend(self.Cell);
            foreach (Cell aim in aims)
            {
                FightSpell spell = fight.ResolveCast(self, known, aim);
                if (fight.CanCast(self, spell, self.Cell, aim) && new SpellRun(fight, spell).FindsSomebody(self, aim))
                    return (aim, spell);
            }
        }

        return null;
    }

    // Reserve fallback actions for explicit single effects. Composite spells may
    // spend a state or consume a creature as part of a scripted sequence.
    private static (Cell, FightSpell)? Assist(Fight fight, Fighter self, Fighter[] enemies, Approaches options)
    {
        foreach (var known in self.Castable)
        {
            if (known.Hurts || known.Effects is not [var effect] || effect.Waits || effect.Critical
                || !effect.IsAt(known.Level) || effect.Criterion.Contains("GetRandomNumber", StringComparison.OrdinalIgnoreCase)
                || effect.Values.Count == 0 || effect.Values[0].Rounded(known.Level) <= 0)
                continue;
            if (effect.Action == EffectAction.Summon)
            {
                if (self.Summoner is null && Reinforce(fight, self, enemies[0], known, effect) is { } call)
                    return call;
                continue;
            }
            if (!effect.Targets.HasFlag(EffectTargets.InArea)
                && !effect.Targets.HasFlag(EffectTargets.Caster) && effect.Targets != EffectTargets.Anybody)
                continue;
            bool drain = effect.Action is EffectAction.ActionPointsLoss or EffectAction.MovementPointsLoss or EffectAction.WakfuPointsLoss;
            bool heal = EffectAction.HealElement(effect.Action) is not null;
            if (!drain && !heal && effect.Action is not (EffectAction.ArmorGift or EffectAction.ArmorGain or EffectAction.WakfuPointsGain))
                continue;
            var targets = drain ? enemies.AsEnumerable() : fight.Fighters
                .Where(ally => ally.Team == self.Team && ally.Alive && !ally.Gone && ally.CarriedBy is null)
                .OrderBy(ally => (double)ally.Health / ally.MostHealth);
            var run = new SpellRun(fight, known);
            bool predictable = Predictable(known);
            bool selfOnly = (effect.Targets & ~EffectTargets.EvenHidden) == EffectTargets.Caster;
            if (!selfOnly && effect.Area != AreaShape.Point)
            {
                if (effect.Area is not (AreaShape.Circle or AreaShape.Ring or AreaShape.Cross or AreaShape.CrossRing)
                    || effect.Area == AreaShape.Cross && effect.AreaSize.Count != 1
                    || !predictable)
                    continue;
                var centres = targets.Select(target => target.Cell).Append(self.Cell);
                if (known.MaxRange > 0 || known.RangeCanGrow || known.Others.Any(other => other.Cast.MaxRange > 0 || other.Cast.RangeCanGrow))
                    centres = centres.Concat(targets.SelectMany(target => fight.Arena.Around(target.Cell)).Where(fight.IsFree));
                (Cell, FightSpell)? best = null;
                int helped = 0;
                foreach (var cell in centres.Distinct())
                {
                    var resolved = fight.ResolveCast(self, known, cell);
                    if (!Limited(resolved) || !fight.CanCast(self, resolved, self.Cell, cell))
                        continue;
                    var affected = run.ProjectedTargets(self, cell, effect).ToList();
                    // The centre need not benefit from the cast. Check the actual
                    // recipients, including the target cap, before choosing it.
                    if (affected.Any(target => drain ? target.Team == self.Team : target.Team != self.Team))
                        continue;
                    int count = affected.Count(target => target.Present && (!drain || target.Visible) && run.NeedsSupport(self, target, effect));
                    if (count > helped)
                        (helped, best) = (count, (cell, resolved));
                }
                if (best is { } aim)
                    return aim;
                continue;
            }
            foreach (var target in targets)
            {
                if (!run.NeedsSupport(self, target, effect) || !run.CanSelect(self, target, effect))
                    continue;
                // Do not sample variants while planning a walk. A random choice
                // only matters when some version is usable from this position.
                bool Usable(FightSpell candidate) => Limited(candidate) && fight.CanPay(self, candidate, target.Cell)
                    && fight.InReach(self, candidate, self.Cell, target.Cell);
                if (!predictable && !Usable(known) && !known.Others.Any(other => Usable(other.Cast)))
                    continue;
                var spell = fight.ResolveCast(self, known, target.Cell);
                if (!Limited(spell) || !fight.CanPay(self, spell, target.Cell))
                    continue;
                if (!fight.InReach(self, spell, self.Cell, target.Cell))
                {
                    if (!drain && target != self && spell.MovementCost < self.MovementPoints
                        && predictable
                        && fight.MeetsCondition(self, spell, target.Cell))
                        options.Support.Add((target.Cell, spell));
                    continue;
                }
                if (fight.MeetsCondition(self, spell, target.Cell))
                    return (target.Cell, spell);
            }
        }
        return null;
    }

    private static (Cell, FightSpell)? Reinforce(Fight fight, Fighter self, Fighter enemy, FightSpell known, SpellEffect effect)
    {
        int breed = effect.Values[0].Rounded(known.Level);
        if (!known.OnFreeCellOnly || known.PerTurn == 0 && known.Cooldown == 0 || known.Others.Count != 0
            || known.Criterion.Contains("GetRandomNumber", StringComparison.OrdinalIgnoreCase) || effect.Criterion.Length != 0
            || effect.Values.Count > 4 && effect.Values[4].Rounded(known.Level) is >= 0 and <= 1 and var side && fight.NumberOf(side) != self.Team
            || fight.Fighters.Any(other => other.Summoner == self && other.Who.Breed == breed && other.Present)
            || !self.HasLeft(known, self.Cell))
            return null;
        // Tofone lays her egg away from combat. Other summoners still reinforce the front.
        IEnumerable<Cell> cells = fight.Arena.Nearest(enemy.Cell);
        if (self.Who.Breed == 5 && known.Id == 1152)
        {
            var threats = fight.Fighters.Where(f => f.Team != self.Team && f.Present && f.Visible && f.CarriedBy is null).ToArray();
            if (threats.Length > 0)
                cells = cells.Where(fight.IsFree).OrderByDescending(c => threats.Min(f => f.DistanceTo(c)));
        }
        foreach (var cell in cells)
            if (fight.CanCast(self, known, self.Cell, cell))
                return new SpellRun(fight, known).SummonedBy(self, effect) is not null ? (cell, known) : null;
        return null;
    }

    /// <summary>Whether a spell does away with somebody at once, whatever its health: Viktoria-Franka Enstein took the first player of all so, before it had played.</summary>
    private static bool Slays(FightSpell spell) => spell.Effects.Any(effect => Kills(spell, effect, 4));

    private static bool Kills(FightSpell spell, SpellEffect effect, int depth) =>
        effect.Action is EffectAction.Kill or EffectAction.KnockOut || depth > 0 && spell.Inside(effect).Any(inner => Kills(spell, inner, depth - 1));

    /// <summary>
    /// Whether an effect of a spell that goes on oneself alone gathers a blow for all those around: it has the area, and the blow inside has none. The Ancestral Crackler
    /// only has its Monolith Hit so, and as nobody else can be aimed at with it, it did nothing but walk.
    /// </summary>
    private static bool StrikesAround(FightSpell spell, SpellEffect effect) =>
        spell is { MinRange: 0, MaxRange: 0, RangeCanGrow: false } && effect.Area is not (AreaShape.Point or AreaShape.Nothing)
        && (EffectAction.Gathers(effect.Action) || effect.Action == EffectAction.OneAfterAnother) && effect.Targets.HasFlag(EffectTargets.InArea)
        && !effect.Waits && !effect.Critical && effect.Criterion.Length == 0 && effect.IsAt(spell.Level)
        && spell.Inside(effect).Any(blow => blow.DamageElement is not null && !blow.Waits && blow.Criterion.Length == 0 && blow.IsAt(spell.Level));

    private static IEnumerable<SpellEffect> CasterBlows(FightSpell spell)
    {
        foreach (var group in spell.Effects)
        {
            if (group.Action != EffectAction.Group || (group.Targets & ~EffectTargets.EvenHidden) != EffectTargets.Caster
                || group.Waits || group.Criterion.Length != 0 || !group.IsAt(spell.Level))
                continue;
            foreach (var hit in spell.Inside(group))
                if (hit.DamageElement is not null && hit.Area != AreaShape.Point && hit.Targets.HasFlag(EffectTargets.InArea)
                    && !hit.Waits && hit.Criterion.Length == 0 && hit.IsAt(spell.Level))
                    yield return hit;
        }
    }

    private static bool Predictable(FightSpell spell) =>
        !spell.Criterion.Contains("GetRandomNumber", StringComparison.OrdinalIgnoreCase)
        && !spell.Others.Any(other => other.Criterion.Contains("GetRandomNumber", StringComparison.OrdinalIgnoreCase));

    private static bool Limited(FightSpell spell) =>
        spell.Cost > 0 || spell.MovementCost > 0 || spell.WakfuCost > 0 || spell.PerTurn > 0 || spell.PerTarget > 0 || spell.Cooldown != 0;

    private sealed record Step(Cell Cell, int Action, int Movement, Step? Previous);

    // At range zero the target travels with the caster. Only project
    // unconditional blows that cannot hit the caster at its old position.
    private static bool SelfBurst(FightSpell spell) =>
        spell is { MinRange: 0, MaxRange: 0, RangeCanGrow: false, Others.Count: 0, Criterion.Length: 0 }
        && spell.Hurts && Limited(spell) && spell.Effects is [var hit] && (hit.DamageElement is not null || StrikesAround(spell, hit))
        && hit.IsAt(spell.Level) && !hit.Waits && !hit.Critical && hit.Criterion.Length == 0 && hit.Chance.At(spell.Level) >= 100
        && hit.Targets.HasFlag(EffectTargets.InArea) && (hit.Targets & (EffectTargets.Enemies | EffectTargets.NotCaster)) != 0
        && hit.Area is not (AreaShape.Point or AreaShape.Nothing);

    private static bool Directional(SpellEffect hit) =>
        hit.Area is not (AreaShape.Circle or AreaShape.Ring or AreaShape.CrossRing or AreaShape.DiagonalCross)
        && !(hit.Area == AreaShape.Cross && hit.AreaSize.Count == 1);

    // Visit positions in order of movement cost, including lock.
    /// <param name="careful">It goes over nothing it keeps off, unless it is on something of the kind already.</param>
    private static IEnumerable<Step> Reachable(Fight fight, Fighter self, bool keepFacings = false, bool careful = false)
    {
        careful &= !KeepsOff(fight, self, self.Cell);
        Dictionary<Cell, int> actionLeft = [];
        PriorityQueue<Step, (int, int)> open = new();
        open.Enqueue(new Step(self.Cell, self.ActionPoints, self.MovementPoints, null), (0, 0));
        while (open.TryDequeue(out var here, out _))
        {
            // Earlier visits had at least as many MP. Keep a second path only if it saves AP.
            if (actionLeft.TryGetValue(here.Cell, out int seen) && seen >= here.Action)
            {
                // Another last step may turn a self cast. It cannot improve a later step.
                if (keepFacings)
                    yield return here;
                continue;
            }
            actionLeft[here.Cell] = here.Action;
            yield return here;
            if (here.Movement == 0)
                continue;
            var loss = fight.LossAt(self, here.Cell);
            int ap = here.Action - loss.Action, mp = here.Movement - 1 - loss.Movement;
            if (ap < 0 || mp < 0)
                continue;
            foreach (Cell next in fight.Arena.Around(here.Cell))
                if (fight.HasRoom(self, next) && !(careful && KeepsOff(fight, self, next)) && (!self.Has(FightProperty.OnlyOnRails) || fight.HasRails(self, next)) && (!actionLeft.TryGetValue(next, out int left) || left < ap))
                    open.Enqueue(new Step(next, ap, mp, here), (-mp, -ap));
        }
    }

    /// <summary>Whether there is something on the ground where it would be that it keeps off.</summary>
    private static bool KeepsOff(Fight fight, Fighter self, Cell cell) =>
        fight.Zones.Any(zone => zone.Touches(self, cell) && zone.IsKeptOffBy(self, red: fight.NumberOf(self.Team) == 0));

    /// <summary>With what is left of its movement it ends its turn on something of the ground that is made for that, or off what it keeps off.</summary>
    private static void Settle(Fight fight, Fighter self)
    {
        if (fight.Over || !self.Present || self.MovementPoints <= 0 || self.Has(FightProperty.DoesNotMove))
            return;
        bool Good(Cell cell) => fight.Zones.Any(zone => zone.Touches(self, cell) && zone.IsSoughtBy(self));
        bool off = KeepsOff(fight, self, self.Cell), any = fight.Zones.Any(zone => zone.IsSoughtBy(self));
        if (!off && (!any || Good(self.Cell)))
            return;
        Step[] steps = [.. Reachable(fight, self, careful: true).Where(step => !KeepsOff(fight, self, step.Cell))];
        if ((any ? steps.FirstOrDefault(step => Good(step.Cell)) : null) is { } sought)
            WalkTo(fight, self, sought);
        else if (off && steps.FirstOrDefault() is { Previous: not null } out_)
            WalkTo(fight, self, out_);
    }

    private static bool WalkTo(Fight fight, Fighter self, Step destination)
    {
        List<Cell> path = [];
        for (Step? step = destination; step is not null; step = step.Previous)
            path.Add(step.Cell);
        path.Reverse();
        return fight.Walk(self, path);
    }

    // Reuse the resolved costs for planning. Reconsider them after the actual walk and its triggers.
    private static bool Reposition(Fight fight, Fighter self, Approaches plans, Fighter[] enemies, bool pursue)
    {
        var options = plans.Attacks;
        // If every target is inside minimum range, closing in can strand a ranged
        // monster in melee. Keep a partial retreat in case no shot is possible yet.
        Cell nearest = fight.NearestOf(enemies[0], self.Cell);
        bool retreat = pursue && options.Any(o => o.Target == nearest) && options.All(o => o.Spell.Criterion.Length == 0
            && Arena.Distance(self.Cell, o.Target) < o.Spell.MinRange);
        Step? fallback = null;
        int distance = Arena.Distance(self.Cell, nearest);
        var bursts = self.Castable.Where(spell => SelfBurst(spell) && fight.CanPay(self, spell, self.Cell))
            .Select(spell => new SpellRun(fight, spell)).ToArray();
        Step? centre = null, support = null;
        bool keepFacings = bursts.Any(run => Directional(run.Spell.Effects[0]));
        int bestHits = 0;
        // What it keeps off it goes over only when there is nothing it can do otherwise; the edge is never the way to anywhere.
        bool Useful(Step step) => step.Previous is not null && options.Concat(plans.Support).Any(o => o.Spell.Cost <= step.Action && o.Spell.MovementCost <= step.Movement && fight.InReach(self, o.Spell, step.Cell, o.Target));
        bool careful = fight.Zones.Any(zone => zone.IsKeptOffBy(self, fight.NumberOf(self.Team) == 0)) && (bursts.Length > 0 || options.Count + plans.Support.Count == 0 || Reachable(fight, self, careful: true).Any(Useful) || !Reachable(fight, self).Any(Useful));
        foreach (Step here in options.Count > 0 || bursts.Length > 0 || plans.Support.Count > 0 ? Reachable(fight, self, keepFacings, careful) : [])
        {
            bool CanReach((Cell Target, FightSpell Spell) o) => o.Spell.Cost <= here.Action && o.Spell.MovementCost <= here.Movement
                && fight.InReach(self, o.Spell, here.Cell, o.Target);
            if (here.Previous is not null && options.Any(CanReach))
                return WalkTo(fight, self, here);
            // Save the cheapest support move while looking for an attack this turn.
            if (here.Previous is not null && support is null && plans.Support.Any(CanReach))
            {
                if (options.Count == 0 && bursts.Length == 0)
                    return WalkTo(fight, self, here);
                support = here;
            }
            if (here.Previous is not null)
                foreach (var run in bursts)
                {
                    if (run.Spell.Cost > here.Action || run.Spell.MovementCost > here.Movement)
                        continue;
                    int hits = run.NetTargets(self, here.Cell, run.Spell.Effects, Fight.Towards(here.Previous.Cell, here.Cell));
                    if (hits > bestHits)
                        (centre, bestHits) = (here, hits);
                    if (hits == enemies.Length)
                        return WalkTo(fight, self, here);
                }
            if (retreat && Arena.Distance(here.Cell, nearest) > distance
                && options.Any(o => o.Target == nearest && Arena.Distance(here.Cell, o.Target) < o.Spell.MinRange
                    && o.Spell.IsAligned(here.Cell, o.Target)))
                (fallback, distance) = (here, Arena.Distance(here.Cell, nearest));
        }

        if (centre is not null)
            return WalkTo(fight, self, centre);
        if (support is not null)
            return WalkTo(fight, self, support);
        if (!pursue)
            return false;
        if (retreat)
            return fallback is not null && WalkTo(fight, self, fallback);
        foreach (var enemy in enemies)
        {
            // As far as beside it: from edge to edge, when one of the two is big.
            bool Beside(Cell cell) => Arena.Distance(cell, enemy.Cell, self.Radius + enemy.Radius) <= 1
                && (self.Radius + enemy.Radius > 0 || fight.Arena.Around(cell).Contains(enemy.Cell));
            var way = fight.Arena.Way(self.Cell, Beside, cell => !fight.HasRoom(self, cell) || KeepsOff(fight, self, cell)) ?? fight.Arena.Way(self.Cell, Beside, cell => !fight.HasRoom(self, cell));
            if (way is not null)
                return way.Count > 1 && fight.Walk(self, way);
        }
        return false;
    }
}
