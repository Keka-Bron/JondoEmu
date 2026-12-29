using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Combat;

namespace Jondo.Unity.World.Fights
{
    /// <summary>
    /// One fighter carrying another (effect 50) and letting go of him: the link, and the two states
    /// that go with it, each a row on its bearer.
    /// </summary>
    /// <remarks>
    /// The states are rows like any other: «pandawa-karcham» puts, right behind each "jwe 50", a 950
    /// of state 8 on the one lifted and one of state 3 on his carrier -- the lift's own effect and
    /// spell, a 2 of dispellable and no end --, and takes both off by number right behind the "jwe
    /// 51". The client learns the two states from those rows and from nothing else.
    /// </remarks>
    public static class CarryLink
    {
        /// <summary>Links the two and puts their states; the rows, in the order they are told.</summary>
        public static List<(Fighter Who, Buff Row)> PickUp(Fighter carrier, Fighter load, int spell, int grade,
                                                           int effectUid, int round, Func<int> nextNumber)
        {
            load.CarriedBy = carrier.Id;
            carrier.Carrying = load.Id;
            load.CellId = carrier.CellId;
            var rows = new List<(Fighter, Buff)>();
            foreach (var (who, state) in new[] { (load, EffectSupport.CarriedState), (carrier, EffectSupport.CarryingState) })
            {
                rows.Add((who, who.Buffs.Poner(new Buff
                {
                    EffectId = EffectSupport.AddState, EffectUid = effectUid, Estado = state, HechizoOrigen = spell,
                    NivelOrigen = grade, Quien = carrier.Id, Disparador = "I", EmpiezaEnRonda = round, CaducaEnRonda = -1,
                    MaxStacks = -1, Dispellable = Buffs.DispellableByDeath,
                }, nextNumber)));
                who.Buffs.PonerEstado(state);
            }
            return rows;
        }

        /// <summary>
        /// Unlinks the two and takes their states off, however they were put; the rows that went, in
        /// the order they are told. The one set down stays on his carrier's cell.
        /// </summary>
        public static List<(Fighter Who, Buff Row)> PutDown(Fighter carrier, Fighter load)
        {
            var gone = new List<(Fighter, Buff)>();
            if (load != null) load.CarriedBy = 0;
            if (carrier != null) carrier.Carrying = 0;
            foreach (var (who, state) in new[] { (load, EffectSupport.CarriedState), (carrier, EffectSupport.CarryingState) })
            {
                if (who == null) continue;
                foreach (var row in who.Buffs.Puestos.Where(b => b.Estado == state && b.EffectId == EffectSupport.AddState).ToList())
                    if (who.Buffs.QuitarFila(row)) gone.Add((who, row));
                who.Buffs.QuitarEstado(state);
            }
            return gone;
        }
    }
}
