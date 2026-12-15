using System.Text;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;

using System;

namespace Jondo.Unity.Server.Diagnostics
{
    /// <summary>
    /// Takes the session tokens out of the traffic log without taking anything else out.
    /// </summary>
    /// <remarks>
    /// The log carries every frame in both directions, and among them is the token the client got
    /// from HAAPI and hands over on connect. It is a live credential: whoever reads the file can
    /// resume that session as that account, and the file sits on disk in the clear for as long as
    /// the machine has room for it.
    ///
    /// Blanking whole frames was the obvious fix and the wrong one -- this log is the tool the
    /// protocol gets read with, and a log you cannot read is a log nobody keeps. So the redaction is
    /// exact instead of broad: <c>HaapiServer.GameTokenResponse</c> and <c>ControlApi</c> both mint
    /// tokens with <c>Guid.NewGuid().ToString("N")</c>, which is 32 hex characters and nothing else,
    /// and that shape does not occur anywhere else in this traffic. Sixteen of the 256 byte values
    /// are ASCII hex, so a run of 32 arriving by chance is one in 16^32; what shows up in practice
    /// is a token, every time.
    ///
    /// It happens on the <b>bytes</b>, before either line is rendered, and that is the part worth
    /// insisting on. Masking only the <c>Str:</c> line would have looked finished while leaving the
    /// token written out one ASCII byte at a time on the <c>Hex:</c> line right above it.
    ///
    /// BAK key events also carry opaque launcher tokens. Their string fields are masked by
    /// envelope structure, independently of the token format, before either renderer sees them.
    ///
    /// Frame lengths, field numbers, wire types and every other byte come through untouched, so the
    /// log still answers the question it exists to answer.
    /// </remarks>
    public static class TrafficRedaction
    {
        /// <summary>Length of a <c>Guid.ToString("N")</c>, which is what a token is.</summary>
        public const int TokenLength = 32;

        /// <summary>What replaces each masked byte. ASCII, so it survives both renderings.</summary>
        public const byte Mask = (byte)'x';

        private static readonly byte[][] ApiKeyTypeUrls =
        [
            Encoding.UTF8.GetBytes(GameBindings.EncodePayload(new BakApiKeyEvent("")).TypeUrl),
            Encoding.UTF8.GetBytes(GameBindings.EncodePayload(new BakApiKeyTwinEvent("")).TypeUrl)
        ];

        private static bool IsHex(byte b)
            => (b >= '0' && b <= '9') || (b >= 'a' && b <= 'f') || (b >= 'A' && b <= 'F');

        /// <summary>
        /// A copy of the first <paramref name="length"/> bytes with every token-shaped run masked.
        /// </summary>
        /// <remarks>
        /// Returns the original array when there is nothing to mask, which is almost every frame:
        /// this runs twice per frame on the hot path and there is no reason to copy a combat packet
        /// so it can come out identical.
        /// </remarks>
        public static byte[] Scrub(byte[] data, int length)
        {
            if (data == null || length <= 0) return Array.Empty<byte>();
            if (length > data.Length) length = data.Length;

            byte[]? clean = null;
            int run = 0;

            for (int i = 0; i <= length; i++)
            {
                bool hex = i < length && IsHex(data[i]);
                if (hex) { run++; continue; }

                if (run >= TokenLength)
                {
                    // The run ends at i, so it started at i - run. Copy lazily: most frames never
                    // get here and should not pay for an allocation.
                    clean ??= (byte[])data.Clone();
                    for (int j = i - run; j < i; j++) clean[j] = Mask;
                }

                run = 0;
            }

            // Most frames contain neither marker, so combat traffic does not pay for parsing.
            var frame = data.AsSpan(0, length);
            if (frame.IndexOf(ApiKeyTypeUrls[0]) >= 0 || frame.IndexOf(ApiKeyTypeUrls[1]) >= 0)
                ScrubKeyEnvelopes(data, 0, length, 0, ref clean);

            return clean ?? data;
        }

        // Game message -> request/response/event -> Any. The wrapper field numbers can vary
        // with the active profile; Any.type_url/value and both key events' token field are stable.
        // Offsets refer to the original buffer, so unrelated/unknown fields keep their exact bytes.
        private static void ScrubKeyEnvelopes(byte[] data, int start, int end, int depth, ref byte[]? clean)
        {
            int position = start;
            if (depth < 2)
            {
                while (ReadField(data, ref position, end, out uint tag, out int valueAt, out int size))
                    if ((tag & 7) == 2)
                        ScrubKeyEnvelopes(data, valueAt, valueAt + size, depth + 1, ref clean);
                return;
            }

            bool keyEvent = false;
            while (ReadField(data, ref position, end, out uint tag, out int valueAt, out int size))
                if (tag == 10 && (data.AsSpan(valueAt, size).SequenceEqual(ApiKeyTypeUrls[0])
                    || data.AsSpan(valueAt, size).SequenceEqual(ApiKeyTypeUrls[1])))
                    keyEvent = true;
            if (!keyEvent) return;

            position = start;
            while (ReadField(data, ref position, end, out uint tag, out int valueAt, out int size))
            {
                if (tag != 18) continue; // Any.value, including repeated fields in a diagnostic input.
                int tokenAt = valueAt, tokenEnd = valueAt + size;
                while (ReadField(data, ref tokenAt, tokenEnd, out uint tokenTag, out int textAt, out int textSize))
                {
                    if (tokenTag != 10 || textSize == 0) continue;
                    clean ??= (byte[])data.Clone();
                    clean.AsSpan(textAt, textSize).Fill(Mask);
                }
            }
        }

        // A bounded cursor is enough here: never allocate from a wire length or parse token text.
        private static bool ReadField(byte[] data, ref int position, int end,
            out uint tag, out int valueAt, out int size)
        {
            tag = 0;
            valueAt = size = 0;
            if (!ReadVarint(data, ref position, end, out ulong rawTag)
                || rawTag > uint.MaxValue || rawTag >> 3 == 0) return false;
            tag = (uint)rawTag;
            switch (tag & 7)
            {
                case 0: return ReadVarint(data, ref position, end, out _);
                case 1: size = 8; break;
                case 2:
                    if (!ReadVarint(data, ref position, end, out ulong length)
                        || length > (ulong)(end - position)) return false;
                    size = (int)length;
                    break;
                case 5: size = 4; break;
                default: return false;
            }
            if (size > end - position) return false;
            valueAt = position;
            position += size;
            return true;
        }

        private static bool ReadVarint(byte[] data, ref int position, int end, out ulong value)
        {
            value = 0;
            for (int shift = 0; shift < 64 && position < end; shift += 7)
            {
                byte next = data[position++];
                if (shift == 63 && next > 1) return false;
                value |= (ulong)(next & 127) << shift;
                if ((next & 128) == 0) return true;
            }
            return false;
        }
    }
}
