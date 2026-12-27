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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Irony.Parsing;
using Sarcasm.DomainCore;
using Sarcasm.GrammarAst;
using Sarcasm.Parsing;
using Sarcasm.Unparsing;

using Bouquet = Sarcasm.UnitTest.InlineListElementTest.Bouquet;
using BouquetGrammar = Sarcasm.UnitTest.InlineListElementTest.BouquetGrammar;
using Flower = Sarcasm.UnitTest.InlineListElementTest.Flower;

namespace Sarcasm.UnitTest
{
    /// <summary>
    /// Tests members which are bound (BindTo) to an unnamed, inline expression instead of a named nonterminal,
    /// e.g. <c>(B.LEFT_ANGLE + B.FlowerByName() + B.RIGHT_ANGLE).BindTo(B.Bouquet, t => t.MainFlower)</c>. Such a member should work
    /// the very same way as the member which is bound to a named nonterminal, where the rule of the nonterminal is that expression.
    /// </summary>
    /// <remarks>
    /// Formerly such an expression became a plain Irony nonterminal without AST, so parsing ended with an error message, and unparsing threw an exception.
    /// Every test goes through the whole way: building the grammar, creating the parser, parsing with AST creation, and unparsing.
    /// </remarks>
    [TestClass]
    public class InlineBoundExpressionTest : CommonTest
    {
        protected const string category = "InlineBoundExpressionTest";

        #region Inline expression (delimiter + converted identifier + delimiter)

        [TestMethod]
        [TestCategory(category)]
        public void InlineExpression_Typesafe()
        {
            CheckBouquet(
                B => (B.LEFT_ANGLE + B.FlowerByName() + B.RIGHT_ANGLE).BindTo(B.Bouquet, t => t.MainFlower),
                bouquet => bouquet.MainFlower.NameRef.Value
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void InlineExpression_Typeless()
        {
            CheckBouquet(
                B => ((BnfTerm)B.LEFT_ANGLE + (BnfTerm)B.FlowerByName() + B.RIGHT_ANGLE).BindTo_(B.Bouquet, t => t.MainFlower),
                bouquet => bouquet.MainFlower.NameRef.Value
                );
        }

        #endregion

        #region Named nonterminal (the very same members, but the expression is the rule of a named nonterminal): this is the reference behavior

        [TestMethod]
        [TestCategory(category)]
        public void NamedNonTerminal_Typesafe()
        {
            CheckBouquet(
                B => B.FlowerReference.BindTo(B.Bouquet, t => t.MainFlower),
                bouquet => bouquet.MainFlower.NameRef.Value,
                B => B.FlowerReference.Rule = B.LEFT_ANGLE + B.FlowerByName() + B.RIGHT_ANGLE
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void NamedNonTerminal_Typeless()
        {
            CheckBouquet(
                B => ((BnfTerm)B.FlowerReference).BindTo_(B.Bouquet, t => t.MainFlower),
                bouquet => bouquet.MainFlower.NameRef.Value,
                B => B.FlowerReference.RuleRaw = (BnfTerm)B.LEFT_ANGLE + (BnfTerm)B.FlowerByName() + B.RIGHT_ANGLE
                );
        }

        #endregion

        #region Inline expression (other forms of the expression)

        /// <summary>
        /// The expression consists of one single bnfterm, so the member is bound to that bnfterm.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineExpression_OfOneSingleBnfTerm()
        {
            CheckBouquet(
                B => ((BnfiExpressionConversion<Reference<Flower>>)B.FlowerReference).BindTo(B.Bouquet, t => t.MainFlower),
                bouquet => bouquet.MainFlower.NameRef.Value,
                B => B.FlowerReference.Rule = B.LEFT_ANGLE + B.FlowerByName() + B.RIGHT_ANGLE
                );
        }

        /// <summary>
        /// The value of the expression comes from a record (the expression would be the rule of a choice if it had a named nonterminal).
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineExpression_WithRecord()
        {
            CheckBouquet(
                B => (B.LEFT_ANGLE + B.Flower + B.RIGHT_ANGLE).BindTo(B.Bouquet, t => t.OwnMainFlower),
                bouquet => bouquet.OwnMainFlower.Name,
                B => B.Flower.Rule = B.IDENTIFIER.BindTo(B.Flower, t => t.Name)
                );
        }

        /// <summary>
        /// The expression binds a member itself (the expression would be the rule of a record if it had a named nonterminal).
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineExpression_WithMember()
        {
            CheckBouquet(
                B => (B.LEFT_ANGLE + B.IDENTIFIER.BindTo(B.Flower, t => t.Name) + B.RIGHT_ANGLE).BindTo(B.Bouquet, t => t.OwnMainFlower),
                bouquet => bouquet.OwnMainFlower.Name
                );
        }

        /// <summary>
        /// The member is bound to one single bound member, without any other bnfterm (it would be the rule of a record if it had a named nonterminal).
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineExpression_OfOneSingleMember()
        {
            CheckBouquet(
                B => B.IDENTIFIER.BindTo(B.Flower, t => t.Name).BindTo(B.Bouquet, t => t.OwnMainFlower),
                bouquet => bouquet.OwnMainFlower.Name,
                valueText: "tulip"
                );
        }

        /// <summary>
        /// The expression has more alternatives.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineExpression_WithAlternatives()
        {
            CheckBouquet(
                B => (B.RED | B.WHITE | B.YELLOW).BindTo(B.Bouquet, t => t.RibbonColor),
                bouquet => bouquet.RibbonColor.ToString().ToLower(),
                valueText: "white",
                expectedValue: "white"
                );
        }

        /// <summary>
        /// The value of the expression comes from a list, i.e. the delimiters around the list are parts of the bound expression.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineExpression_WithList()
        {
            CheckBouquet(
                B => (B.LEFT_ANGLE + B.FlowerByName().StarList(B.COMMA) + B.RIGHT_ANGLE).BindTo(B.Bouquet, t => t.Flowers),
                bouquet => string.Join(", ", bouquet.Flowers.Select(flower => flower.NameRef.Value)),
                valueText: "< tulip , daffodil , iris >",
                expectedValue: "tulip, daffodil, iris"
                );

            CheckBouquet(
                B => (B.LEFT_ANGLE + B.FlowerByName().StarList(B.COMMA) + B.RIGHT_ANGLE).BindTo(B.Bouquet, t => t.Flowers),
                bouquet => string.Join(", ", bouquet.Flowers.Select(flower => flower.NameRef.Value)),
                valueText: "< >",
                expectedValue: ""
                );
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Goes through the whole way with a grammar that binds a value of the bouquet as specified by <paramref name="bindValue"/>:
        /// builds the grammar, creates the parser, parses a bouquet with AST creation, and unparses the parsed bouquet.
        /// </summary>
        /// <param name="bindValue">Creates the bnfterm of the value of the bouquet, and binds it to a member of the bouquet.</param>
        /// <param name="getValue">Gets the parsed value of the bouquet as text.</param>
        /// <param name="setExtraRules">Sets the rules of the further nonterminals, if there are any.</param>
        /// <param name="valueText">The value in the source text.</param>
        /// <param name="expectedValue">The expected text of the parsed value.</param>
        internal static void CheckBouquet(
            Func<BouquetGrammar.BnfTerms, Member<Bouquet>> bindValue,
            Func<Bouquet, string> getValue,
            Action<BouquetGrammar.BnfTerms> setExtraRules = null,
            string valueText = "< tulip >",
            string expectedValue = "tulip")
        {
            // 1. building the grammar
            var bouquetGrammar = new BouquetGrammar(bindValue, setExtraRules);

            // 2. creating the parser (it throws an exception on grammar errors and conflicts)
            MultiParser<Bouquet> bouquetParser = MultiParser.Create(bouquetGrammar);

            Assert.IsTrue(bouquetParser.GrammarErrorLevel <= GrammarErrorLevel.Info, "Grammar error(s):\n{0}", string.Join("\n", bouquetParser.GrammarErrors));

            // NOTE: this is the very same format that the default formatter of the unparser produces (the utokens are separated by a single space)
            string sourceText = string.Format("bouquet Spring : {0}", valueText).TrimEnd();

            // 3. parsing with AST creation
            ParseTree<Bouquet> parseTree = bouquetParser.Parse(sourceText);

            string parserMessages = string.Join("\n", parseTree.ParserMessages.Select(parserMessage => string.Format("{0}: {1}", parserMessage.Location, parserMessage.Message)));

            Assert.IsFalse(parseTree.HasErrors(), "Parser errors for '{0}':\n{1}", sourceText, parserMessages);
            Assert.AreEqual(ParseTreeStatus.Parsed, parseTree.Status, "Parser errors for '{0}':\n{1}", sourceText, parserMessages);

            Bouquet bouquet = parseTree.RootAstValue;

            Assert.IsNotNull(bouquet, "No AST has been created for '{0}'", sourceText);
            Assert.AreEqual("Spring", bouquet.Name, "Wrong name of bouquet for '{0}'", sourceText);
            Assert.AreEqual(expectedValue, getValue(bouquet), "Wrong value of bouquet in the AST for '{0}'", sourceText);

            // 4. unparsing
            var bouquetUnparser = new Unparser(bouquetGrammar);

            foreach (Unparser.Direction direction in new[] { Unparser.Direction.LeftToRight, Unparser.Direction.RightToLeft })
            {
                var utokens = bouquetUnparser.Unparse(bouquet, direction);

                if (direction == Unparser.Direction.RightToLeft)
                    utokens = utokens.Reverse();

                string unparsedSourceText = utokens.AsText(bouquetUnparser);

                Assert.AreEqual(expected: sourceText, actual: unparsedSourceText, message: string.Format("Original and unparsed text differs ({0})", direction));
            }
        }

        #endregion
    }
}
