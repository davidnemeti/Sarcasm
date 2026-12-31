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
using Sarcasm.DomainCore;
using Sarcasm.GrammarAst;

namespace Sarcasm.UnitTest
{
    [TestClass]
    public partial class ParserTest : CommonTest
    {
        protected const string category = "ParserTest";

        protected readonly static string expectedAstDir = Path.Combine(expectedResultsDir, @"ASTs");
        protected readonly static string actualAstTreesDir = Path.Combine(actualResultsDir, @"ASTs");

        [ClassInitialize]
        public static void InitializeParser(TestContext testContext)
        {
            CommonTest.InitializeParser();

            Directory.CreateDirectory(actualAstTreesDir);
        }

        protected void ParseFileSaveAstAndCheck(NonTerminal root, string parseFileName)
        {
            string actualAstContent = ParseFileAndCheck(root, parseFileName).RootAstValue.ToJson();
            SaveAstAndCheck(actualAstContent, parseFileName);
        }

        protected void ParseFileSaveAstAndCheckTS<TRoot>(INonTerminal<TRoot> root, string parseFileName)
        {
            string actualAstContent = ParseFileAndCheckTS(root, parseFileName).RootAstValue.ToJson();
            SaveAstAndCheck(actualAstContent, parseFileName);
        }

        protected void ParseFileSaveAstAndCheck(string parseFileName)
        {
            string actualAstContent = ParseFileAndCheck(parseFileName).RootAstValue.ToJson();
            SaveAstAndCheck(actualAstContent, parseFileName);
        }

        private void SaveAstAndCheck(string actualAstContent, string parseFileName)
        {
            string astFileName = Path.GetFileNameWithoutExtension(parseFileName) + ".json";
            string actualAstPath = Path.Combine(actualAstTreesDir, astFileName);

            File.WriteAllText(actualAstPath, actualAstContent);

            string expectedAstPath = Path.Combine(expectedAstDir, astFileName);
            string expectedAstContent = File.ReadAllText(expectedAstPath);

#if !NET48
            expectedAstContent = expectedAstContent.Replace("mscorlib", "System.Private.CoreLib");
#endif

            // NOTE: Assert.AreEqual handles format string incorrectly (.NET bug), that's why we use string.Format here
            Assert.AreEqual(expectedAstContent, actualAstContent, string.Format("Expected and actual parsed tree differs for file: '{0}'", parseFileName));
        }

        protected string ParseFileToAstAndCheck(NonTerminal root, string parseFileName)
        {
            return ParseFileAndCheck(root, parseFileName).RootAstValue.ToJson();
        }

        protected string ParseFileToAstAndCheckTS<TRoot>(INonTerminal<TRoot> root, string parseFileName)
        {
            return ParseFileAndCheckTS(root, parseFileName).RootAstValue.ToJson();
        }

        protected string ParseTextToAstAndCheck(NonTerminal root, string sourceText, string parseFileName = null)
        {
            return ParseTextAndCheck(root, sourceText, parseFileName).RootAstValue.ToJson();
        }

        protected string ParseTextToAstAndCheckTS<TRoot>(INonTerminal<TRoot> root, string sourceText, string parseFileName = null)
        {
            return ParseTextAndCheckTS(root, sourceText, parseFileName).RootAstValue.ToJson();
        }

        #region Unsuccessful parse (there is no parse tree root, thus there should not be an AST either)

        [TestMethod]
        [TestCategory(category)]
        public void Parse_SyntaxError_RootAstValueIsNull()
        {
            var parseTree = parser.Parse("this is not a program");

            Assert.IsTrue(parseTree.HasErrors(), "The parse should have been unsuccessful");
            Assert.AreEqual(ParseTreeStatus.Error, parseTree.Status);
            Assert.IsNull(parseTree.Root);
            Assert.IsNull(parseTree.RootAstValue);
        }

        [TestMethod]
        [TestCategory(category)]
        public void Parse_SyntaxError_RootAstValueIsNull_Typeless()
        {
            var parseTree = parser.Parse("this is not a program", (NonTerminal)B.Program);

            Assert.IsTrue(parseTree.HasErrors(), "The parse should have been unsuccessful");
            Assert.AreEqual(ParseTreeStatus.Error, parseTree.Status);
            Assert.IsNull(parseTree.Root);
            Assert.IsNull(parseTree.RootAstValue);
        }

        [TestMethod]
        [TestCategory(category)]
        public void Parse_SyntaxError_RootAstValueThrows_ValueType()
        {
            var parseTree = parser.Parse("this is not an operator", B.BinaryOperator);

            Assert.IsTrue(parseTree.HasErrors(), "The parse should have been unsuccessful");
            Assert.AreEqual(ParseTreeStatus.Error, parseTree.Status);
            Assert.IsNull(parseTree.Root);

            // NOTE: the root is an enum, so the missing AST cannot be returned as null
            Assert.ThrowsException<InvalidOperationException>(() => parseTree.RootAstValue);
        }

        #endregion

        #region Comment which cannot be attached to the nearest AST value

        // NOTE: the function has no return type, so the comment follows a bnfterm that has null as its AST value in the very same line
        private const string sourceTextWithCommentAfterMissingReturnType =
            "program HelloWorld\n" +
            "\n" +
            "function Foo() (@ comment @) begin\n" +
            "    return 0;\n" +
            "end\n" +
            "\n" +
            "begin\n" +
            "    WriteLn(1);\n" +
            "end.";

        [TestMethod]
        [TestCategory(category)]
        public void Parse_CommentAfterNullAstValue_IsAttachedToParent()
        {
            var parseTree = parser.Parse(sourceTextWithCommentAfterMissingReturnType);

            Assert.IsFalse(parseTree.HasErrors(), "The parse should have been successful");

            var function = parseTree.RootAstValue.Functions.Single();

            Assert.IsNull(function.ReturnType);

            var comments = function.GetComments();

            Assert.IsNotNull(comments, "The comment should have been attached to the function");
            Assert.AreEqual(0, comments.Left.Count);
            Assert.AreEqual(1, comments.Right.Count);
            Assert.AreEqual("comment", comments.Right[0].TextLines.Single().Trim());
        }

        [TestMethod]
        [TestCategory(category)]
        public void Parse_CommentWithoutAst_IsOmitted()
        {
            var grammarWithoutAst = new globalMiniPL::MiniPL.Grammars.GrammarP() { AstCreation = AstCreation.NoAst };
            var parserWithoutAst = Sarcasm.Parsing.MultiParser.Create(grammarWithoutAst);

            var parseTree = parserWithoutAst.Parse(sourceTextWithCommentAfterMissingReturnType);

            Assert.IsFalse(parseTree.HasErrors(), "The parse should have been successful");
            Assert.IsNotNull(parseTree.Root);
            Assert.IsNull(parseTree.RootAstValue, "There should not be an AST if the AST creation is turned off");
        }

        #endregion

        #region Parents and comments of the AST values

        [TestMethod]
        [TestCategory(category)]
        public void Parse_AstValues_HaveParents()
        {
            var parseTree = parser.Parse(sourceTextWithCommentAfterMissingReturnType);

            Assert.IsFalse(parseTree.HasErrors(), "The parse should have been successful");

            var program = parseTree.RootAstValue;
            var function = program.Functions.Single();

            Assert.IsNull(program.GetDirectParent(), "The root should not have a parent");
            Assert.IsNull(program.GetParent(), "The root should not have a parent");
            Assert.AreSame(program, program.GetRoot());

            Assert.AreSame(program, program.Functions.GetDirectParent());

            Assert.AreSame(program.Functions, function.GetDirectParent(), "The direct parent of an item should be its container");
            Assert.AreSame(program, function.GetParent(), "The parent of an item should be the owner of its container");
            Assert.AreSame(program, function.GetRoot());

            Assert.AreSame(function, function.Name.GetDirectParent());
            Assert.AreSame(function, function.Name.GetParent());
            Assert.AreSame(program, function.Name.GetRoot());

            Assert.IsNull(function.Name.GetComments(), "An AST value can have a parent without having any comment");
        }

        /// <summary>
        /// An expression is a choice which just passes up the AST value of its child,
        /// so the very same AST value belongs to more than one node of the parse tree (to a node and to its child as well).
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void Parse_AstValuePassedUpByChoice_IsNotParentOfItself()
        {
            foreach (string sourceText in new[] { "1 + 2 * 3", "5", "-x", "Fibonacci(1)" })
            {
                object expression = ParseTextAndCheck(B.Expression, sourceText).RootAstValue;

                Assert.IsNull(expression.GetDirectParent(), string.Format("The root should not have a parent (not even itself) for: '{0}'", sourceText));
                Assert.IsNull(expression.GetParent(), string.Format("The root should not have a parent (not even itself) for: '{0}'", sourceText));
                Assert.AreSame(expression, expression.GetRoot());
            }

            var binaryExpression = (globalMiniPL::Expr.DomainDefinitions.BinaryExpression)ParseTextAndCheck(B.Expression, "1 + 2").RootAstValue;

            Assert.AreSame(binaryExpression, binaryExpression.Term1.GetDirectParent());
            Assert.AreSame(binaryExpression, binaryExpression.Term2.GetDirectParent());
            Assert.AreSame(binaryExpression, binaryExpression.Term1.GetRoot());

            // NOTE: the value of a return statement is passed up by the very same choice, but it has a real parent there
            var function = parser.Parse(sourceTextWithCommentAfterMissingReturnType).RootAstValue.Functions.Single();
            var returnStatement = (globalMiniPL::MiniPL.DomainDefinitions.Return)function.Body.Single();

            Assert.AreSame(returnStatement, returnStatement.Value.GetDirectParent());
            Assert.AreSame(function.Body, returnStatement.GetDirectParent());
        }

        [TestMethod]
        [TestCategory(category)]
        public void Parse_ObjectUnknownToParser_HasNoParentAndNoComments()
        {
            foreach (object obj in new object[] { new object(), new Name { Value = "foo" }, 5 })
            {
                Assert.IsNull(obj.GetComments());
                Assert.IsNull(obj.GetDirectParent());
                Assert.IsNull(obj.GetParent());
                Assert.AreSame(obj, obj.GetRoot());
            }
        }

        #endregion

        #region Conversion of the parse tree

        [TestMethod]
        [TestCategory(category)]
        public void Parse_TypesafeParseTree_ConvertsToIronyParseTree()
        {
            var parseTree = ParseFileAndCheckTS(B.Expression, "Binary1.expr");

            Irony.Parsing.ParseTree ironyParseTree = parseTree;
            Irony.Parsing.ParseTree ironyParseTreeOfTypeless = (Sarcasm.Parsing.ParseTree)parseTree;

            Assert.IsNotNull(ironyParseTree);
            Assert.AreSame(ironyParseTreeOfTypeless, ironyParseTree, "The typesafe and the typeless parse tree should be converted to the very same Irony parse tree");
            Assert.AreSame(parseTree.Root, ironyParseTree.Root);
        }

        #endregion

        #region Source without any content (it can be parsed successfully if the root is nullable)

        [TestMethod]
        [TestCategory(category)]
        public void Parse_EmptySource_RootAstValueIsEmpty()
        {
            foreach (string sourceText in new[] { string.Empty, " \n " })
            {
                var parseTree = parser.Parse(sourceText, GetNullableListAsRoot());

                Assert.IsFalse(parseTree.HasErrors(), "The parse should have been successful");
                Assert.AreEqual(ParseTreeStatus.Parsed, parseTree.Status);

                var rootAstValue = (System.Collections.IEnumerable)parseTree.RootAstValue;

                Assert.IsNotNull(rootAstValue);
                Assert.IsFalse(rootAstValue.Cast<object>().Any(), "The list should be empty");
            }
        }

        [TestMethod]
        [TestCategory(category)]
        public void Parse_CommentOnlySource_RootAstValueIsEmptyWithComment()
        {
            var parseTree = parser.Parse("\n(@ nothing but a comment @)", GetNullableListAsRoot());

            Assert.IsFalse(parseTree.HasErrors(), "The parse should have been successful");
            Assert.AreEqual(ParseTreeStatus.Parsed, parseTree.Status);

            var rootAstValue = (System.Collections.IEnumerable)parseTree.RootAstValue;

            Assert.IsNotNull(rootAstValue);
            Assert.IsFalse(rootAstValue.Cast<object>().Any(), "The list should be empty");

            var comments = rootAstValue.GetComments();

            Assert.IsNotNull(comments, "The comment should have been attached to the AST value of the root");
            Assert.AreEqual(0, comments.Left.Count);
            Assert.AreEqual(1, comments.Right.Count);
            Assert.AreEqual("nothing but a comment", comments.Right[0].TextLines.Single().Trim());
            Assert.AreEqual(1, comments.Right[0].LineIndexDistanceFromOwner, "The comment is in the second line of the source");
        }

        /// <summary>
        /// Gets a list of the grammar which can be empty, so that an empty source can be parsed with it as the root.
        /// </summary>
        private static NonTerminal GetNullableListAsRoot()
        {
            return parser.GetMainParser().Language.GrammarData.NonTerminals
                .OfType<BnfiTermCollection>()
                .First(bnfiTermCollection => bnfiTermCollection.Flags.IsSet(TermFlags.IsNullable));
        }

        #endregion
    }
}
