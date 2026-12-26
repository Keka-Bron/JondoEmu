using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Who says something: its account (the client tells its own words by it), its name and what it speaks.</summary>
/// <param name="Languages">One bit per language, as the client packs them.</param>
public sealed record Speaker(long AccountId, string Name, byte Languages, sbyte Community);

/// <summary>Something said in a channel; each channel is a message of its own, with the same content.</summary>
public abstract record ChatLine(Speaker From, string Text) : IToClient
{
    public virtual void Write(WireWriter writer) =>
        writer.ShortText(From.Name).Byte(From.Languages).Byte(From.Community).Long(From.AccountId)
            .Bool(false)                                 // a moderator speaking as such
            .Text(Text);
}

public sealed record VicinityChat(Speaker From, string Text) : ChatLine(From, Text);

public sealed record TradeChat(Speaker From, string Text) : ChatLine(From, Text);

/// <summary>Among those of a nation.</summary>
public sealed record PoliticsChat(Speaker From, string Text) : ChatLine(From, Text);

/// <summary>Among those of a side of a battle.</summary>
public sealed record BattleChat(Speaker From, string Text) : ChatLine(From, Text);

/// <summary>A channel there is one of for each language.</summary>
public sealed record CommunityChat(Speaker From, string Text, byte Language) : ChatLine(From, Text)
{
    public override void Write(WireWriter writer) => base.Write(writer.Byte(Language));
}

public sealed record RecruitmentChat(Speaker From, string Text, byte Language) : ChatLine(From, Text)
{
    public override void Write(WireWriter writer) => base.Write(writer.Byte(Language));
}

/// <summary>Goes to both: whoever wrote it is shown to whom it went.</summary>
public sealed record PrivateChat(Speaker From, string Text, string ToName, long ToAccountId) : ChatLine(From, Text)
{
    public override void Write(WireWriter writer) => base.Write(writer.ShortText(ToName).Long(ToAccountId));
}

/// <summary>Whether somebody was found by its name; the client says so in the chat when not.</summary>
public sealed record WhoIsResult(string Name, string? Where) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Bool(Where is null).ShortText(Name);
        if (Where is not null)
            writer.ShortText(Where).Bool(false);
    }
}

/// <summary>What the player writes; a channel's language or a name goes before the text in those that have one.</summary>
public static class ChatRequest
{
    public static string Read(WireReader body) => body.Text();

    public static (byte Language, string Text) ReadWithLanguage(WireReader body) => (body.Byte(), body.Text());

    public static (string Name, string Text) ReadPrivate(WireReader body) => (body.ShortText(), body.Text());
}

/// <summary>The languages the player speaks and its community, as set in the client's options.</summary>
public sealed record SpokenLanguages(byte Languages, sbyte Community)
{
    public static SpokenLanguages Read(WireReader body) => new(body.Byte(), unchecked((sbyte)body.Byte()));
}
