using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>A mount as an item: its certificate, which carries the mount's id.</summary>
internal static class Dofus2MountItems
{
    /// <summary>The certificate's effects: the mount, its owner's name and its own.</summary>
    public const int MountEffect = 995, OwnerEffect = 996, NameEffect = 997, InvalidEffect = 994, ValidityEffect = 998;

    /// <summary>An item's effect as the client reads it.</summary>
    public static IEnumerable<ObjectEffect> Describe(int effectId, int value)
    {
        if (effectId != MountEffect)
        {
            yield return new ObjectEffectInteger { ActionId = (uint)effectId, Value = (uint)Math.Max(0, value) };
            yield break;
        }
        if (Dofus2MountStore.Get(value) is not { } mount || Dofus2MountRules.HasEscaped(mount, DateTime.UtcNow))
        {
            yield return new ObjectEffectInteger { ActionId = InvalidEffect, Value = 0 };
            yield break;
        }
        yield return new ObjectEffectMount
        {
            ActionId = MountEffect, MountId = (uint)mount.Id, ModelId = (uint)mount.Model,
            Date = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
        yield return new ObjectEffectString { ActionId = OwnerEffect, Value = mount.Sheet.OwnerName };
        if (mount.Sheet.Name.Length > 0) yield return new ObjectEffectString { ActionId = NameEffect, Value = mount.Sheet.Name };
        if (Dofus2MountRules.LeftInCertificate(mount, DateTime.UtcNow) is { } left)
            yield return new ObjectEffectDuration { ActionId = ValidityEffect, Days = (uint)left.Days, Hours = (uint)left.Hours, Minutes = (uint)left.Minutes };
    }

    /// <summary>The mount of a certificate, 0 when it has none yet.</summary>
    public static int MountIdOf(Dofus2Item item) => item.Effects.FirstOrDefault(e => e.EffectId == MountEffect).Value;

    /// <summary>Gives a new certificate its mount; any other item is left as it is. In a stack, each gets its own when used.</summary>
    public static void Fill(long character, int gid, List<(int EffectId, int Value)> effects)
    {
        if (Dofus2EstateData.MountOfCertificate(gid) <= 0) return;
        effects.Add((MountEffect, (int)CreateFor(character, gid).Id));
    }

    /// <summary>The mount a certificate nobody bred stands for: grown up, at level 1.</summary>
    public static Dofus2Mount CreateFor(long character, int gid, bool wild = false)
    {
        int model = Dofus2EstateData.MountOfCertificate(gid);
        var sheet = NewSheet(model, DatabaseManager.GetCharacterById(character)?.Name ?? "", Random.Shared);
        sheet.Maturity = Dofus2MountRules.AdultAt(model);
        sheet.Wild = wild;
        return Dofus2MountStore.Create(model, character, MountPlace.Certificate, sheet);
    }

    /// <summary>
    /// What a line of text calls a mount: its name, or its kind's while nobody has named it. The windows get the empty
    /// name as it is and write their own «no name» in the player's language.
    /// </summary>
    public static string NameOf(Dofus2Mount mount) =>
        mount.Sheet.Name.Length > 0 ? mount.Sheet.Name : Dofus2EstateData.Mounts.GetValueOrDefault(mount.Model)?.Name ?? "";

    public static MountSheet NewSheet(int model, string owner, Random dice) => new()
    {
        Name = "", OwnerName = owner, Female = dice.Next(2) == 0,
        Energy = Dofus2MountRules.EnergyMax(1), Serenity = dice.Next(-500, 501), RestedAt = DateTime.UtcNow,
    };

    /// <summary>The certificate of a mount, to put in a bag.</summary>
    public static Dofus2Item CertificateOf(Dofus2Mount mount) => new()
    {
        Gid = Dofus2EstateData.Mounts.GetValueOrDefault(mount.Model) is not { } kind ? 0 : mount.Sheet.Wild && kind.WildCertificate > 0 ? kind.WildCertificate : kind.Certificate,
        Quantity = 1, Effects = [(MountEffect, (int)mount.Id)],
    };
}
