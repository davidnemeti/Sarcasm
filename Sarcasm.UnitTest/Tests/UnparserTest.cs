#region License
/*
    This file is part of Sarcasm.

    Copyright 2012-2013 Dávid Németi

    Sarcasm is free software: you can redistribute it and/or modify
    it under the terms of the GNU Lesser General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Sarcasm is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU Lesser General Public License for more details.

    You should have received a copy of the GNU Lesser General Public License
    along with Sarcasm.  If not, see <http://www.gnu.org/licenses/>.
*/
#endregion

extern alias globalMiniPL;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Irony.Parsing;
using Sarcasm.GrammarAst;
using Sarcasm.Unparsing;

namespace Sarcasm.UnitTest
{
    [TestClass]
    public partial class UnparserTest : CommonTest
    {
        protected const string category = "UnparserTest";

        protected readonly static string actualUnparsedFilesDir = Path.Combine(actualResultsDir, @"Unparsed files");

        protected static Unparser unparser;
        protected static Formatter formatterDefault { get { return CommonTest.grammar.UnparseControl.DefaultFormatter; } }
        protected static Formatter formatter2;
        protected static Formatter formatter3;

        [ClassInitialize]
        public static void InitializeUnparser(TestContext testContext)
        {
            CommonTest.InitializeParser();
            Directory.CreateDirectory(actualUnparsedFilesDir);
            unparser = new Unparser(grammar);

            formatter2 = new SpecialFormatter(grammar) { IndentEmptyLines = false };
            formatter3 = new SpecialFormatter(grammar) { IndentEmptyLines = true };

            grammar.UnparseControl.ClearPrecedenceBasedParenthesesForExpressions();     // we want to test the automatic parentheses stuff
        }

        protected void ReunparseCheck(NonTerminal root, string parseFileName, bool leftToRight)
        {
            string sourceText = File.ReadAllText(GetParseFilePath(parseFileName));
            object astRootValue = ParseTextAndCheck(root, sourceText, parseFileName).RootAstValue;
            ReunparseCheck(root, astRootValue, sourceText, parseFileName, leftToRight);
        }

        protected void ReunparseCheckTS<TRoot>(INonTerminal<TRoot> root, string parseFileName, bool leftToRight)
        {
            string sourceText = File.ReadAllText(GetParseFilePath(parseFileName));
            TRoot astRootValue = ParseTextAndCheckTS(root, sourceText, parseFileName).RootAstValue;
            ReunparseCheck(root.AsNonTerminal(), astRootValue, sourceText, parseFileName, leftToRight);
        }

        private void ReunparseCheck<TRoot>(NonTerminal root, TRoot astRootValue, string originalSourceText, string parseFileName, bool leftToRight)
        {
            var utokens = unparser.Unparse(astRootValue, root, leftToRight ? Unparser.Direction.LeftToRight : Unparser.Direction.RightToLeft);

            if (!leftToRight)
                utokens = utokens.Reverse();

            string unparsedSourceText = utokens.AsText(unparser);

            string actualUnparsedFilePath = Path.Combine(actualUnparsedFilesDir, parseFileName);
            File.WriteAllText(actualUnparsedFilePath, unparsedSourceText);

            // NOTE: Assert.AreEqual handles format string incorrectly (.NET bug), that's why we use string.Format here
            Assert.AreEqual(expected: originalSourceText, actual: unparsedSourceText, message: string.Format("Original and unparsed text differs for file: '{0}'", parseFileName));
        }

        /// <summary>
        /// A number literal can consist of more than one utoken (the prefix of its base, the number itself, the suffix of its type).
        /// These utokens should be in the same order in the text regardless of the direction of the unparse.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void Unparse_NumberLiteralsWithPrefixOrSuffix_InBothDirections()
        {
            const string sourceText = "#x1f + 2.5D * #b101 - #o17 + 3M";

            unparser.Formatter = formatterDefault;
            unparser.EnableParallelProcessing = false;

            object expression = ParseTextAndCheck(B.Expression, sourceText).RootAstValue;

            ReunparseCheck(B.Expression, expression, sourceText, "NumberLiteralsWithPrefixOrSuffix.expr", leftToRight: true);
            ReunparseCheck(B.Expression, expression, sourceText, "NumberLiteralsWithPrefixOrSuffix.expr", leftToRight: false);
        }

        [TestMethod]
        [TestCategory(category)]
        public void Unparse_QuotedDataLiteralWithDifferentStartAndEndSymbols_InBothDirections()
        {
            UnparseLiteralCheck(
                new QuotedValueLiteral("quoted", "<", ">", TypeCode.String),
                "abc",
                "<abc>",
                Formatter.QuotedValueLiteralStartSymbol, Formatter.DataLiteralContent, Formatter.QuotedValueLiteralEndSymbol
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void Unparse_DsvLiteralWithTerminator_InBothDirections()
        {
            UnparseLiteralCheck(
                new DsvLiteral("dsv", TypeCode.String, ","),
                "abc",
                "abc,",
                Formatter.DataLiteralContent, Formatter.DsvLiteralTerminator
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void Unparse_StringLiteral_InBothDirections()
        {
            UnparseLiteralCheck(
                new StringLiteral("string", "'"),
                "abc",
                "'abc'",
                Formatter.StringLiteralStartSymbol, Formatter.StringLiteralContent, Formatter.StringLiteralEndSymbol
                );
        }

        /// <summary>
        /// A literal can consist of more than one utoken (e.g. start symbol, content, end symbol). These utokens (thus the text and
        /// the discriminators as well) should be in the same order regardless of the direction of the unparse.
        /// </summary>
        private void UnparseLiteralCheck(Terminal literal, object astValue, string expectedText, params Discriminator[] expectedDiscriminators)
        {
            unparser.Formatter = formatterDefault;
            unparser.EnableParallelProcessing = false;

            foreach (Unparser.Direction direction in new[] { Unparser.Direction.LeftToRight, Unparser.Direction.RightToLeft })
            {
                List<Utoken> utokens = unparser.Unparse(astValue, literal, direction).ToList();

                if (direction == Unparser.Direction.RightToLeft)
                    utokens.Reverse();

                List<Discriminator> discriminators = utokens.Select(utoken => utoken.Discriminator).Where(discriminator => discriminator != null).ToList();

                Assert.AreEqual(expectedText, utokens.AsText(unparser), string.Format("Wrong text when unparsing in direction {0}", direction));
                CollectionAssert.AreEqual(expectedDiscriminators, discriminators, string.Format("Wrong order of discriminators when unparsing in direction {0}", direction));
            }
        }

        /// <summary>
        /// The AST value is unparsed with an inline expression (which puts the expression between parentheses) instead of a nonterminal.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void Unparse_WithInlineExpression_InBothDirections()
        {
            object expression = ParseTextAndCheckTS(B.Expression, "1 + 2").RootAstValue;
            BnfExpression parenthesizedExpression = (BnfTerm)B.LEFT_PAREN + (BnfTerm)B.Expression + B.RIGHT_PAREN;

            string unparsedLeftToRight = unparser.Unparse(expression, parenthesizedExpression, Unparser.Direction.LeftToRight).AsText(unparser);
            string unparsedRightToLeft = unparser.Unparse(expression, parenthesizedExpression, Unparser.Direction.RightToLeft).Reverse().AsText(unparser);

            Assert.AreEqual("(1 + 2)", unparsedLeftToRight, "Wrong text when unparsing from left to right");
            Assert.AreEqual("(1 + 2)", unparsedRightToLeft, "Wrong text when unparsing from right to left");
        }

        private class SpecialFormatter : globalMiniPL::MiniPL.Grammars.GrammarP.Formatter
        {
            public SpecialFormatter(globalMiniPL::MiniPL.Grammars.GrammarP grammar)
                : base(grammar)
            {
            }

            public override void GetUtokensAround(UnparsableAst target, out InsertedUtokens leftInsertedUtokens, out InsertedUtokens rightInsertedUtokens)
            {
                base.GetUtokensAround(target, out leftInsertedUtokens, out rightInsertedUtokens);

                if (target.BnfTerm == B.Statement)
                    leftInsertedUtokens = new[] { UtokenInsert.NewLine(), UtokenInsert.NewLine() };
            }
        }
    }
}
