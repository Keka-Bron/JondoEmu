using System;
using System.Runtime.InteropServices;
using System.Text;

namespace StuffHelper
{
    /// <summary>The Windows clipboard, read as a copied web page (with its pictures) and as text.</summary>
    internal static class Clipboard
    {
        private const uint UnicodeText = 13;

        [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr window);
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr memory);

        /// <summary>Changes each time something is copied, without reading what.</summary>
        public static uint Version => GetClipboardSequenceNumber();

        /// <summary>False when another program has it open: worth trying again a moment later.</summary>
        public static bool TryRead(out string html, out string text)
        {
            html = text = "";
            if (!OpenClipboard(IntPtr.Zero)) return false;
            try
            {
                html = Encoding.UTF8.GetString(Bytes(RegisterClipboardFormatW("HTML Format"))).TrimEnd('\0');
                text = Encoding.Unicode.GetString(Bytes(UnicodeText));
                int end = text.IndexOf('\0');
                if (end >= 0) text = text.Substring(0, end);
            }
            finally { CloseClipboard(); }
            // The client's own way, for what Windows did not hand over.
            if (html.Length == 0 && text.Length == 0) text = UnityEngine.GUIUtility.systemCopyBuffer ?? "";
            return true;
        }

        private static byte[] Bytes(uint format)
        {
            var memory = GetClipboardData(format);
            var data = memory == IntPtr.Zero ? IntPtr.Zero : GlobalLock(memory);
            if (data == IntPtr.Zero) return Array.Empty<byte>();
            try
            {
                var bytes = new byte[(int)Math.Min(GlobalSize(memory).ToUInt64(), 32UL << 20)];
                Marshal.Copy(data, bytes, 0, bytes.Length);
                return bytes;
            }
            finally { GlobalUnlock(memory); }
        }
    }
}
