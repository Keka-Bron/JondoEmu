using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Core;
using Jondo.Unity.Server.Dofus2;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>In 2.07 a name is taken for whoever writes it so that it passes for it in another alphabet.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2NameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task A_name_that_looks_the_same_in_Latin_letters_is_taken()
    {
        if (!await Dofus2FrontendTests.StartAsync())
        {
            output.WriteLine("No 2.07 client found; nothing checked.");
            return;
        }

        string Alike() => string.Concat(MsgsSeat.Letters(12).Select(c => "асеорух"[c % 7]));
        string cyrillic = "С" + Alike(), latin = NameLetters.Look(cyrillic)[..1] + NameLetters.Look(cyrillic)[1..].ToLowerInvariant();
        var start = Dofus2World.StartPosition;
        long id = Dofus2Roster.Create(MsgsSeat.NewAccount().Id, cyrillic, 8, 0, [-1, -1, -1, -1, -1], start);
        Assert.NotEqual(0, id);
        Assert.True(Dofus2Names.IsName(latin));
        Assert.True(Dofus2Roster.NameTaken(latin));
        Assert.Equal(0, Dofus2Roster.IdOfName(latin));      // it is taken, but whoever looks for it does not find another
        Assert.Equal(0, Dofus2Roster.Create(MsgsSeat.NewAccount().Id, latin, 8, 0, [-1, -1, -1, -1, -1], start));

        long other = MsgsSeat.NewCharacter(MsgsSeat.NewAccount().Id);
        Assert.False(Dofus2Roster.Rename(other, latin));
        Assert.True(Dofus2Roster.Rename(id, latin));        // its own
        Assert.Equal(id, Dofus2Roster.IdOfName(latin));
        Assert.True(Dofus2Roster.Delete(id, Dofus2Roster.AccountOf(id)));
    }
}
