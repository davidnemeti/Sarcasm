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

namespace Sarcasm.UnitTest
{
    /// <summary>
    /// Tests lists (StarList/PlusList) which have an unnamed, inline expression as their element instead of a named nonterminal,
    /// e.g. <c>(B.LEFT_ANGLE + B.FlowerByName() + B.RIGHT_ANGLE).StarList(B.COMMA)</c>. Such a list should work the very same way
    /// as the list which has a named nonterminal as its element, where the rule of the nonterminal is that expression.
    /// </summary>
    /// <remarks>
    /// Formerly such a list was built and parsed without any error, but every element except the first one was silently missing from the AST.
    /// Every test goes through the whole way: building the grammar, creating the parser, parsing with AST creation, and unparsing.
    /// </remarks>
    [TestClass]
    public class InlineListElementTest : CommonTest
    {
        protected const string category = "InlineListElementTest";

        #region Inline element (delimiter + converted identifier + delimiter)

        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_Typesafe_StarList()
        {
            CheckBouquets(
                ListKind.Star,
                B => (B.LEFT_ANGLE + B.FlowerByName() + B.RIGHT_ANGLE).StarList(B.COMMA).BindTo(B.Bouquet, t => t.Flowers)
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_Typesafe_PlusList()
        {
            CheckBouquets(
                ListKind.Plus,
                B => (B.LEFT_ANGLE + B.FlowerByName() + B.RIGHT_ANGLE).PlusList(B.COMMA).BindTo(B.Bouquet, t => t.Flowers)
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_TypelessConvertedToTypesafe_StarList()
        {
            CheckBouquets(
                ListKind.Star,
                B => ((BnfTerm)B.LEFT_ANGLE + (BnfTerm)B.FlowerByName() + B.RIGHT_ANGLE).StarList<Reference<Flower>>(B.COMMA).BindTo(B.Bouquet, t => t.Flowers)
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_TypelessConvertedToTypesafe_PlusList()
        {
            CheckBouquets(
                ListKind.Plus,
                B => ((BnfTerm)B.LEFT_ANGLE + (BnfTerm)B.FlowerByName() + B.RIGHT_ANGLE).PlusList<Reference<Flower>>(B.COMMA).BindTo(B.Bouquet, t => t.Flowers)
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_Typeless_StarList()
        {
            CheckBouquets(
                ListKind.Star,
                B => ((BnfTerm)B.LEFT_ANGLE + (BnfTerm)B.FlowerByName() + B.RIGHT_ANGLE).StarListTL(typeof(Reference<Flower>), B.COMMA).BindTo(B.Bouquet, t => t.Flowers)
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_Typeless_PlusList()
        {
            CheckBouquets(
                ListKind.Plus,
                B => ((BnfTerm)B.LEFT_ANGLE + (BnfTerm)B.FlowerByName() + B.RIGHT_ANGLE).PlusListTL(typeof(Reference<Flower>), B.COMMA).BindTo(B.Bouquet, t => t.Flowers)
                );
        }

        #endregion

        #region Named element (the very same lists, but the expression is the rule of a named nonterminal): this is the reference behavior

        [TestMethod]
        [TestCategory(category)]
        public void NamedElement_Typesafe_StarList()
        {
            CheckBouquets(
                ListKind.Star,
                B => B.FlowerReference.StarList(B.COMMA).BindTo(B.Bouquet, t => t.Flowers),
                B => B.FlowerReference.Rule = B.LEFT_ANGLE + B.FlowerByName() + B.RIGHT_ANGLE
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void NamedElement_Typesafe_PlusList()
        {
            CheckBouquets(
                ListKind.Plus,
                B => B.FlowerReference.PlusList(B.COMMA).BindTo(B.Bouquet, t => t.Flowers),
                B => B.FlowerReference.Rule = B.LEFT_ANGLE + B.FlowerByName() + B.RIGHT_ANGLE
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void NamedElement_TypelessConvertedToTypesafe_StarList()
        {
            CheckBouquets(
                ListKind.Star,
                B => ((BnfTerm)B.FlowerReference).StarList<Reference<Flower>>(B.COMMA).BindTo(B.Bouquet, t => t.Flowers),
                B => B.FlowerReference.RuleRaw = (BnfTerm)B.LEFT_ANGLE + (BnfTerm)B.FlowerByName() + B.RIGHT_ANGLE
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void NamedElement_TypelessConvertedToTypesafe_PlusList()
        {
            CheckBouquets(
                ListKind.Plus,
                B => ((BnfTerm)B.FlowerReference).PlusList<Reference<Flower>>(B.COMMA).BindTo(B.Bouquet, t => t.Flowers),
                B => B.FlowerReference.RuleRaw = (BnfTerm)B.LEFT_ANGLE + (BnfTerm)B.FlowerByName() + B.RIGHT_ANGLE
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void NamedElement_Typeless_StarList()
        {
            CheckBouquets(
                ListKind.Star,
                B => B.FlowerReference.StarListTL(typeof(Reference<Flower>), B.COMMA).BindTo(B.Bouquet, t => t.Flowers),
                B => B.FlowerReference.RuleRaw = (BnfTerm)B.LEFT_ANGLE + (BnfTerm)B.FlowerByName() + B.RIGHT_ANGLE
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void NamedElement_Typeless_PlusList()
        {
            CheckBouquets(
                ListKind.Plus,
                B => B.FlowerReference.PlusListTL(typeof(Reference<Flower>), B.COMMA).BindTo(B.Bouquet, t => t.Flowers),
                B => B.FlowerReference.RuleRaw = (BnfTerm)B.LEFT_ANGLE + (BnfTerm)B.FlowerByName() + B.RIGHT_ANGLE
                );
        }

        #endregion

        #region Inline element (other forms of the expression and of the list)

        /// <summary>
        /// The list itself is a named nonterminal, and the list with the inline element is contracted into it.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_OfNamedList()
        {
            CheckBouquets(
                ListKind.Star,
                B => B.FlowerReferences.BindTo(B.Bouquet, t => t.Flowers),
                B => B.FlowerReferences.Rule = (B.LEFT_ANGLE + B.FlowerByName() + B.RIGHT_ANGLE).StarList(B.COMMA)
                );
        }

        /// <summary>
        /// The expression consists of one single bnfterm, so that bnfterm becomes the element of the list.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_OfOneSingleBnfTerm()
        {
            CheckBouquets(
                ListKind.Star,
                B => ((BnfiExpressionConversion<Reference<Flower>>)B.FlowerReference).StarList(B.COMMA).BindTo(B.Bouquet, t => t.Flowers),
                B => B.FlowerReference.Rule = B.LEFT_ANGLE + B.FlowerByName() + B.RIGHT_ANGLE
                );
        }

        /// <summary>
        /// The value is the last bnfterm of the expression. (Formerly this was the only form which was parsed well, but it was unparsed wrongly from right to left.)
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_ValueAtTheEnd()
        {
            CheckBouquets(
                ListKind.Star,
                B => (B.LEFT_ANGLE + B.FlowerByName()).StarList(B.COMMA).BindTo(B.Bouquet, t => t.Flowers),
                itemFormat: "< {0}"
                );
        }

        /// <summary>
        /// The value of the expression comes from a record (the expression would be the rule of a choice if it had a named nonterminal).
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_WithRecord()
        {
            CheckBouquets(
                ListKind.Star,
                B => (B.LEFT_ANGLE + B.Flower + B.RIGHT_ANGLE).StarList(B.COMMA).BindTo(B.Bouquet, t => t.OwnFlowers),
                B => B.Flower.Rule = B.IDENTIFIER.BindTo(B.Flower, t => t.Name),
                getItems: bouquet => bouquet.OwnFlowers.Select(flower => flower.Name)
                );
        }

        /// <summary>
        /// The expression binds a member (the expression would be the rule of a record if it had a named nonterminal).
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_WithMember()
        {
            CheckBouquets(
                ListKind.Plus,
                B => (B.LEFT_ANGLE + B.IDENTIFIER.BindTo(B.Flower, t => t.Name) + B.RIGHT_ANGLE).PlusList(B.COMMA).BindTo(B.Bouquet, t => t.OwnFlowers),
                getItems: bouquet => bouquet.OwnFlowers.Select(flower => flower.Name)
                );
        }

        /// <summary>
        /// The element is one single bound member, without any other bnfterm (it would be the rule of a record if it had a named nonterminal).
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_OfOneSingleMember()
        {
            CheckBouquets(
                ListKind.Plus,
                B => B.IDENTIFIER.BindTo(B.Flower, t => t.Name).PlusList(B.COMMA).BindTo(B.Bouquet, t => t.OwnFlowers),
                getItems: bouquet => bouquet.OwnFlowers.Select(flower => flower.Name),
                itemFormat: "{0}"
                );
        }

        /// <summary>
        /// The expression has more alternatives.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineElement_WithAlternatives()
        {
            CheckBouquets(
                ListKind.Star,
                B => (B.RED | B.WHITE | B.YELLOW).StarList(B.COMMA).BindTo(B.Bouquet, t => t.RibbonColors),
                getItems: bouquet => bouquet.RibbonColors.Select(ribbonColor => ribbonColor.ToString().ToLower()),
                itemFormat: "{0}",
                items: new[] { "red", "white", "red" }
                );
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Goes through the whole way with a grammar that binds the items of the bouquet as specified by <paramref name="bindItems"/>:
        /// builds the grammar, creates the parser, parses bouquets with AST creation, and unparses the parsed bouquets.
        /// </summary>
        /// <param name="listKind">The kind of the list which is created by <paramref name="bindItems"/>.</param>
        /// <param name="bindItems">Creates the list of the items of the bouquet, and binds it to a member of the bouquet.</param>
        /// <param name="setExtraRules">Sets the rules of the further nonterminals, if there are any.</param>
        /// <param name="getItems">Gets the parsed items of the bouquet as texts. The default is the names of the flowers.</param>
        /// <param name="itemFormat">The format of an item in the source text.</param>
        /// <param name="items">The items of the bouquet with the most items. Bouquets with fewer items are being checked as well.</param>
        private static void CheckBouquets(
            ListKind listKind,
            Func<BouquetGrammar.BnfTerms, Member<Bouquet>> bindItems,
            Action<BouquetGrammar.BnfTerms> setExtraRules = null,
            Func<Bouquet, IEnumerable<string>> getItems = null,
            string itemFormat = "< {0} >",
            string[] items = null)
        {
            getItems = getItems ?? (bouquet => bouquet.Flowers.Select(flower => flower.NameRef.Value));
            items = items ?? new[] { "tulip", "daffodil", "iris" };

            // 1. building the grammar
            var bouquetGrammar = new BouquetGrammar(bindItems, setExtraRules);

            // 2. creating the parser (it throws an exception on grammar errors and conflicts)
            MultiParser<Bouquet> bouquetParser = MultiParser.Create(bouquetGrammar);

            Assert.IsTrue(bouquetParser.GrammarErrorLevel <= GrammarErrorLevel.Info, "Grammar error(s):\n{0}", string.Join("\n", bouquetParser.GrammarErrors));

            var bouquetUnparser = new Unparser(bouquetGrammar);

            int minItemCount = listKind == ListKind.Star ? 0 : 1;

            for (int itemCount = items.Length; itemCount >= minItemCount; itemCount--)
            {
                string[] expectedItems = items.Take(itemCount).ToArray();

                // NOTE: this is the very same format that the default formatter of the unparser produces (the utokens are separated by a single space)
                string sourceText = string.Format("bouquet Spring : {0}", string.Join(" , ", expectedItems.Select(item => string.Format(itemFormat, item)))).TrimEnd();

                // 3. parsing with AST creation
                ParseTree<Bouquet> parseTree = bouquetParser.Parse(sourceText);

                string parserMessages = string.Join("\n", parseTree.ParserMessages.Select(parserMessage => string.Format("{0}: {1}", parserMessage.Location, parserMessage.Message)));

                Assert.IsFalse(parseTree.HasErrors(), "Parser errors for '{0}':\n{1}", sourceText, parserMessages);
                Assert.AreEqual(ParseTreeStatus.Parsed, parseTree.Status, "Parser errors for '{0}':\n{1}", sourceText, parserMessages);

                Bouquet bouquet = parseTree.RootAstValue;

                Assert.IsNotNull(bouquet, "No AST has been created for '{0}'", sourceText);
                Assert.AreEqual("Spring", bouquet.Name, "Wrong name of bouquet for '{0}'", sourceText);

                Assert.AreEqual(
                    expected: string.Join(", ", expectedItems),
                    actual: string.Join(", ", getItems(bouquet)),
                    message: string.Format("Wrong items of bouquet in the AST for '{0}'", sourceText)
                    );

                // 4. unparsing
                foreach (Unparser.Direction direction in new[] { Unparser.Direction.LeftToRight, Unparser.Direction.RightToLeft })
                {
                    var utokens = bouquetUnparser.Unparse(bouquet, direction);

                    if (direction == Unparser.Direction.RightToLeft)
                        utokens = utokens.Reverse();

                    string unparsedSourceText = utokens.AsText(bouquetUnparser);

                    Assert.AreEqual(expected: sourceText, actual: unparsedSourceText, message: string.Format("Original and unparsed text differs ({0})", direction));
                }
            }
        }

        #endregion

        #region Domain

        public class Flower
        {
            public string Name { get; set; }
        }

        public enum RibbonColor { Red, White, Yellow }

        public class Bouquet
        {
            public string Name { get; set; }

            // NOTE: only one of the followings is bound by a grammar
            public IList<Reference<Flower>> Flowers { get; set; }
            public IList<Flower> OwnFlowers { get; set; }
            public IList<RibbonColor> RibbonColors { get; set; }
            public Reference<Flower> MainFlower { get; set; }
            public Flower OwnMainFlower { get; set; }
            public RibbonColor RibbonColor { get; set; }
        }

        public class BouquetDomain : Domain<Bouquet>
        {
        }

        #endregion

        #region Grammar

        /// <summary>
        /// A bouquet looks like this: <c>bouquet Spring : &lt; tulip &gt; , &lt; daffodil &gt; , &lt; iris &gt;</c>
        /// </summary>
        /// <remarks>
        /// The list of the items of the bouquet (i.e. the part after the colon) is specified by the tests.
        /// </remarks>
        public class BouquetGrammar : Sarcasm.GrammarAst.Grammar<Bouquet>
        {
            public class BnfTerms
            {
                internal BnfTerms(TerminalFactoryS TerminalFactoryS)
                {
                    this.BOUQUET = TerminalFactoryS.CreateKeyTerm("bouquet");
                    this.COLON = TerminalFactoryS.CreateKeyTerm(":");
                    this.COMMA = TerminalFactoryS.CreateKeyTerm(",");
                    this.LEFT_ANGLE = TerminalFactoryS.CreateKeyTerm("<");
                    this.RIGHT_ANGLE = TerminalFactoryS.CreateKeyTerm(">");

                    this.RED = TerminalFactoryS.CreateKeyTerm("red", RibbonColor.Red);
                    this.WHITE = TerminalFactoryS.CreateKeyTerm("white", RibbonColor.White);
                    this.YELLOW = TerminalFactoryS.CreateKeyTerm("yellow", RibbonColor.Yellow);

                    this.IDENTIFIER = TerminalFactoryS.CreateIdentifier();
                }

                public readonly BnfiTermRecord<Bouquet> Bouquet = new BnfiTermRecord<Bouquet>();
                public readonly BnfiTermRecord<Flower> Flower = new BnfiTermRecord<Flower>();
                public readonly BnfiTermConversion<Reference<Flower>> FlowerReference = new BnfiTermConversion<Reference<Flower>>();
                public readonly BnfiTermCollection<List<Reference<Flower>>, Reference<Flower>> FlowerReferences = new BnfiTermCollection<List<Reference<Flower>>, Reference<Flower>>();
                public readonly BnfiTermConversion<RibbonColor> AnyRibbonColor = new BnfiTermConversion<RibbonColor>();

                public readonly BnfiTermKeyTerm BOUQUET;
                public readonly BnfiTermKeyTerm COLON;
                public readonly BnfiTermKeyTerm COMMA;
                public readonly BnfiTermKeyTerm LEFT_ANGLE;
                public readonly BnfiTermKeyTerm RIGHT_ANGLE;

                public readonly BnfiTermConversion<RibbonColor> RED;
                public readonly BnfiTermConversion<RibbonColor> WHITE;
                public readonly BnfiTermConversion<RibbonColor> YELLOW;

                public readonly BnfiTermConversion<string> IDENTIFIER;

                /// <summary>
                /// Converts the identifier to a reference by name. It creates a new bnfterm on each call, just like when calling ConvertValue inline.
                /// </summary>
                public BnfiTermConversion<Reference<Flower>> FlowerByName()
                {
                    return IDENTIFIER.ConvertValue(
                        _identifier => ReferenceFactory.Get<Flower>(new NameRef(_identifier)),
                        _flowerReference => _flowerReference.NameRef.Value
                        );
                }
            }

            public readonly BnfTerms B;

            public BouquetGrammar(Func<BnfTerms, Member<Bouquet>> bindItems, Action<BnfTerms> setExtraRules = null)
                : base(new BouquetDomain())
            {
                B = new BnfTerms(new TerminalFactoryS(this));

                this.Root = B.Bouquet;

                B.Bouquet.Rule =
                    B.BOUQUET
                    + B.IDENTIFIER.BindTo(B.Bouquet, t => t.Name)
                    + B.COLON
                    + bindItems(B)
                    ;

                if (setExtraRules != null)
                    setExtraRules(B);
            }

            protected override UnparseControl GetUnparseControl()
            {
                return UnparseControl.Create(this, new Formatter(this));
            }
        }

        #endregion
    }
}
