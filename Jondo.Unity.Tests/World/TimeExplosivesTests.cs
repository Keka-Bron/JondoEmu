using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The time explosives of «La expansión godélica»: one kind at a time from the workshop, each
    /// set off by its own detonator, and out of the dimension with more than one or the wrong one.
    /// </summary>
    [Collection("MapManager")]
    public class TimeExplosivesTests : IDisposable
    {
        /// <summary>The real book back for the tests that come after.</summary>
        public void Dispose() => TimeExplosives.Forget();

        private static readonly TimeExplosives.Kind Paradoxical = new(280, 15946, 285, 15933);
        private static readonly TimeExplosives.Kind Singular = new(284, 15949, 286, 15945);

        private static TimeExplosives.Book Book() => new TimeExplosives.Book(1599, 145228295, new[] { 486770 },
            new[] { Paradoxical, Singular, new TimeExplosives.Kind(283, 15948, 287, 15942), new TimeExplosives.Kind(282, 15947, 288, 15938) },
            new[] { new TimeExplosives.Place(144442628, 487835, 9303, 0, 0),
                    new TimeExplosives.Place(144443392, 486862, 9305, 9306, -1599306) },
            new TimeExplosives.Guardians(3904, new[] { 3906, 3907, 3910 }), 130155011, 315);

        private static Func<int, int> Holding(params (int Item, int Count)[] items)
            => template => items.Where(i => i.Item == template).Sum(i => i.Count);

        [Fact]
        public void Only_one_explosive_and_its_own_detonator_set_it_off()
        {
            TimeExplosives.Use(Book());
            Assert.Equal(TimeExplosives.Verdict.Detonate, TimeExplosives.Judge(Paradoxical, Holding((15946, 1)), true));
            // The wrong detonator, or two explosives -- even both of the right kind --: thrown out.
            Assert.Equal(TimeExplosives.Verdict.Expel, TimeExplosives.Judge(Singular, Holding((15946, 1)), true));
            Assert.Equal(TimeExplosives.Verdict.Expel, TimeExplosives.Judge(Paradoxical, Holding((15946, 2)), true));
            Assert.Equal(TimeExplosives.Verdict.Expel, TimeExplosives.Judge(Paradoxical, Holding((15946, 1), (15949, 1)), true));
            // Nothing to set off, or no such detonator in the bag: nothing happens.
            Assert.Equal(TimeExplosives.Verdict.Nothing, TimeExplosives.Judge(Paradoxical, Holding(), true));
            Assert.Equal(TimeExplosives.Verdict.Nothing, TimeExplosives.Judge(Paradoxical, Holding((15946, 1)), false));
            Assert.Equal(TimeExplosives.Verdict.Nothing, TimeExplosives.Judge(null, Holding((15946, 1)), true));
        }

        [Fact]
        public void The_workshop_offers_one_kind_and_another_after_each_explosion()
        {
            TimeExplosives.Use(Book());
            var random = new Random(7);
            int first = TimeExplosives.RolledFor(1, random);
            Assert.Contains(first, Book().Kinds.Select(k => k.CraftSkill));
            Assert.Equal(first, TimeExplosives.RolledFor(1, random));
            int before = first;
            for (int i = 0; i < 20; i++)
            {
                int next = TimeExplosives.Reroll(1, random);
                Assert.NotEqual(before, next);
                Assert.Equal(next, TimeExplosives.RolledFor(1, random));
                before = next;
            }
        }

        [Fact]
        public void The_book_pairs_each_explosive_with_the_detonator_of_its_name()
        {
            string path = Paths.ContentFile(TimeExplosives.File);
            if (!File.Exists(path)) return;
            var book = TimeExplosives.Parse(File.ReadAllText(path));
            Assert.Equal(1599, book.Quest);
            Assert.Equal(4, book.Kinds.Length);
            // 280 paradójicos/285 paradójico, 284 singulares/286 singular, 283 ucrónicos/287, 282 eternos/288.
            Assert.Equal(new[] { (280, 285, 15933), (284, 286, 15945), (283, 287, 15942), (282, 288, 15938) },
                         book.Kinds.Select(k => (k.CraftSkill, k.DetonatorSkill, k.Detonator)));
            Assert.Equal(new[] { 9303, 9304, 9305 }, book.Places.Select(p => p.Objective));
            var guarded = Assert.Single(book.Places, p => p.GuardedBy != 0);
            Assert.Equal(9306, guarded.GuardedBy);
            Assert.InRange(guarded.BeatenMark, -1599999, -1599000);
        }

        [Fact]
        public void A_guarded_place_needs_its_mark()
        {
            const string json = "{\"quest\":1,\"workshop\":{\"map\":1,\"elements\":[2]},\"kinds\":[],"
                + "\"places\":[{\"map\":1,\"element\":3,\"objective\":4,\"guardedBy\":5}],"
                + "\"guardians\":{\"monster\":6,\"with\":[]},\"expelTo\":{\"map\":7,\"cell\":8}}";
            Assert.Throws<FormatException>(() => TimeExplosives.Parse(json));
        }

        [Fact]
        public void The_workshop_and_places_are_declared_with_each_kinds_skill()
        {
            TimeExplosives.Forget();
            Interactives.Initialize();
            Workshops.Initialize();
            InteractiveRegistry.Initialize();
            var book = TimeExplosives.Current;
            if (book.Quest == 0 || InteractiveRegistry.OnMap(book.WorkshopMap).Count == 0) return;   // no client data

            var workshops = InteractiveRegistry.OnMap(book.WorkshopMap).Where(i => book.WorkshopElements.Contains(i.Element.Id)).ToList();
            Assert.NotEmpty(workshops);
            foreach (var workshop in workshops)
            {
                Assert.Equal(new[] { 280, 284, 283, 282 }, workshop.Actions.Where(a => TimeExplosives.IsCraftSkill(a.SkillId)).Select(a => a.SkillId));
                var soap = Assert.Single(workshop.Actions, a => a.SkillId == 279);
                Assert.Equal(InteractiveActionKind.Workshop, soap.Kind);
                Assert.Equal(workshop.Actions.Count, workshop.Actions.Select(a => a.SkillInstanceId).Distinct().Count());
            }
            foreach (var place in book.Places)
            {
                var declared = Assert.Single(InteractiveRegistry.OnMap(place.Map), i => i.Element.Id == place.Element);
                Assert.Equal(new[] { 285, 286, 287, 288 }, declared.Actions.Select(a => a.SkillId));
                Assert.All(declared.Actions, a => Assert.Equal(InteractiveActionKind.TimeDetonator, a.Kind));
            }
        }
    }
}
