using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The worn pet drawn beside its owner, or the pet mount drawn under its rider (content/dofus2/pet_looks.json). The
/// client drops a pet's own look when its map is too crowded and shows everybody as creatures.
/// </summary>
internal static class Dofus2PetLooks
{
    private const uint BesideOwner = 1, OnBack = 2;
    /// <summary>The seated body of a rider.</summary>
    private const uint RiderBones = 2;

    private readonly record struct Drawn(uint Bones, int Scale);

    private static readonly Lazy<(Dictionary<int, Drawn> Pets, Dictionary<int, Drawn> Mounts)> Looks = new(Load);

    /// <summary>Whether an item is a pet mount: worn as a pet, ridden as a mount.</summary>
    public static bool IsMount(int gid) => Looks.Value.Mounts.ContainsKey(gid);

    public static bool Has(int gid) => IsMount(gid) || Looks.Value.Pets.ContainsKey(gid);

    /// <summary>A character's look with what it wears in the pet's slot.</summary>
    public static EntityLook With(IEnumerable<Dofus2Item> inventory, EntityLook look)
    {
        if (inventory.FirstOrDefault(i => i.Position == Dofus2Mounts.PetPosition) is not { } worn) return look;
        if (Looks.Value.Mounts.TryGetValue(worn.Gid, out var mount))
        {
            look.BonesId = RiderBones;
            return new EntityLook
            {
                BonesId = mount.Bones, Scales = [mount.Scale],
                Subentities = [new SubEntity { BindingPointCategory = OnBack, SubEntityLook = look }],
            };
        }
        if (Looks.Value.Pets.TryGetValue(worn.Gid, out var pet))
            look.Subentities.Add(new SubEntity
                { BindingPointCategory = BesideOwner, SubEntityLook = new EntityLook { BonesId = pet.Bones, Scales = [pet.Scale] } });
        return look;
    }

    private static (Dictionary<int, Drawn>, Dictionary<int, Drawn>) Load()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/pet_looks.json")));
        Dictionary<int, Drawn> Of(params string[] parts) => parts.SelectMany(part => file.RootElement.GetProperty(part).EnumerateObject())
            .ToDictionary(e => int.Parse(e.Name), e => new Drawn(e.Value.GetProperty("bones").GetUInt32(), e.Value.GetProperty("scale").GetInt32()));
        return (Of("pets", "matched"), Of("mounts"));
    }
}
