using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Protocol.Wire;

namespace Jondo.Unity.Server.Network;

internal sealed record RejectedRequest(string Profile, string Alias, int? Uid, string? Request,
    string Reason, Guid SessionId, long AccountId, long CharacterId, long MapId, string Action);

/// <summary>Metadata only: never copy credentials, chat text or raw request bodies into the journal.</summary>
internal static class RequestDiagnostics
{
    internal static RejectedRequest Describe(GameSession session, byte[] payload, GameFrame? frame, string reason)
    {
        var envelope = Envelope.Read(payload);
        int? uid = frame?.Uid;
        // All supported game profiles use request root 2, UID 1 and Any 2.
        // Retain zero and signed UIDs even when semantic conversion failed.
        if (uid == null && envelope.RootField == 2)
        {
            var root = WireMessage.Read(payload).Fields.FirstOrDefault(f => f.Number == 2 && f.Type == 2);
            var field = root == null ? null : WireMessage.Read(root.Bytes).Fields.FirstOrDefault(f => f.Number == 1 && f.Type == 0);
            if (field != null) uid = unchecked((int)field.Value);
        }
        string? request = frame?.Content.GetType().Name;
        return new(GameCodec.JondoVersion, envelope.Found ? envelope.Opcode : "(invalid-envelope)", uid, request,
            reason, session.Id, session.AccountId, session.CharacterId, session.MapId,
            session.DiagnosticAction.Length > 0 ? session.DiagnosticAction
                : request ?? "Unknown user action; correlate UID/time with the playtest steps");
    }

    internal static void Record(RejectedRequest rejection, byte[] payload)
    {
        UnknownPackets.RecordFrame(payload, rejection.Reason == "missing_mapping" || rejection.Reason == "missing_handler"
            ? UnknownPackets.Kind.Unhandled : UnknownPackets.Kind.Undecodable);
        ActivityJournal.Current.Write("packet.rejected", rejection.AccountId, rejection.CharacterId, rejection);
        Program.LogDebug($"[Game Node] Rejected request: profile={rejection.Profile} alias={rejection.Alias} " +
            $"UID={rejection.Uid} request={rejection.Request ?? "unknown"} reason={rejection.Reason} session={rejection.SessionId}");
    }
}
