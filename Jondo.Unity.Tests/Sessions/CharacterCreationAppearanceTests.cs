using Google.Protobuf;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Jondo.Unity.Server.Database.Migrations;
using CharacterColors = Jondo.Unity.Server.CharacterColors;
using Xunit;

namespace Jondo.Unity.Tests.Sessions
{
    public class CharacterCreationAppearanceTests
    {
        // Dragon-Queen2's actual creation palette, captured on 2026-10-19.
        private static readonly long[] Rgb = { 0xC78B6F, 0xE80006, 0xF80007, 0xD30006, 0x795647, 0xCD0006 };
        private static readonly long[] Indexed = { 0x01C78B6F, 0x02E80006, 0x03F80007, 0x04D30006, 0x05795647, 0x06CD0006 };

        [Theory]
        [InlineData(18, 1, 283, 3499L, 57L)]
        [MemberData(nameof(BreedSexPairs))]
        public async Task Creation_persists_sex_and_palette_and_reuses_them_in_client_packets(
            int breed, int sex, int head, long body, long scale)
        {
            if (!File.Exists(Paths.WorldDb)) return;
            long account = 8_919_000_001 + breed * 2 + sex;
            // Creation does not look at the session's map, and the starting map is where other tests
            // run fights whose kmu goes to everyone on it: one landing between kvb and kqp failed this.
            long quietMap = 990_000_000 + breed * 2 + sex;
            await using var pipe = await ClientPipe.OpenAsync(account, account + 100_000, quietMap);
            // Creation is a selection-screen operation, not a recipient of other tests' map broadcasts.
            pipe.Session.LeaveWorld();
            using var scope = SessionContext.Push(pipe.Session);
            using var heads = JsonDocument.Parse(File.ReadAllText(Paths.HeadsJson));
            long headSkin = heads.RootElement.GetProperty("heads").GetProperty(head.ToString()).GetProperty("skin").GetInt64();
            void CheckLook(byte[] look) => AssertLook(look, body, scale, headSkin);
            // Unique, and within the client's naming rule (CharacterNames), which the server checks.
            string name = "Palette-" + string.Concat(Guid.NewGuid().ToString("N")[..11].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))));
            var creation = new CharacterCreationRequest(new(name, head, Rgb.Select(color => (int)color).ToArray(),
                null, 42, sex == 1 ? Gender.Female : Gender.Male, breed));
            try
            {
                pipe.Session.BindAccount(account, 290);
                await CharacterCreationHandler.CreateAsync(pipe.Session, creation);
                var reply = new GameCodec().Decode(await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer));
                Assert.Equal(new CharacterCreationResultEvent(NameCompliance.NameOk, CharacterCreationResult.CreateOk), reply.Content);
                for (int i = 0; i < 3; i++) await pipe.Next(Op.Kqp);
                byte[] list = await pipe.Next(Op.Kvi);
                await pipe.Next(Op.Jtg);

                var character = Assert.Single(DatabaseManager.GetCharactersByAccountId(account, 290));
                // Reload through the other SQL reader as on a subsequent connection.
                character = DatabaseManager.GetCharacterById(character.Id);
                Assert.NotNull(character);
                Assert.Equal(breed, character.Breed);
                Assert.Equal(sex, character.Sex);
                Assert.Equal(head, character.HeadId);
                Assert.Equal(CharacterColors.FromRgb(Rgb), character.Colors);
                CheckLook(CharacterLookBuilder.BuildLook(character));
                CheckLook(At(list, 1, 1, 4, 6));
                var sexFields = ProtoMessage.Parse(At(list, 1, 1, 4, 2)).Fields;
                Assert.Equal(sex, sexFields.SingleOrDefault(f => f.FieldNumber == 3)?.VarIntValue ?? 0);
                var selection = CharacterSelectionMessages.Selected(pipe.Session, character);
                var selectedBasic = Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(selection.Value.Character.ComplementCase).Value;
                var selectedLook = Assert.IsType<CharacterBasicInformationComplementCaseCharacterLook>(selectedBasic.ComplementCase).Value;
                Assert.Equal(Indexed.Select(value => (int)value), selectedLook.Look.Colors);
                Assert.Equal(new[] { (int)body, (int)headSkin }, selectedLook.Look.Skins);
                Assert.Equal(new[] { (int)scale }, selectedLook.Look.Scales);
                Assert.Equal(sex == 1 ? Gender.Female : Gender.Male,
                    Assert.IsType<CharacterLookComplementCaseBaseInformation>(selectedLook.ComplementCase).Value.Gender);
                // Creation/login is not a disconnection boundary. Only the known
                // current connection date is sent; no fresh timestamp is invented.
                Assert.Empty(selectedLook.LastDisconnectionDate);
                Assert.Equal(character.LastConnection, selectedLook.LastConnectionDate);
                var mapLook = MapActorMessages.Player(character, 245, 1, account).ActorInformation!.Look;
                Assert.Equal(Indexed.Select(value => (int)value), mapLook.Colors);
                Assert.Equal(new[] { (int)body, (int)headSkin }, mapLook.Skins);
                Assert.Equal(new[] { (int)scale }, mapLook.Scales);
                var preview = WardrobeMessages.LookChanged(pipe.Session, character).Look!;
                Assert.Equal(Indexed.Select(value => (int)value), preview.Colors);
                Assert.Equal(new[] { (int)body, (int)headSkin }, preview.Skins);
                Assert.Equal(new[] { (int)scale }, preview.Scales);
                var appearance = WardrobeMessages.Live.Draft(pipe.Session, character);
                Assert.Equal(Rgb, appearance.Colors!.Colors.Select(value => (long)value));
                Assert.Equal(preview.Colors, appearance.EntityLook!.Colors);
                Assert.Equal(preview.Skins, appearance.EntityLook.Skins);
                Assert.Equal(preview.Scales, appearance.EntityLook.Scales);
                foreach (var outfit in WardrobeMessages.Live.Snapshot(SessionContext.Current, character, Outfits.Of(character.Id)).Outfits)
                {
                    Assert.Equal(Rgb, outfit.Colors!.Colors.Select(value => (long)value));
                    Assert.Equal(head, outfit.HeadId);
                    Assert.Equal(Indexed.Select(value => (int)value), outfit.EntityLook!.Colors);
                    Assert.Equal(new[] { (int)body, (int)headSkin }, outfit.EntityLook.Skins);
                    Assert.Equal(new[] { (int)scale }, outfit.EntityLook.Scales);
                }
                Assert.Contains("2=#E80006", CharacterLookBuilder.Drawable(character));
            }
            finally
            {
                using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
                db.Open();
                try
                {
                    using var outfits = db.CreateCommand();
                    outfits.CommandText = "DELETE FROM CharacterOutfits WHERE CharacterId IN " +
                                          "(SELECT Id FROM Characters WHERE AccountId = $a);";
                    outfits.Parameters.AddWithValue("$a", account);
                    outfits.ExecuteNonQuery();
                }
                catch (SqliteException)
                {
                    // a base the outfits never reached
                }
                using var delete = db.CreateCommand();
                delete.CommandText = @"
                    DELETE FROM CharacterItems WHERE CharacterId IN (SELECT Id FROM Characters WHERE AccountId = $a);
                    DELETE FROM Characters WHERE AccountId = $a;";
                delete.Parameters.AddWithValue("$a", account);
                delete.ExecuteNonQuery();
            }
        }

        [Theory]
        [MemberData(nameof(BreedSexIds))]
        public void Default_slots_and_black_do_not_shift_a_later_custom_colour(int breed, int sex)
        {
            var defaults = BreedLookCatalog.Get(breed, sex).Colors;
            long[] colors = { -1, 0, -1, 0xD30006, -1, -1 };
            Assert.Equal(new long[]
            {
                0x01000000 | defaults[0], 0x02000000, 0x03000000 | defaults[2],
                0x04D30006, 0x05000000 | defaults[4], 0x06000000 | defaults[5]
            }, CharacterLookBuilder.CreationColors(breed, sex, colors));
            Assert.Equal(CharacterLookBuilder.IndexedColors(breed, sex),
                CharacterLookBuilder.CreationColors(breed, sex, new long[] { -1, -1, -1, -1, -1, -1 }));
            Assert.Equal(CharacterLookBuilder.IndexedColors(breed, sex),
                CharacterLookBuilder.CreationColors(breed, sex, Array.Empty<long>()));
        }

        // Read the expectations independently from the client-derived catalogues, not from the
        // production lookup under test. New catalogue entries automatically become test cases.
        public static IEnumerable<object[]> BreedSexPairs()
        {
            using var breeds = JsonDocument.Parse(File.ReadAllText(Paths.BreedLooksJson));
            using var heads = JsonDocument.Parse(File.ReadAllText(Paths.HeadsJson));
            foreach (var breed in breeds.RootElement.EnumerateObject())
            foreach (var gender in breed.Value.EnumerateObject())
            {
                int breedId = int.Parse(breed.Name);
                int sex = gender.Name == "female" ? 1 : 0;
                yield return new object[]
                {
                    breedId, sex, heads.RootElement.GetProperty("defaults").GetProperty($"{breedId}_{sex}").GetInt32(),
                    gender.Value.GetProperty("skins")[0].GetInt64(), gender.Value.GetProperty("scales")[0].GetInt64()
                };
            }
        }

        public static IEnumerable<object[]> CatalogueHeads()
        {
            using var breeds = JsonDocument.Parse(File.ReadAllText(Paths.BreedLooksJson));
            using var heads = JsonDocument.Parse(File.ReadAllText(Paths.HeadsJson));
            foreach (var head in heads.RootElement.GetProperty("heads").EnumerateObject())
            {
                int breed = head.Value.GetProperty("breed").GetInt32();
                int sex = head.Value.GetProperty("gender").GetInt32();
                var body = breeds.RootElement.GetProperty(breed.ToString()).GetProperty(sex == 1 ? "female" : "male");
                yield return new object[]
                {
                    breed, sex, int.Parse(head.Name), head.Value.GetProperty("skin").GetInt64(),
                    body.GetProperty("skins")[0].GetInt64(), body.GetProperty("scales")[0].GetInt64()
                };
            }
        }

        public static IEnumerable<object[]> BreedSexIds() => BreedSexPairs().Select(row => row.Take(2).ToArray());
        public static IEnumerable<object[]> DefaultHeads() => BreedSexPairs().Select(row => row.Take(3).ToArray());

        [Theory]
        [MemberData(nameof(CatalogueHeads))]
        public void Every_catalogue_head_keeps_its_skin_body_and_palette(
            int breed, int sex, int head, long headSkin, long body, long scale)
        {
            var character = new DbCharacter
            {
                Breed = breed, Sex = sex, HeadId = head,
                Colors = CharacterColors.FromRgb(Rgb)
            };
            AssertLook(CharacterLookBuilder.BuildLook(character), body, scale, headSkin);
            var listed = Assert.Single(CharacterListMessages.Live.Snapshot(new[] { character }).Characters);
            var basic = Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(listed.ComplementCase).Value;
            var look = Assert.IsType<CharacterBasicInformationComplementCaseCharacterLook>(basic.ComplementCase).Value.Look;
            Assert.Equal(Indexed.Select(value => (int)value), look.Colors);
            Assert.Equal(new[] { (int)body, (int)headSkin }, look.Skins);
            Assert.Equal(new[] { (int)scale }, look.Scales);
        }

        [Theory]
        [MemberData(nameof(DefaultHeads))]
        public void Missing_heads_fall_back_to_the_selected_class_and_sex(int breed, int sex, int head)
        {
            using var heads = JsonDocument.Parse(File.ReadAllText(Paths.HeadsJson));
            long expected = heads.RootElement.GetProperty("heads").GetProperty(head.ToString()).GetProperty("skin").GetInt64();
            foreach (int missing in new[] { 0, -1, int.MaxValue })
                Assert.Equal(expected, HeadTable.SkinFor(missing, breed, sex));
        }

        [Fact]
        public void Existing_creations_with_bare_RGB_are_read_with_their_slot_indices()
        {
            string lookHex = Convert.ToHexString(Pb.New().Packed(1, Rgb).Var(2, 3).Var(3, 1).Build());
            Assert.Equal(Rgb.Select(value => (int?)value),
                Rgb.Select((_, index) => CharacterColorsMigration.DecodeColor(lookHex, index + 1)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not hex")]
        [InlineData("0A0180")]
        [InlineData("2218A28B9B0FCBE5F615A4E1B91992A6C820888CA028F5B7CB34")]
        public void Missing_or_unrecognized_look_uses_the_breed_palette(string? look)
        {
            var character = new DbCharacter { Breed = 18, Sex = 1 };
            Assert.All(Enumerable.Range(1, 6), slot => Assert.Null(CharacterColorsMigration.DecodeColor(look, slot)));
            Assert.Equal(CharacterLookBuilder.IndexedColors(18, 1), CharacterLookBuilder.SavedColors(character));
        }

        [Fact]
        public void Saved_indexed_colours_keep_their_explicit_slots()
        {
            long[] colors = { 0x02000000, 0x04D30006 };
            var character = new DbCharacter
            {
                Breed = 18, Sex = 1,
                Colors = CharacterColors.FromIndexed(colors)
            };
            var saved = CharacterLookBuilder.SavedColors(character);
            Assert.Equal(6, saved.Count);
            Assert.Equal(colors[0], saved[1]);
            Assert.Equal(colors[1], saved[3]);
        }

        private static void AssertLook(byte[] look, long body, long scale, long headSkin)
        {
            Assert.Equal(Indexed, Packed(At(look, 1)));
            Assert.Equal(new[] { body, headSkin }, Packed(At(look, 6)));
            Assert.Equal(new[] { scale }, Packed(At(look, 5)));
        }

        private static byte[] At(byte[] message, params int[] path)
        {
            foreach (int number in path)
                message = ProtoMessage.Parse(message).Fields.First(f => f.FieldNumber == number && f.WireType == 2).BytesValue;
            return message;
        }

        private static long[] Packed(byte[] bytes)
        {
            var values = new List<long>();
            using var input = new CodedInputStream(bytes);
            while (!input.IsAtEnd) values.Add(input.ReadInt64());
            return values.ToArray();
        }
    }
}
