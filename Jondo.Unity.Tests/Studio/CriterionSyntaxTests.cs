using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Studio
{
    public class CriterionSyntaxTests
    {
        [Theory]
        [InlineData("")]
        [InlineData("Qa=1630&Qo=10016")]
        [InlineData("(PB=1131&RV!7,n1_worldlight,0)|(POE14271&POX12)")]
        [InlineData("UnknownCode~value")]
        public void Accepts_engine_condition_shapes(string text)
            => Assert.True(CriterionSyntax.IsValid(text));

        [Theory]
        [InlineData("(Qa=1")]
        [InlineData("Qa=1|")]
        [InlineData("Qa=1)")]
        [InlineData("Qa=")]
        [InlineData("POEabc")]
        [InlineData("Qa=1&(Qf=2|)")]
        public void Rejects_incomplete_or_unparsed_expressions(string text)
            => Assert.False(CriterionSyntax.IsValid(text));

        [Theory]
        [InlineData("Qa=1|Qf=2&PL>3")]
        [InlineData("(Qa=1|Qf=2)&(POE14271|POX12)")]
        [InlineData("((PB=1131&RV!7,n1_worldlight,0)|UnknownCode~value)&Qo=7")]
        public void Parsed_groups_preserve_the_runtime_expression_semantics(string text)
        {
            Assert.True(CriterionSyntax.TryParse(text, out var group));
            string written = CriterionSyntax.Write(group);
            Assert.True(CriterionSyntax.IsValid(written));
            foreach (int mask in Enumerable.Range(0, 8))
            {
                Answer Resolve(Condition condition) => condition.Code switch
                {
                    "Qa" or "PB" or "PO" => (mask & 1) != 0 ? Answer.True : Answer.False,
                    "Qf" or "RV" or "Qo" => (mask & 2) != 0 ? Answer.True : Answer.False,
                    _ => (mask & 4) != 0 ? Answer.True : Answer.Unknown,
                };
                Assert.Equal(Criterion.Evaluate(text, Resolve), Criterion.Evaluate(written, Resolve));
            }
        }

        [Fact]
        public void Every_offered_code_has_a_localized_explanation()
        {
            Assert.Equal(CriterionCatalog.Codes.Length, CriterionCatalog.Codes.Distinct(StringComparer.Ordinal).Count());
            foreach (string code in CriterionCatalog.Codes)
                Assert.NotEqual("criterion.code." + code, Words.T("criterion.code." + code));
        }

        [Fact]
        public void Explanations_identify_item_quantity_and_unavailable_context()
        {
            string item = CriterionCatalog.Describe(new CriterionCondition { Code = "PO", Operator = '>', Value = "42,3" });
            Assert.Equal(Words.T("criterion.itemQuantity", "42", Words.T("criterion.op.>"), "3"), item);
            string raid = CriterionCatalog.Describe(new CriterionCondition { Code = "RV", Operator = '=', Value = "7,name,1" });
            Assert.Contains(Words.T("criterion.contextWarning"), raid);
        }
    }
}
