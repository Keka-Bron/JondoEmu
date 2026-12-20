using System;
using System.Linq;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Social
{
    /// <summary>
    /// Every hook a look can carry is written with its category number. A party member's sheet once
    /// carried a hook outside the three a character builds (pet, mount, aura), the writer threw, and
    /// the inviting client was disconnected.
    /// </summary>
    public sealed class LookHooksTests
    {
        private static EntityLook Bare(int bones) => new([], 1, bones, [], [], []);

        private static long[] HookNumbers(byte[] look) => ProtoMessage.Parse(look).Fields
            .Where(f => f.FieldNumber == 7)
            .Select(sub => (long)(ProtoMessage.Parse(sub.BytesValue).Fields.First(f => f.FieldNumber == 4).VarIntValue))
            .ToArray();

        [Fact]
        public void Every_client_hook_is_written_with_its_number()
        {
            var hooks = new[]
            {
                (SubEntityBindingPointCategory.HookPointCategoryPet, 1L),
                (SubEntityBindingPointCategory.HookPointCategoryMountDriver, 2L),
                (SubEntityBindingPointCategory.HookPointCategoryLiftedEntity, 3L),
                (SubEntityBindingPointCategory.HookPointCategoryBaseBackground, 4L),
                (SubEntityBindingPointCategory.HookPointCategoryBaseForeground, 6L),
                (SubEntityBindingPointCategory.HookPointCategoryUnderwaterBubbles, 7L),
                (SubEntityBindingPointCategory.Unknown9, 9L),
                (SubEntityBindingPointCategory.Unknown14, 14L),
            };
            var look = new EntityLook([], 1, 44, [], [],
                hooks.Select((hook, i) => new SubEntityInformation(Bare(100 + i), 0, hook.Item1)).ToArray());

            byte[] written = CharacterLookBuilder.WriteLook(look).Build();

            Assert.Equal(hooks.Select(hook => hook.Item2), HookNumbers(written));
        }

        [Fact]
        public void An_unused_hook_is_left_out_instead_of_failing_the_frame()
        {
            var look = new EntityLook([], 1, 44, [], [],
            [
                new SubEntityInformation(Bare(100), 0, SubEntityBindingPointCategory.HookPointCategoryUnused),
                new SubEntityInformation(Bare(101), 0, SubEntityBindingPointCategory.HookPointCategoryPet),
            ]);

            byte[] written = CharacterLookBuilder.WriteLook(look).Build();

            Assert.Equal([1L], HookNumbers(written));
        }

#if JONDO_MODERN_PROTOCOL
        /// <summary>
        /// A Beliade's dragon hangs on hook 15, which no named category covers: it travels as the
        /// number. Writing a Beliade's look for a party sheet closed the inviter's connection.
        /// </summary>
        [Fact]
        public void A_numbered_hook_travels_as_its_number()
        {
            var look = new EntityLook([], 1, 44, [], [], [new SubEntityInformation(Bare(100), 0, null, 15)]);

            byte[] written = CharacterLookBuilder.WriteLook(look).Build();

            Assert.Equal([15L], HookNumbers(written));
        }
#endif
    }
}
