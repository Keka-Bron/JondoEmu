using Google.Protobuf;

namespace Jondo.Unity.Protocol.Game.Wire;

/// <summary>Read-only compatibility with shortcuts saved before the typed-row migration.</summary>
public static class ShortcutStorageCodec
{
    public static Shortcut Decode(ReadOnlySpan<byte> payload)
    {
#if JONDO_MODERN_PROTOCOL
        var shortcut = ShortcutStorageBindings.Decode(payload);
#else
        var shortcut = GameBindings.ToStable(Messages.lhs.Parser.ParseFrom(payload));
#endif
        return shortcut.ShortcutCase is ShortcutCaseNone ? throw new GameConversionException("Stored shortcut has no content.") : shortcut;
    }
}
