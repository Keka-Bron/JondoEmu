using System;
using System.IO;
using System.Net.Sockets;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Diagnostics;

/// <summary>Non-secret frame ownership from the actual recipient/source socket.</summary>
internal static class TrafficSessionIdentity
{
    internal static string For(Stream? stream)
    {
        if (stream is not NetworkStream network) return "";
        try
        {
            GameSession? owner = null;
            foreach (var session in SessionRegistry.All())
                if (ReferenceEquals(session.Stream, network))
                {
                    owner = session;
                    break;
                }
            string? local = network.Socket.LocalEndPoint?.ToString();
            string? peer = network.Socket.RemoteEndPoint?.ToString();
            if (string.IsNullOrEmpty(local) || string.IsNullOrEmpty(peer)) return "";
            // Id is the registry GUID, never a launch hash, game ticket or token.
            return $" [sid={owner?.Id.ToString("D") ?? "-"} aid={owner?.AccountId ?? 0}" +
                   $" cid={owner?.CharacterId ?? 0} local={local} peer={peer}]";
        }
        catch (Exception)
        {
            // Missing ownership remains explicit to a strict diagnostic consumer.
            return "";
        }
    }
}
