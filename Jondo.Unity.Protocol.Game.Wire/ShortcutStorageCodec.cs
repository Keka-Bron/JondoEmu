using Google.Protobuf;

namespace Jondo.Unity.Protocol.Game.Wire;

/// <summary>Database shortcuts always use the historical format, independently of the active Game codec.</summary>
public static class ShortcutStorageCodec
{
    public static byte[] Encode(Shortcut shortcut)
        => shortcut.ShortcutCase is ShortcutCaseNone ? throw new GameConversionException("Cannot store an empty shortcut.") :
#if JONDO_PROTOCOL_3_8_1_2
            ShortcutStorageBindings.Encode(shortcut);
#else
            GameBindings.ToWire(shortcut).ToByteArray();
#endif

    public static Shortcut Decode(ReadOnlySpan<byte> payload)
    {
#if JONDO_PROTOCOL_3_8_1_2
        var shortcut = ShortcutStorageBindings.Decode(payload);
#else
        var shortcut = GameBindings.ToStable(Messages.lhs.Parser.ParseFrom(payload));
#endif
        return shortcut.ShortcutCase is ShortcutCaseNone ? throw new GameConversionException("Stored shortcut has no content.") : shortcut;
    }
}
