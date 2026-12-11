using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Jondo.Unity.Studio.Data;

namespace Jondo.Unity.Studio.Pages
{
    public static class ReplySearchExport
    {
        public static List<NpcReplyText> Search(IEnumerable<NpcReplyText> replies, string? query)
        {
            query = (query ?? "").Trim();
            if (query.Length == 0) return replies.ToList();

            return replies.Where(reply =>
                    reply.NpcId.ToString().Contains(query, System.StringComparison.OrdinalIgnoreCase)
                    || reply.NpcName.Contains(query, System.StringComparison.CurrentCultureIgnoreCase)
                    || reply.ReplyId.ToString().Contains(query, System.StringComparison.OrdinalIgnoreCase)
                    || reply.ReplyText.Contains(query, System.StringComparison.CurrentCultureIgnoreCase))
                .ToList();
        }

        public static string Json(IEnumerable<NpcReplyText> replies)
            => JsonSerializer.Serialize(replies,
                new JsonSerializerOptions { WriteIndented = true });

        public static string Csv(IEnumerable<NpcReplyText> replies)
        {
            var csv = new StringBuilder("npcId,npcName,replyId,replyText\r\n");
            foreach (var reply in replies)
            {
                csv.Append(reply.NpcId).Append(",\"").Append(reply.NpcName.Replace("\"", "\"\""))
                    .Append("\",").Append(reply.ReplyId).Append(",\"")
                    .Append(reply.ReplyText.Replace("\"", "\"\"")).Append("\"\r\n");
            }
            return csv.ToString();
        }
    }
}
