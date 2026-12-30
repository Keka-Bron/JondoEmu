using System.Threading;
using System.Threading.Tasks;
using Thrift.Protocol;
using Thrift.Protocol.Entities;
using Thrift.Protocol.Utilities;

namespace Zaap
{
    /// <summary>
    /// The launcher's service with the call the generated half lacks: <c>addNotification</c>, by which the
    /// client asks for a desktop notice while its window is behind another (a turn, a private message, a
    /// level). It waits for how the notice ended and goes to the front on a click; an unknown method was an
    /// exception in the client for each. Jondo's launcher draws no notice, so each one is said to have faded.
    /// </summary>
    internal sealed class LauncherProcessor : ZaapService.AsyncProcessor
    {
        /// <summary>NotificationResultType of the client: CLICK 1, CLOSE 2, FADE 3, REPLY 4, ACTION 5.</summary>
        internal const int Fade = 3;

        public LauncherProcessor(ZaapService.IAsync service) : base(service)
            => processMap_["addNotification"] = AddNotificationAsync;

        private static async Task AddNotificationAsync(int sequence, TProtocol input, TProtocol output, CancellationToken cancel)
        {
            string id = await ReadIdAsync(input, cancel);
            await input.ReadMessageEndAsync(cancel);

            await output.WriteMessageBeginAsync(new TMessage("addNotification", TMessageType.Reply, sequence), cancel);
            await output.WriteStructBeginAsync(new TStruct("addNotification_result"), cancel);
            await output.WriteFieldBeginAsync(new TField("success", TType.Struct, 0), cancel);
            await output.WriteStructBeginAsync(new TStruct("NotificationResult"), cancel);
            await output.WriteFieldBeginAsync(new TField("id", TType.String, 1), cancel);
            await output.WriteStringAsync(id, cancel);
            await output.WriteFieldEndAsync(cancel);
            await output.WriteFieldBeginAsync(new TField("type", TType.I32, 2), cancel);
            await output.WriteI32Async(Fade, cancel);
            await output.WriteFieldEndAsync(cancel);
            await output.WriteFieldStopAsync(cancel);
            await output.WriteStructEndAsync(cancel);
            await output.WriteFieldEndAsync(cancel);
            await output.WriteFieldStopAsync(cancel);
            await output.WriteStructEndAsync(cancel);
            await output.WriteMessageEndAsync(cancel);
            await output.Transport.FlushAsync(cancel);
        }

        /// <summary>Its arguments: the game session (1) and the notice (2), whose field 1 is its id.</summary>
        private static async Task<string> ReadIdAsync(TProtocol input, CancellationToken cancel)
        {
            string id = "";
            await input.ReadStructBeginAsync(cancel);
            for (TField field; (field = await input.ReadFieldBeginAsync(cancel)).Type != TType.Stop; await input.ReadFieldEndAsync(cancel))
            {
                if (field.ID != 2 || field.Type != TType.Struct) { await TProtocolUtil.SkipAsync(input, field.Type, cancel); continue; }
                await input.ReadStructBeginAsync(cancel);
                for (TField part; (part = await input.ReadFieldBeginAsync(cancel)).Type != TType.Stop; await input.ReadFieldEndAsync(cancel))
                    if (part.ID == 1 && part.Type == TType.String) id = await input.ReadStringAsync(cancel);
                    else await TProtocolUtil.SkipAsync(input, part.Type, cancel);
                await input.ReadStructEndAsync(cancel);
            }
            await input.ReadStructEndAsync(cancel);
            return id;
        }
    }
}
