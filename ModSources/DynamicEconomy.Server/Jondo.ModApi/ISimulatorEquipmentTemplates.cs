namespace Jondo.ModApi;

public interface ISimulatorEquipmentTemplates
{
	SimulatorTemplate GetSimulatorTemplate(int gid);

	GeneratedEquipment PrepareNaturalEquipment(int gid, int seed);
}
