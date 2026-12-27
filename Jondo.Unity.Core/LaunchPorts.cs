using System;
using System.Globalization;

namespace Jondo.Unity.Launcher
{
    /// <summary>
    /// The loopback ports one launched client talks to: the classic ones (<see cref="ClientPorts"/>), or all of
    /// them moved by the same offset for a Temporis edition open on this machine beside the classic world.
    /// </summary>
    /// <remarks>Also compiled into the client's mods, which read the offset the launcher gave their process.</remarks>
    public sealed class LaunchPorts
    {
        /// <summary>The launch's offset, in its environment. A classic launch does not have it.</summary>
        public const string OffsetVariable = "JONDO_CLIENT_PORT_OFFSET";

        /// <summary>The same offset in the address of the client's configuration, which the server answers with those ports.</summary>
        public const string OffsetQuery = "portOffset";

        public static readonly LaunchPorts Classic = new LaunchPorts(0);

        /// <summary>The ports of this process when it is a client; only its mods ask.</summary>
        public static readonly LaunchPorts Current = new LaunchPorts(ReadOffset(Environment.GetEnvironmentVariable(OffsetVariable)));

        private readonly int _offset;

        private LaunchPorts(int offset) { _offset = offset; }

        public static LaunchPorts At(int offset)
            => offset == 0 ? Classic
                : offset > 0 && offset <= 65535 - ClientPorts.Zaap ? new LaunchPorts(offset)
                : throw new ArgumentOutOfRangeException(nameof(offset));

        /// <summary>An offset as text; zero, the classic ports, for anything that is not one.</summary>
        public static int ReadOffset(string value)
            => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int offset)
               && offset <= 65535 - ClientPorts.Zaap ? offset : 0;

        public int Offset { get { return _offset; } }
        public int Game { get { return ClientPorts.Game + _offset; } }
        public int GameNode { get { return ClientPorts.GameNode + _offset; } }
        public int Chat { get { return ClientPorts.Chat + _offset; } }
        public int Haapi { get { return ClientPorts.Haapi + _offset; } }
        public int Zaap { get { return ClientPorts.Zaap + _offset; } }
        public string HaapiUrl { get { return "http://127.0.0.1:" + Haapi; } }
        public string ApiUrl { get { return HaapiUrl + "/api/"; } }
        public string ConfigUrl
        {
            get { return HaapiUrl + "/config/dofus3.json" + (_offset == 0 ? "" : "?" + OffsetQuery + "=" + _offset); }
        }
    }
}
