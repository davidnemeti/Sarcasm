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
using Sarcasm.Parsing;
using Sarcasm.Unparsing;

using D = globalMiniPL::MiniPL.DomainDefinitions;
using DE = globalMiniPL::Expr.DomainDefinitions;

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

        /// <summary>
        /// The unparser does not unparse the AST values by recursive iterators (where the utokens of an AST value would travel through
        /// the iterators of all of its ancestors), therefore unparsing a deep AST does not overflow the stack.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void Unparse_DeeplyNestedStatements_InBothDirections()
        {
#if DEBUG
            // NOTE: a debug build traces the unparse and every line of the trace is indented by the depth, so we go less deep in order to keep the trace small
            const int depth = 50;
#else
            const int depth = 500;
#endif

            unparser.Formatter = formatterDefault;
            unparser.EnableParallelProcessing = false;

            // NOTE: the AST is built by hand (and without recursion), because the parser builds the AST recursively, so it would overflow the stack for a deep enough source

            D.Statement statement = new D.Write { Arguments = new List<DE.Expression> { new D.StringLiteral("deepest") } };

            for (int level = 1; level <= depth; level++)
            {
                statement = new D.While
                {
                    Condition = new DE.BoolLiteral(true),
                    Body = new D.StatementList { Body = new List<D.Statement> { statement } }
                };
            }

            var program = new D.Program
            {
                Name = new Name { Value = "Deep" },
                Functions = new List<D.Function>(),
                Body = new List<D.Statement> { statement }
            };

            Func<int, string> indent = level => string.Concat(Enumerable.Repeat(formatterDefault.IndentUnit, level));

            var expectedLines = new List<string> { "program Deep", "begin" };

            for (int level = 1; level <= depth; level++)
            {
                expectedLines.Add(indent(level) + "while (True) do");
                expectedLines.Add(indent(level) + "begin");
            }

            expectedLines.Add(indent(depth + 1) + "Write('deepest');");

            for (int level = depth; level >= 1; level--)
                expectedLines.Add(indent(level) + "end");

            expectedLines.Add("end.");

            string expectedText = string.Join(formatterDefault.NewLine, expectedLines);

            ReunparseCheck(B.Program, program, expectedText, "DeeplyNestedStatements.mplp", leftToRight: true);
            ReunparseCheck(B.Program, program, expectedText, "DeeplyNestedStatements.mplp", leftToRight: false);
        }

        /// <summary>
        /// The utokens around an AST value (e.g. the whitespaces inserted by the formatter) are needed only if the AST value itself has any utoken,
        /// thus there must not be anything around a list without elements. The lists are inside expressions (which are unparsed eagerly),
        /// and outside expressions (which are unparsed lazily) as well.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void Unparse_WithEmptyLists_InBothDirections()
        {
            const string expressionText = "Fibonacci() + Fibonacci(1, Fibonacci())";

            string programText = string.Join(
                formatterDefault.NewLine,
                "program HelloWorld",
                "",
                "function Greeting() : string",
                "begin",
                "    return 'hello';",
                "end",
                "",
                "begin",
                "    Greeting();",
                "    WriteLn(Greeting(), Greeting());",
                "    WriteLn();",
                "end."
                );

            object expression = ParseTextAndCheck(B.Expression, expressionText).RootAstValue;
            object program = ParseTextAndCheck(B.Program, programText).RootAstValue;

            unparser.EnableParallelProcessing = false;

            try
            {
                unparser.Formatter = formatterDefault;

                ReunparseCheck(B.Expression, expression, expressionText, "EmptyLists.expr", leftToRight: true);
                ReunparseCheck(B.Expression, expression, expressionText, "EmptyLists.expr", leftToRight: false);

                ReunparseCheck(B.Program, program, programText, "EmptyLists.mplp", leftToRight: true);
                ReunparseCheck(B.Program, program, programText, "EmptyLists.mplp", leftToRight: false);

                // with this formatter it would be visible if there were anything around the empty lists
                unparser.Formatter = new TabsAroundArgumentsFormatter(grammar);

                string expressionTextWithTabs = expressionText
                    .Replace("Fibonacci(1, Fibonacci())", "Fibonacci(\t1, Fibonacci()\t)");

                string programTextWithTabs = programText
                    .Replace("WriteLn(Greeting(), Greeting());", "WriteLn(\tGreeting(), Greeting()\t);");

                ReunparseCheck(B.Expression, expression, expressionTextWithTabs, "EmptyListsWithTabs.expr", leftToRight: true);
                ReunparseCheck(B.Expression, expression, expressionTextWithTabs, "EmptyListsWithTabs.expr", leftToRight: false);

                ReunparseCheck(B.Program, program, programTextWithTabs, "EmptyListsWithTabs.mplp", leftToRight: true);
                ReunparseCheck(B.Program, program, programTextWithTabs, "EmptyListsWithTabs.mplp", leftToRight: false);
            }
            finally
            {
                unparser.Formatter = formatterDefault;
            }
        }

        /// <summary>
        /// The unparse is lazy, so the enumeration of the utokens can be abandoned at any utoken (e.g. by First or Take),
        /// and the unparser can be used again after that.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void Unparse_AbandonedAtAnyUtoken_InBothDirections()
        {
            unparser.Formatter = formatterDefault;
            unparser.EnableParallelProcessing = false;

            string sourceText = string.Join(
                formatterDefault.NewLine,
                "program HelloWorld",
                "begin",
                "    (@ delimited comment @)",
                "    if (Compute() = 7) then",
                "        WriteLn('seven', -(1 + 2)); @@ single line comment",
                "end."
                );

            object program = ParseTextAndCheck(B.Program, sourceText).RootAstValue;

            foreach (Unparser.Direction direction in new[] { Unparser.Direction.LeftToRight, Unparser.Direction.RightToLeft })
            {
                List<string> allUtokenTexts = unparser.Unparse(program, B.Program, direction).Select(utoken => utoken.ToText(formatterDefault)).ToList();

                for (int utokenCount = 0; utokenCount <= allUtokenTexts.Count; utokenCount++)
                {
                    List<string> firstUtokenTexts = unparser.Unparse(program, B.Program, direction).Take(utokenCount).Select(utoken => utoken.ToText(formatterDefault)).ToList();

                    CollectionAssert.AreEqual(
                        allUtokenTexts.Take(utokenCount).ToList(),
                        firstUtokenTexts,
                        string.Format("Wrong utokens when taking only the first {0} utokens ({1})", utokenCount, direction)
                        );
                }
            }

            ReunparseCheck(B.Program, program, sourceText, "AbandonedAtAnyUtoken.mplp", leftToRight: true);
            ReunparseCheck(B.Program, program, sourceText, "AbandonedAtAnyUtoken.mplp", leftToRight: false);
        }

        /// <summary>
        /// A utokenizer can ask the unparser to unparse an AST value further (see UtokenValue.FurtherUnparse). The name references are inside expressions
        /// (which are unparsed eagerly), and outside expressions (which are unparsed lazily) as well.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void Unparse_WithFurtherUnparseInUtokenizer_InBothDirections()
        {
            string sourceText = string.Join(
                formatterDefault.NewLine,
                "program HelloWorld",
                "begin",
                "    x := y + 1 * z;",
                "end."
                );

            string expectedText = sourceText.Replace("x := y + 1 * z;", "X := Y + 1 * Z;");

            // the name references are unparsed in upper case by unparsing their identifiers further
            Unparser unparserWithUtokenizer = CreateUnparserWithUtokenizerForNameRef(
                sourceText,
                (grammarWithUtokenizer, reference, nameRef) =>
                {
                    var identifier = new UnparsableAst(grammarWithUtokenizer.B.IDENTIFIER, nameRef.Value.ToUpperInvariant());

                    // NOTE: the unparser does not link the AST value which is to be unparsed further, so it is the utokenizer that has to link it
                    identifier.SyntaxParent = reference;
                    identifier.LeftSibling = null;
                    identifier.RightSibling = null;

                    return UtokenValue.FurtherUnparse(identifier);
                },
                out object program
                );

            string unparsedLeftToRight = unparserWithUtokenizer.Unparse(program, Unparser.Direction.LeftToRight).AsText(unparserWithUtokenizer);
            string unparsedRightToLeft = unparserWithUtokenizer.Unparse(program, Unparser.Direction.RightToLeft).Reverse().AsText(unparserWithUtokenizer);

            Assert.AreEqual(expectedText, unparsedLeftToRight, "Wrong text when unparsing from left to right");
            Assert.AreEqual(expectedText, unparsedRightToLeft, "Wrong text when unparsing from right to left");
        }

        /// <summary>
        /// Asking the unparser to unparse nothing further is an error of the utokenizer, which must not be swallowed.
        /// </summary>
        [TestMethod]
        [TestCategory(category)]
        public void Unparse_WithFurtherUnparseOfNullInUtokenizer_Throws()
        {
            string sourceText = string.Join(
                formatterDefault.NewLine,
                "program HelloWorld",
                "begin",
                "    x := y + 1 * z;",
                "end."
                );

            Unparser unparserWithUtokenizer = CreateUnparserWithUtokenizerForNameRef(
                sourceText,
                (grammarWithUtokenizer, reference, nameRef) => UtokenValue.FurtherUnparse(null),
                out object program
                );

            Assert.ThrowsException<ArgumentNullException>(() => unparserWithUtokenizer.Unparse(program, Unparser.Direction.LeftToRight).ToList());
            Assert.ThrowsException<ArgumentNullException>(() => unparserWithUtokenizer.Unparse(program, Unparser.Direction.RightToLeft).ToList());
        }

        /// <summary>
        /// Creates an unparser for a new grammar (so the common grammar remains intact), where the name references are unparsed by the given utokenizer.
        /// </summary>
        private static Unparser CreateUnparserWithUtokenizerForNameRef(
            string sourceText,
            Func<globalMiniPL::MiniPL.Grammars.GrammarP, UnparsableAst, NameRef, UtokenValue> utokenizerForNameRef,
            out object astRootValue
            )
        {
            var grammarWithUtokenizer = new globalMiniPL::MiniPL.Grammars.GrammarP();

            grammarWithUtokenizer.B.NameRef.UtokenizerForUnparse =
                (formatProvider, reference, nameRef) => new[] { utokenizerForNameRef(grammarWithUtokenizer, reference, nameRef) };

            var parseTree = MultiParser.Create(grammarWithUtokenizer).Parse(sourceText);

            Assert.IsFalse(parseTree.HasErrors(), "Parser errors:\n{0}", string.Join("\n", parseTree.ParserMessages.Select(parserMessage => parserMessage.Message)));

            astRootValue = parseTree.RootAstValue;

            return new Unparser(grammarWithUtokenizer);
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

        /// <summary>
        /// Inserts a tab to both sides of the lists of arguments.
        /// </summary>
        private class TabsAroundArgumentsFormatter : globalMiniPL::MiniPL.Grammars.GrammarP.Formatter
        {
            public TabsAroundArgumentsFormatter(globalMiniPL::MiniPL.Grammars.GrammarP grammar)
                : base(grammar)
            {
            }

            public override void GetUtokensAround(UnparsableAst target, out InsertedUtokens leftInsertedUtokens, out InsertedUtokens rightInsertedUtokens)
            {
                base.GetUtokensAround(target, out leftInsertedUtokens, out rightInsertedUtokens);

                if (target.BnfTerm is BnfiTermCollection && (target.AstValue is IList<D.Argument> || target.AstValue is IList<DE.Expression>))
                {
                    // NOTE: the priority is high enough to win against the "no whitespace" of the parentheses
                    leftInsertedUtokens = UtokenInsert.Tab().SetPriority(10);
                    rightInsertedUtokens = UtokenInsert.Tab().SetPriority(10);
                }
            }
        }
    }
}
