namespace Jondo.ModApi;

public interface IEquipmentFinishing
{
	bool IsWeapon(int gid);

	bool HasNeutralDamage(int gid);

	GeneratedEquipment Finish(GeneratedEquipment item, string? signature, bool hunting, int? damageEffect = null);
}
