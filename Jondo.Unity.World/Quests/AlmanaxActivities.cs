namespace Jondo.Unity.World.Quests
{
    /// <summary>The ten activities replayable immediately on their Almanax event day.
    /// Their native dialogues offer another run, although the exported repeatLimit is one.
    /// Date, level and alignment remain the individual quests' own start criteria.</summary>
    public static class AlmanaxActivities
    {
        public static bool RepeatsDuringEvent(int quest)
            => quest is 1062 or 1063 or 1064 or 1195 or 1196
                     or 1266 or 1267 or 1419 or 1421 or 1422;
    }
}
