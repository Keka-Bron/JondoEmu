namespace Jondo.ModApi;

public interface IPlayerNotices
{
	bool SendNotice(long characterId, string text);
}
