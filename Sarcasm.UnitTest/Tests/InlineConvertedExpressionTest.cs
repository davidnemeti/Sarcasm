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

using Sarcasm.DomainCore;
using Sarcasm.GrammarAst;

using Bouquet = Sarcasm.UnitTest.InlineListElementTest.Bouquet;
using BouquetGrammar = Sarcasm.UnitTest.InlineListElementTest.BouquetGrammar;
using RibbonColor = Sarcasm.UnitTest.InlineListElementTest.RibbonColor;

namespace Sarcasm.UnitTest
{
    /// <summary>
    /// Tests conversions (QVal/QRef, ConvertValue) of an unnamed, inline expression instead of a named nonterminal, where the expression cannot be
    /// the bnfterm of the conversion as it is: it either has alternatives, e.g. <c>(B.RED | B.WHITE | B.YELLOW).QVal(RibbonColor.Yellow)</c>,
    /// or it binds a member, e.g. <c>(B.LEFT_ANGLE + B.IDENTIFIER.BindTo(B.Flower, t => t.Name) + B.RIGHT_ANGLE).QRef()</c>.
    /// Such a conversion should work the very same way as the conversion of a named nonterminal, where the rule of the nonterminal is that expression.
    /// </summary>
    /// <remarks>
    /// Formerly the optional value of an expression with alternatives became a plain Irony nonterminal without AST, so parsing ended with an error message
    /// and with the default value, while the converted value of such an expression could not be unparsed. A bound member got into the rule of the conversion
    /// as it was, so parsing ended with a syntax error.
    /// Every test goes through the whole way: building the grammar, creating the parser, parsing with AST creation, and unparsing.
    /// </remarks>
    [TestClass]
    public class InlineConvertedExpressionTest : CommonTest
    {
        protected const string category = "InlineConvertedExpressionTest";

        #region Inline expression with alternatives

        [TestMethod]
        [TestCategory(category)]
        public void InlineAlternatives_OptionalValue()
        {
            CheckRibbonColor(
                B => (B.RED | B.WHITE | B.YELLOW).QVal(RibbonColor.Yellow).BindTo(B.Bouquet, t => t.RibbonColor),
                isOptional: true
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void InlineAlternatives_ConvertValue_Typesafe()
        {
            CheckRibbonColor(
                B => (B.RED | B.WHITE | B.YELLOW)
                    .ConvertValue(_ribbonColor => new List<RibbonColor>() { _ribbonColor }, _ribbonColors => _ribbonColors.Single())
                    .BindTo(B.Bouquet, t => t.RibbonColors)
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void InlineAlternatives_ConvertValue_TypelessConvertedToTypesafe()
        {
            CheckRibbonColor(
                B => ((BnfiTermConversion)B.RED | (BnfiTermConversion)B.WHITE | (BnfiTermConversion)B.YELLOW)
                    .ConvertValue<RibbonColor>(_ribbonColor => (RibbonColor)_ribbonColor, _ribbonColor => _ribbonColor)
                    .BindTo(B.Bouquet, t => t.RibbonColor)
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void InlineAlternatives_ConvertValue_Typeless()
        {
            CheckRibbonColor(
                B => ((BnfiTermConversion)B.RED | (BnfiTermConversion)B.WHITE | (BnfiTermConversion)B.YELLOW)
                    .ConvertValue(_ribbonColor => _ribbonColor, _ribbonColor => _ribbonColor)
                    .BindTo(B.Bouquet, t => t.RibbonColor)
                );
        }

        #endregion

        #region Inline expression of one single bnfterm

        /// <summary>
        /// The expression consists of one single bnfterm, so that bnfterm is converted.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineSingleBnfTerm_OptionalValue()
        {
            CheckRibbonColor(
                B => ((BnfiExpressionConversion<RibbonColor>)B.AnyRibbonColor).QVal(RibbonColor.Yellow).BindTo(B.Bouquet, t => t.RibbonColor),
                B => B.AnyRibbonColor.Rule = B.RED | B.WHITE | B.YELLOW,
                isOptional: true
                );
        }

        #endregion

        #region Inline expression with bound member (the expression would be the rule of a record if it had a named nonterminal)

        [TestMethod]
        [TestCategory(category)]
        public void InlineExpressionWithMember_OptionalValue()
        {
            CheckFlower(
                B => (B.LEFT_ANGLE + B.IDENTIFIER.BindTo(B.Flower, t => t.Name) + B.RIGHT_ANGLE).QRef().BindTo(B.Bouquet, t => t.OwnMainFlower),
                isOptional: true
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void InlineExpressionWithMember_ConvertValue()
        {
            CheckFlower(
                B => (B.LEFT_ANGLE + B.IDENTIFIER.BindTo(B.Flower, t => t.Name) + B.RIGHT_ANGLE)
                    .ConvertValue(_flower => ReferenceFactory.Get(_flower), _flowerReference => _flowerReference.Target)
                    .BindTo(B.Bouquet, t => t.MainFlower)
                );
        }

        /// <summary>
        /// The converted bnfterm is one single bound member, without any other bnfterm.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineMember_OptionalValue()
        {
            CheckFlower(
                B => B.IDENTIFIER.BindTo(B.Flower, t => t.Name).QRef().BindTo(B.Bouquet, t => t.OwnMainFlower),
                flowerFormat: "{0}",
                isOptional: true
                );
        }

        /// <summary>
        /// The converted bnfterm is one single bound member, without any other bnfterm.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void InlineMember_ConvertValue()
        {
            CheckFlower(
                B => B.IDENTIFIER.BindTo(B.Flower, t => t.Name)
                    .ConvertValue(_flower => ReferenceFactory.Get(_flower), _flowerReference => _flowerReference.Target)
                    .BindTo(B.Bouquet, t => t.MainFlower),
                flowerFormat: "{0}"
                );
        }

        #endregion

        #region Named nonterminal (the very same conversions, but the expression is the rule of a named nonterminal): this is the reference behavior

        [TestMethod]
        [TestCategory(category)]
        public void NamedNonTerminal_OptionalValue()
        {
            CheckRibbonColor(
                B => B.AnyRibbonColor.QVal(RibbonColor.Yellow).BindTo(B.Bouquet, t => t.RibbonColor),
                B => B.AnyRibbonColor.Rule = B.RED | B.WHITE | B.YELLOW,
                isOptional: true
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void NamedNonTerminal_ConvertValue_Typesafe()
        {
            CheckRibbonColor(
                B => B.AnyRibbonColor
                    .ConvertValue(_ribbonColor => new List<RibbonColor>() { _ribbonColor }, _ribbonColors => _ribbonColors.Single())
                    .BindTo(B.Bouquet, t => t.RibbonColors),
                B => B.AnyRibbonColor.Rule = B.RED | B.WHITE | B.YELLOW
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void NamedNonTerminal_WithMember_OptionalValue()
        {
            CheckFlower(
                B => B.Flower.QRef().BindTo(B.Bouquet, t => t.OwnMainFlower),
                B => B.Flower.Rule = B.LEFT_ANGLE + B.IDENTIFIER.BindTo(B.Flower, t => t.Name) + B.RIGHT_ANGLE,
                isOptional: true
                );
        }

        [TestMethod]
        [TestCategory(category)]
        public void NamedNonTerminal_WithMember_ConvertValue()
        {
            CheckFlower(
                B => B.Flower
                    .ConvertValue(_flower => ReferenceFactory.Get(_flower), _flowerReference => _flowerReference.Target)
                    .BindTo(B.Bouquet, t => t.MainFlower),
                B => B.Flower.Rule = B.LEFT_ANGLE + B.IDENTIFIER.BindTo(B.Flower, t => t.Name) + B.RIGHT_ANGLE
                );
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Goes through the whole way with a grammar that binds the ribbon color of the bouquet as specified by <paramref name="bindRibbonColor"/>,
        /// see <see cref="InlineBoundExpressionTest.CheckBouquet"/>.
        /// </summary>
        /// <param name="bindRibbonColor">Creates the bnfterm of the ribbon color of the bouquet, and binds it to a member of the bouquet.</param>
        /// <param name="setExtraRules">Sets the rules of the further nonterminals, if there are any.</param>
        /// <param name="isOptional">Indicates whether the ribbon color is optional. The default ribbon color should be yellow.</param>
        private static void CheckRibbonColor(Func<BouquetGrammar.BnfTerms, Member<Bouquet>> bindRibbonColor, Action<BouquetGrammar.BnfTerms> setExtraRules = null, bool isOptional = false)
        {
            Func<Bouquet, string> getRibbonColor = bouquet => (bouquet.RibbonColors != null ? bouquet.RibbonColors.Single() : bouquet.RibbonColor).ToString().ToLower();

            InlineBoundExpressionTest.CheckBouquet(bindRibbonColor, getRibbonColor, setExtraRules, valueText: "white", expectedValue: "white");
            InlineBoundExpressionTest.CheckBouquet(bindRibbonColor, getRibbonColor, setExtraRules, valueText: "red", expectedValue: "red");

            if (isOptional)
                InlineBoundExpressionTest.CheckBouquet(bindRibbonColor, getRibbonColor, setExtraRules, valueText: string.Empty, expectedValue: "yellow");
        }

        /// <summary>
        /// Goes through the whole way with a grammar that binds the flower of the bouquet as specified by <paramref name="bindFlower"/>,
        /// see <see cref="InlineBoundExpressionTest.CheckBouquet"/>.
        /// </summary>
        /// <param name="bindFlower">Creates the bnfterm of the flower of the bouquet, and binds it to a member of the bouquet.</param>
        /// <param name="setExtraRules">Sets the rules of the further nonterminals, if there are any.</param>
        /// <param name="flowerFormat">The format of the flower in the source text.</param>
        /// <param name="isOptional">Indicates whether the flower is optional.</param>
        private static void CheckFlower(Func<BouquetGrammar.BnfTerms, Member<Bouquet>> bindFlower, Action<BouquetGrammar.BnfTerms> setExtraRules = null,
            string flowerFormat = "< {0} >", bool isOptional = false)
        {
            const string noFlower = "<<no flower>>";

            Func<Bouquet, string> getFlowerName = bouquet =>
                bouquet.OwnMainFlower != null ? bouquet.OwnMainFlower.Name :
                bouquet.MainFlower != null ? bouquet.MainFlower.Target.Name :
                noFlower;

            InlineBoundExpressionTest.CheckBouquet(bindFlower, getFlowerName, setExtraRules, valueText: string.Format(flowerFormat, "tulip"), expectedValue: "tulip");

            if (isOptional)
                InlineBoundExpressionTest.CheckBouquet(bindFlower, getFlowerName, setExtraRules, valueText: string.Empty, expectedValue: noFlower);
        }

        #endregion
    }
}
