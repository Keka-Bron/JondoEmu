using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Social;

/// <summary>A player says that another one is played by a machine: the staff that is there hears of it, and it stays in the log.</summary>
public sealed class ReportHandler(Population population, Action<string> log)
{
    public void AddTo(Dictionary<string, WakfuHandler> handlers) => handlers["PlayerReport"] = async (client, body) =>
    {
        long account = body.Long();
        string name = population.Everybody().FirstOrDefault(each => each.Account?.Id == account)?.Character?.Name ?? $"{account}";
        log($"account {client.Account?.Id} reports account {account}");
        foreach (WakfuConnection staff in population.Everybody().Where(each => each.Account?.Staff == true))
            await StaffCommands.SayAsync(staff, Texts.Reported(staff.Language, client.Character?.Name ?? "", name));
    };
}
