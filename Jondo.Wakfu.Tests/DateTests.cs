using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Every date a client is told goes by the clock that it was given, whose year goes round (YearOfEvents).</summary>
public sealed partial class DateTests
{
    /// <summary>The names of what is a moment among the whole numbers of the messages. A new one that is a date has to be called like one.</summary>
    [GeneratedRegex("At$|Since|Until|Expir|Seen$|Last(?!s)|Began|Begin|Ends?$|Starts?$|Born|Gone$|When|Next|Now|Bought|Active|Changed|Date|Moment|Day$|Time$")]
    private static partial Regex OfDates();

    /// <summary>They are given something that has a date, and do not tell it.</summary>
    private static readonly HashSet<Type> _keepIt =
        [typeof(PresetChanged), typeof(CollectDone), typeof(HavenWorldComing), typeof(HavenBuilt), typeof(ItemRevealed), typeof(PetsSeen), typeof(ProtectorTaxes),
        typeof(SocketBonusesDone), typeof(SocketActionDone), typeof(SacrificeDone), typeof(SublimationPut), typeof(SublimationTaken)];

    /// <summary>Each message is made in so many ways, for what it tells in some cases only.</summary>
    private const int Ways = 24;

    public static byte[] Written(IToClient message, long ahead)
    {
        var writer = new WireWriter();
        ClientTime.For(ahead, () => message.Write(writer));
        return writer.ToArray();
    }

    public static bool Has(byte[] body, long moment) => Moments(body).Contains(moment);

    public static bool HasAny(byte[] body, DateTimeOffset from, DateTimeOffset until)
    {
        (long first, long last) = (from.ToUnixTimeMilliseconds(), until.ToUnixTimeMilliseconds());
        return Moments(body).Any(moment => moment >= first && moment <= last);
    }

    /// <summary>All that could be a date in some bytes: whole numbers of eight, and those of a protobuf, which begin behind their own tag.</summary>
    private static IEnumerable<long> Moments(byte[] body)
    {
        for (int at = 0; at < body.Length; at++)
        {
            if (at + 8 <= body.Length && body[at] == 0 && body[at + 1] == 0)
                yield return BinaryPrimitives.ReadInt64BigEndian(body.AsSpan(at));
            // Of these years they take six bytes, and the tag before them is of a number.
            if (at + 6 < body.Length && (body[at] & 7) == 0 && body[at + 6] < 0x80 && body.AsSpan(at + 1, 5).IndexOfAnyInRange((byte)0, (byte)0x7F) < 0)
                yield return Enumerable.Range(0, 6).Aggregate(0L, (all, part) => all | (long)(body[at + 1 + part] & 0x7F) << 7 * part);
        }
    }

    [Theory]
    [InlineData("2027-01-12", "2026-01-12")]
    [InlineData("2027-07-27", "2027-07-27")]
    [InlineData("2027-09-01", "2026-09-01")]
    public void Every_message_tells_its_dates_by_the_clock_of_the_client(string real, string told)
    {
        DateTimeOffset now = new DateTimeOffset(DateTime.Parse(real), TimeSpan.Zero).AddHours(12).AddSeconds(7);
        WorldClock clock = WorldEntry.ClockOf(WakfuCalendar.Auto, now);
        Assert.Equal(DateTime.Parse(told), clock.Now.Date);
        List<string> wrong = [];
        int dated = 0;
        foreach (Type type in typeof(IToClient).Assembly.GetTypes().Where(type => !type.IsAbstract && type.IsAssignableTo(typeof(IToClient)) && !ClockWatch.IsApart(type) && type != typeof(WorldClock)))
        {
            HashSet<string> dates = [];
            bool tells = false, late = false;
            string? broken = null;
            for (int way = 0; way < Ways; way++)
            {
                var filler = new Filler(now, way);
                byte[] body;
                try
                {
                    body = Written((IToClient)filler.Make(type, type.Name)!, clock.Ahead);
                }
                catch (Exception e)
                {
                    broken ??= (e.InnerException ?? e).Message;
                    continue;
                }

                dates.UnionWith(filler.Dates);
                tells |= HasAny(body, clock.Now, clock.Now.AddSeconds(1));
                late |= clock.Ahead != 0 && HasAny(body, now, now.AddSeconds(1));
            }

            if (dates.Count == 0 && broken is null)
                continue;
            string all = string.Join(", ", dates);
            dated += tells ? 1 : 0;
            if (late)
                wrong.Add($"{type.Name} tells one of {all} by the real clock: write it with Moment");
            else if (!tells && dates.Count == 0)
                wrong.Add($"{type.Name} could not be made: {broken}");
            else if (tells == _keepIt.Contains(type))
                wrong.Add(tells ? $"{type.Name} tells {all}" : $"{type.Name} does not tell {all}");
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.True(dated > 40, $"only {dated}");
    }

    /// <summary>The client keeps the chests of the dungeons with their month, and forgets those of any but that of its clock (eZg).</summary>
    [Theory]
    [InlineData("2027-01-12", 2026, 1)]
    [InlineData("2027-02-28", 2026, 2)]
    [InlineData("2027-07-31", 2027, 7)]
    [InlineData("2027-09-01", 2026, 9)]
    [InlineData("2028-03-01", 2026, 3)]
    [InlineData("2028-12-31", 2026, 12)]
    public void The_chests_of_the_dungeons_are_of_the_month_of_the_client(string real, int year, int month)
    {
        DateTimeOffset now = new(DateTime.Parse(real), TimeSpan.Zero);
        var body = new WireReader(Written(new KnownDungeonChests(GameCalendar.Month(now), new Dictionary<int, IReadOnlyList<ChestPlace>>()), WorldEntry.ClockOf(WakfuCalendar.Auto, now).Ahead));
        body.Raw(8);
        Assert.Equal((year, month), (body.Short(), body.Byte()));
    }

    /// <summary>A quest of some weeks is a new one when its client says so. Of those, 1710 is from a day of 2026 on, each fortnight.</summary>
    [Theory]
    [InlineData("2027-03-02T12:00:00Z", true)]
    [InlineData("2027-03-03T09:55:00Z", true)]
    [InlineData("2027-03-03T10:05:00Z", false)]
    public async Task The_weeks_of_a_quest_turn_when_those_of_the_client_do(string now, bool goesOn)
    {
        const int crossExamination = 1710;
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        const string login = "weeks", name = "Liorane";
        long id = store.Add(new WakfuCharacter(0, login.Length, name, 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(20) })!.Id;
        long given = new DateTimeOffset(2027, 2, 18, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        store.Storage.Quests.Save(id, new QuestLog { Started = { [crossExamination] = given } });
        var clock = new LaterClock { Later = DateTimeOffset.Parse(now) - DateTimeOffset.UtcNow };
        await using var server = new WakfuServer(new WakfuSettings { Address = System.Net.IPAddress.Loopback, Port = 0 }, new FakeAccounts(), store.Storage, _ => { }, clock);
        server.UseClient(folder);
        server.Start();
        (FakeClient wire, _) = await FakeClient.ArriveAsync(server.Port, login);
        using (wire)
        {
            await wire.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText(name).ToArray());
            await wire.WaitForAsync("EnterWorld");
        }

        Assert.Equal(goesOn, store.Storage.Quests.Of(id).Started.GetValueOrDefault(crossExamination) == given);
    }

    /// <summary>What the client says back is taken as it was.</summary>
    [Fact]
    public void What_a_client_says_of_its_time_comes_back_as_the_real_one()
    {
        const long ahead = -31_536_000_000, moment = 1_799_755_200_000;
        WireReader Said(long value) => new(new WireWriter().Long(value).ToArray()) { Ahead = ahead };
        Assert.Equal(moment, Said(moment + ahead).Moment());
        Assert.Equal(0, Said(0).Moment());
        HavenChange change = new(HavenAct.Raise, 1, false, 2, 3) { Uid = 4, Since = moment, Kind = 5 };
        var writer = new WireWriter();
        ClientTime.For(ahead, () => writer.Moment(change.Since));
        Assert.Equal(moment + ahead, new WireReader(writer.ToArray()).Long());
    }

    /// <summary>Makes one of anything of the messages, with a date wherever there goes one.</summary>
    private sealed class Filler(DateTimeOffset now, int way)
    {
        public List<string> Dates { get; } = [];

        public object? Make(Type type, string name, int deep = 0)
        {
            Type plain = Nullable.GetUnderlyingType(type) ?? type;
            if (plain == typeof(DateTimeOffset) || plain == typeof(long) && OfDates().IsMatch(name))
            {
                Dates.Add(name);
                DateTimeOffset date = now.AddMilliseconds(Dates.Count % 999);       // no two alike, for what is told only when it changes
                return plain == typeof(long) ? date.ToUnixTimeMilliseconds() : date;
            }

            if (plain == typeof(string))
                return "x";
            if (plain == typeof(DateOnly))
                return DateOnly.FromDateTime(now.UtcDateTime);
            if (plain == typeof(TimeSpan))
                return TimeSpan.FromSeconds(90);
            if (plain == typeof(bool))
                return way < Ways - 2;
            if (plain.IsEnum)
                return Enum.GetValues(plain) is var all ? all.GetValue(way % all.Length) : null;
            if (plain.IsPrimitive)
                return Convert.ChangeType(1, plain);
            if (plain.IsArray)
                return Many(plain.GetElementType()!, name, deep);
            if (plain.IsGenericType && plain.IsAssignableTo(typeof(IEnumerable)) && plain.GetGenericArguments() is var of)
            {
                if (of.Length == 2)
                {
                    if (plain.GetGenericTypeDefinition() == typeof(ILookup<,>))
                        return typeof(Filler).GetMethod(nameof(Lookup), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(of).Invoke(null, [Make(of[0], name, deep + 1), Make(of[1], name, deep + 1)]);
                    var all = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(of))!;
                    if (Make(of[0], name, deep + 1) is { } key)
                        all.Add(key, Make(of[1], name, deep + 1));
                    return all;
                }

                return plain.IsInterface && typeof(IReadOnlySet<>).MakeGenericType(of) == plain ? Activator.CreateInstance(typeof(HashSet<>).MakeGenericType(of), Many(of[0], name, deep)) : Many(of[0], name, deep);
            }

            if (deep > 9)
                return plain.IsValueType ? Activator.CreateInstance(plain) : null;
            if (plain.IsInterface || plain.IsAbstract)
                plain = plain.Assembly.GetTypes().First(each => !each.IsAbstract && each.IsAssignableTo(plain));
            if (plain.GetConstructors().OrderByDescending(each => each.GetParameters().Length).FirstOrDefault(each => each.GetParameters() is not [{ } only] || only.ParameterType != plain) is not { } made)
                return Activator.CreateInstance(plain);
            object thing = made.Invoke([.. made.GetParameters().Select(each => Make(each.ParameterType, each.Name!, deep + 1))]);
            foreach (PropertyInfo each in plain.GetProperties().Where(each => each.SetMethod is { } set && set.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit))
                && !made.GetParameters().Any(given => given.Name == each.Name)))
                each.SetValue(thing, Make(each.PropertyType, each.Name, deep + 1));
            return thing;
        }

        private static ILookup<TKey, TValue> Lookup<TKey, TValue>(TKey key, TValue value) => new[] { (key, value) }.ToLookup(each => each.key, each => each.value);

        private Array Many(Type each, string name, int deep)
        {
            Array all = Array.CreateInstance(each, 2);
            for (int at = 0; at < all.Length; at++)
                all.SetValue(Make(each, name, deep + 1), at);
            return all;
        }
    }
}
