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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.IO;
using System.Diagnostics;
using System.Threading;
using Irony.Parsing;
using Sarcasm.Utility;
using Sarcasm.GrammarAst;
using Sarcasm.DomainCore;

using Grammar = Sarcasm.GrammarAst.Grammar;

namespace Sarcasm.Unparsing
{
    internal delegate IEnumerable<UtokenBase> UnparseCommentDelegate(UnparsableAst owner, Comment comment);

    public sealed class Unparser : IUnparser, IPostProcessHelper
    {
        #region Tracing

        internal const string logDirectoryName = "unparse_logs";

        internal readonly static TraceSource tsUnparse = new TraceSource("UNPARSE", SourceLevels.Verbose);
        internal readonly static TraceSource tsPriorities = new TraceSource("PRIORITIES", SourceLevels.Verbose);

#if DEBUG
        static Unparser()
        {
            Directory.CreateDirectory(logDirectoryName);

            Trace.AutoFlush = true;

            tsUnparse.Listeners.Clear();
            tsUnparse.Listeners.Add(new TextWriterTraceListener(File.Create(Path.Combine(logDirectoryName, "00_unparse.log"))));

            tsPriorities.Listeners.Clear();
            tsPriorities.Listeners.Add(new TextWriterTraceListener(File.Create(Path.Combine(logDirectoryName, "priorities.log"))));
        }
#endif

        #endregion

        #region Constants

        private const Direction directionDefault = Direction.LeftToRight;
        private const bool enablePartialInvalidationDefault = false;
        private const bool enableParallelProcessingDefault = false;
        private static readonly bool multiCoreSystem = Environment.ProcessorCount > 1;
        private static readonly object dictionaryKeySafe_null = new object();

        #endregion

        #region State

        #region Immutable after initialization or public settings

        private Grammar _grammar;
        private LanguageData _language;
        private readonly UnparseControl unparseControl;
        private Func<object, Comments> astValueToComments;
        private HashSet<Comments> unparsedComments;
        public bool EnablePartialInvalidation { get; set; }
        [Obsolete("Do not use it, because it is buggy")]
        public bool EnableParallelProcessing { get; set; }
        public readonly AsyncLock Lock = new AsyncLock();
        private CancellationToken cancellationToken;
        public Formatter formatter;

        #endregion

        #region Mutable

        private FormatYielder formatYielder;
        private ExpressionUnparser expressionUnparser;
        private Direction _direction;
        private ResourceCounter parallelTaskCounter;
        private Dictionary<ConstantTerminal, Dictionary<object, string>> constantTerminalToInverseConstantTable;

        #endregion

        #endregion

        #region Settings

        public int DegreeOfParallelism
        {
            get { return parallelTaskCounter.TotalNumberOfResources; }

            set
            {
                if (value < 1 || value > Environment.ProcessorCount)
                {
                    throw new ArgumentOutOfRangeException(
                        string.Format("DegreeOfParallelism should be more than zero and no more than {0} (Environment.ProcessorCount)", Environment.ProcessorCount)
                        );
                }

                parallelTaskCounter = new ResourceCounter(totalNumberOfResources: value, initialAcquiredNumberOfResources: 1);
            }
        }

        private bool UseParallelProcessing { get { return multiCoreSystem && EnableParallelProcessing; } }

        #endregion

        #region Properties

        public Grammar Grammar
        {
            get { return _grammar; }

            private set
            {
                _grammar = value;
                _language = new LanguageData(value);
            }
        }

        public LanguageData Language { get { return _language; } }

        public Formatter Formatter
        {
            get { return formatter; }

            set
            {
                formatter = value;
                this.formatYielder = new FormatYielder(value);
            }
        }

        #endregion

        #region Construction

        public Unparser(Grammar grammar, Formatter formatter)
        {
            this.Grammar = grammar;
            this.Formatter = formatter;
            this.unparseControl = grammar.UnparseControl;
            this.expressionUnparser = new ExpressionUnparser(this, grammar.UnparseControl);
            this.EnablePartialInvalidation = enablePartialInvalidationDefault;
            this.EnableParallelProcessing = enableParallelProcessingDefault;
            this.DegreeOfParallelism = Environment.ProcessorCount;
            this.constantTerminalToInverseConstantTable = new Dictionary<ConstantTerminal, Dictionary<object, string>>();
        }

        public Unparser(Grammar grammar)
            : this(grammar, grammar.UnparseControl.DefaultFormatter)
        {
        }

        private Unparser(Unparser that)
        {
            this._grammar = that.Grammar;   // NOTE: we don't want to recalculate _language so we don't use the Grammar property setter
            this.unparseControl = that.unparseControl;
            this.astValueToComments = that.astValueToComments;
            this.unparsedComments = that.unparsedComments;
            this.EnablePartialInvalidation = that.EnablePartialInvalidation;
            this.EnableParallelProcessing = that.EnableParallelProcessing;
            this.parallelTaskCounter = that.parallelTaskCounter;
            this._direction = that._direction;
            this.cancellationToken = that.cancellationToken;
            this.constantTerminalToInverseConstantTable = that.constantTerminalToInverseConstantTable;
            this.Formatter = that.Formatter;

            // the following should be set after the constructor
            this.formatYielder = null;
            this.expressionUnparser = null;
        }

        private Unparser Spawn(FormatYielder.ChildLocation childLocation = FormatYielder.ChildLocation.Unknown)
        {
            return Spawn(child: null, childLocation: childLocation);
        }

        private Unparser Spawn(UnparsableAst child, FormatYielder.ChildLocation childLocation = FormatYielder.ChildLocation.Unknown)
        {
            Unparser spawn = new Unparser(this);
            spawn.formatYielder = this.formatYielder.Spawn(child, childLocation);
            spawn.expressionUnparser = this.expressionUnparser.Spawn(spawn);
            return spawn;
        }

        #endregion

        #region Unparse logic

        public IEnumerable<Utoken> Unparse(object astValue, Direction direction = directionDefault)
        {
            return Unparse(astValue, CancellationToken.None, direction);
        }

        public IEnumerable<Utoken> Unparse(object astValue, CancellationToken cancellationToken, Direction direction = directionDefault)
        {
            return Unparse(astValue, Grammar.Root, cancellationToken, direction);
        }

        public IEnumerable<Utoken> Unparse(object astValue, BnfTerm bnfTerm, Direction direction = directionDefault)
        {
            return Unparse(astValue, bnfTerm, CancellationToken.None, direction);
        }

        public IEnumerable<Utoken> Unparse(object astValue, BnfTerm bnfTerm, CancellationToken cancellationToken, Direction direction = directionDefault)
        {
            this.astValueToComments = astValueT => astValueT.GetComments();
            this.unparsedComments = new HashSet<Comments>();

            return _Unparse(astValue, bnfTerm, cancellationToken, direction);
        }

        private IEnumerable<Utoken> _Unparse(object astValue, BnfTerm bnfTerm, CancellationToken cancellationToken, Direction direction)
        {
            if (astValue == null)
                throw new ArgumentNullException("astValue must not be null", "astValue");

            else if (bnfTerm == null)
                throw new ArgumentNullException("bnfTerm must not be null", "bnfTerm");

            ResetMutableState();
            this.cancellationToken = cancellationToken;
            this.direction = direction;
            var root = new UnparsableAst(bnfTerm, astValue);
            root.SetAsRoot();
            return UnparseRaw(root)
                .Cook(this);
        }

        private Unparser.Direction direction
        {
            get { return this._direction; }
            set
            {
                this._direction = value;
                formatYielder.Direction = value;
            }
        }

        private void ResetMutableState()
        {
            formatYielder.ResetMutableState();
            // NOTE: expressionUnparser does ResetMutableState automatically
        }

        /*
         * The utokens of a node consist of the following parts:
         *
         *  1. the utokens before the node (see BeginUnparse)
         *  2. the utokens of the middle: the utokens of the node itself and the utokens of its descendants (see UnparseRawMiddle)
         *  3. the utokens after the node (see BeginUnparse)
         *
         * The utokens before and after the node are needed only if there is any utoken in the middle.
         *
         * NOTE that the descendants are not unparsed by recursive iterators (where the iterator of a node would iterate through and yield again
         * the utokens of its children), because then every utoken would travel through the iterators of all of its ancestors, thus the cost
         * of a single utoken would be proportional to the depth of its node. Instead, UnparseRawMiddle yields unparse steps: a step is
         * either a utoken of the node itself, or a child to be unparsed at that point, and it is the caller of UnparseRawMiddle who unparses
         * that child. UnparseRawLazy stores the nodes being unparsed in an explicit stack, and UnparseRawEager adds the utokens of all the nodes
         * to the same list, so every utoken is handed over only once, regardless of the depth of its node.
         * */

        /// <summary>
        /// Unparses <paramref name="self"/> lazily: the unparse proceeds as the returned utokens are being enumerated.
        /// </summary>
        internal IEnumerable<UtokenBase> UnparseRaw(UnparsableAst self)
        {
            IEnumerable<UtokenBase> utokensBefore;
            IEnumerable<UtokenBase> utokensAfter;

            BeginUnparse(self, out utokensBefore, out utokensAfter);

            return UnparseRawLazy(self, utokensBefore, utokensAfter);
        }

        /// <summary>
        /// Unparses <paramref name="self"/> eagerly: the utokens are added to <paramref name="utokens"/> before this method returns.
        /// </summary>
        internal void UnparseRawEager(UnparsableAst self, List<UtokenBase> utokens)
        {
            IEnumerable<UtokenBase> utokensBefore;
            IEnumerable<UtokenBase> utokensAfter;

            BeginUnparse(self, out utokensBefore, out utokensAfter);

            // we do not know yet whether there will be any utoken in the middle, so we add the utokens before, and we remove them if they turn out to be unneeded
            int indexOfUtokensBefore = utokens.Count;
            utokens.AddRange(utokensBefore);
            int indexOfUtokensMiddle = utokens.Count;

            foreach (UnparseStep step in UnparseRawMiddle(self, utokens))
            {
                if (step.IsUnparseOfChild)
                    UnparseRawEager(step.ChildToUnparse, utokens);
                else
                    utokens.Add(step.Utoken);
            }

            bool isAnyUtokenMiddle = utokens.Count > indexOfUtokensMiddle;

            if (isAnyUtokenMiddle)
                utokens.AddRange(utokensAfter);
            else
                utokens.RemoveRange(indexOfUtokensBefore, indexOfUtokensMiddle - indexOfUtokensBefore);
        }

        /// <summary>
        /// The first part of the unparse of <paramref name="self"/>, which is always executed eagerly, because FormatYielder.YieldBefore
        /// needs to be fully executed before UnparseRawMiddle. It gets the utokens before and after the middle of <paramref name="self"/>,
        /// which are needed only if there is any utoken in the middle.
        /// </summary>
        private void BeginUnparse(UnparsableAst self, out IEnumerable<UtokenBase> utokensBefore, out IEnumerable<UtokenBase> utokensAfter)
        {
            if (self == null)
                throw new ArgumentNullException("self must not be null", "self");

            else if (self.AstValue == null)
                throw new ArgumentNullException("AstValue must not be null", "self.AstValue");

            else if (self.BnfTerm == null)
                throw new ArgumentNullException("BnfTerm must not be null", "self.BnfTerm");

            if (expressionUnparser.OngoingOperatorGet)
            {
                utokensBefore = Enumerable.Empty<UtokenBase>();
                utokensAfter = Enumerable.Empty<UtokenBase>();
            }
            else
            {
                FormatYielder.Params @params;

                utokensBefore = formatYielder.YieldBefore(self, out @params);
                utokensAfter = formatYielder.YieldAfter(self, @params);
            }
        }

        private IEnumerable<UtokenBase> UnparseRawLazy(UnparsableAst root, IEnumerable<UtokenBase> utokensBeforeRoot, IEnumerable<UtokenBase> utokensAfterRoot)
        {
            // the nodes being unparsed from the outermost one (root) to the innermost one; it is used as a stack
            var ongoingUnparses = new List<OngoingUnparse>();

            /*
             * A utoken of a node is in the middle of all of its ancestors as well, therefore the nodes which already have a utoken
             * in their middle are always the outermost ones of the ongoing unparses.
             * */
            int countOfOngoingUnparsesWithUtokenInMiddle = 0;

            try
            {
                ongoingUnparses.Add(new OngoingUnparse(utokensBeforeRoot, UnparseRawMiddle(root, utokensEager: null).GetEnumerator(), utokensAfterRoot));

                while (ongoingUnparses.Count > 0)
                {
                    OngoingUnparse innermost = ongoingUnparses[ongoingUnparses.Count - 1];

                    if (innermost.StepsOfMiddle.MoveNext())
                    {
                        UnparseStep step = innermost.StepsOfMiddle.Current;

                        if (step.IsUnparseOfChild)
                        {
                            IEnumerable<UtokenBase> utokensBeforeChild;
                            IEnumerable<UtokenBase> utokensAfterChild;

                            BeginUnparse(step.ChildToUnparse, out utokensBeforeChild, out utokensAfterChild);

                            ongoingUnparses.Add(new OngoingUnparse(utokensBeforeChild, UnparseRawMiddle(step.ChildToUnparse, utokensEager: null).GetEnumerator(), utokensAfterChild));
                        }
                        else
                        {
                            // this is the first utoken in the middle of the nodes that had none so far, thus the utokens before them come first (from the outermost to the innermost)
                            for (; countOfOngoingUnparsesWithUtokenInMiddle < ongoingUnparses.Count; countOfOngoingUnparsesWithUtokenInMiddle++)
                            {
                                foreach (UtokenBase utokenBefore in ongoingUnparses[countOfOngoingUnparsesWithUtokenInMiddle].UtokensBefore)
                                    yield return utokenBefore;
                            }

                            yield return step.Utoken;
                        }
                    }
                    else
                    {
                        // the middle of the innermost node has been finished
                        bool isAnyUtokenMiddle = countOfOngoingUnparsesWithUtokenInMiddle == ongoingUnparses.Count;

                        innermost.StepsOfMiddle.Dispose();
                        ongoingUnparses.RemoveAt(ongoingUnparses.Count - 1);

                        if (isAnyUtokenMiddle)
                        {
                            countOfOngoingUnparsesWithUtokenInMiddle = ongoingUnparses.Count;

                            foreach (UtokenBase utokenAfter in innermost.UtokensAfter)
                                yield return utokenAfter;
                        }
                    }
                }
            }
            finally
            {
                // if the unparse has been interrupted (by an exception, or by not enumerating all the utokens) then there are unfinished nodes
                DisposeOngoingUnparses(ongoingUnparses);
            }
        }

        /// <summary>
        /// Disposes the ongoing unparses from the innermost to the outermost, just like recursive iterators would be disposed.
        /// </summary>
        private static void DisposeOngoingUnparses(List<OngoingUnparse> ongoingUnparses)
        {
            while (ongoingUnparses.Count > 0)
            {
                OngoingUnparse innermost = ongoingUnparses[ongoingUnparses.Count - 1];
                ongoingUnparses.RemoveAt(ongoingUnparses.Count - 1);

                try
                {
                    innermost.StepsOfMiddle.Dispose();
                }
                catch
                {
                    DisposeOngoingUnparses(ongoingUnparses);    // the outer ones should be disposed even if the disposal of an inner one fails
                    throw;
                }
            }
        }

        private IEnumerable<UtokenBase> UnparseComment(UnparsableAst owner, Comment comment)
        {
            return direction == Direction.LeftToRight
                ? _UnparseComment(owner, comment)
                : _UnparseComment(owner, comment).Reverse();
        }

        private IEnumerable<UtokenBase> _UnparseComment(UnparsableAst owner, Comment comment)
        {
            bool commentBreakUp;
            CommentKind commentKind;
            var commentTerminal = GetProperCommentTerminal(comment, out commentKind, out commentBreakUp);

            if (commentBreakUp)
            {
                return comment.TextLines.SelectMany(commentTextLine => _UnparseComment(owner, new[] { commentTextLine }, commentTerminal, CommentKind.SingleLine));
            }
            else
            {
                string[] commentTextLines = Formatter.GetDecoratedCommentTextLines(owner, comment);
                var commentUtokens = _UnparseComment(owner, commentTextLines, commentTerminal, commentKind);

                if (comment.Kind == CommentKind.SingleLine && commentKind == CommentKind.Delimited)
                    commentUtokens = commentUtokens.Concat(UtokenWhitespace.NewLine());

                return commentUtokens;
            }
        }

        private IEnumerable<UtokenBase> _UnparseComment(UnparsableAst owner, string[] commentTextLines, CommentTerminal commentTerminal, CommentKind commentKind)
        {
            yield return UtokenValue.CreateText(commentTerminal.StartSymbol, owner).SetDiscriminator(Formatter.CommentStartSymbol);
            yield return UtokenControl.NoWhitespace();

            foreach (var commentTextLine in commentTextLines.Select((commentLine, index) => new { Value = commentLine, Index = index }))
            {
                if (commentTextLine.Index > 0)
                    yield return UtokenWhitespace.NewLine();

                yield return UtokenValue.CreateText(commentTextLine.Value, owner).SetDiscriminator(Formatter.CommentContent);
            }

            yield return UtokenControl.NoWhitespace();

            if (commentKind == CommentKind.SingleLine)
            {
                /*
                 * returning a NewLine is more expressive here than returning commentTerminal.EndSymbols[0] (which is a newline string)
                 * 
                 * NOTE that this NewLine is not a simple formatting whitespace. It should be a NewLine regardless to the formatter,
                 * otherwise the source code that follows this comment will got into the comment, and this would be wrong.
                 * 
                 * NOTE that we are wrapping the NewLine in an InsertedUtokens in order to behave correctly during filtering.
                 * */
                yield return new InsertedUtokens(UtokenWhitespace.NewLine()).SetPriority(double.PositiveInfinity);
            }
            else
                yield return UtokenValue.CreateText(commentTerminal.EndSymbols[0], owner).SetDiscriminator(Formatter.CommentEndSymbol);
        }

        private CommentTerminal GetProperCommentTerminal(Comment comment, out CommentKind commentKind, out bool commentBreakUp)
        {
            var commentTerminals = Grammar.NonGrammarTerminals.OfType<CommentTerminal>();
            var matchingCommentTerminal = commentTerminals.FirstOrDefault(commentTerminal => GetCommentKind(commentTerminal) == comment.Kind);

            if (!commentTerminals.Any())
                throw new UnparseException("Grammar has no comment terminals therefore cannot unparse domain comments");

            if (matchingCommentTerminal != null)
            {
                commentKind = comment.Kind;
                commentBreakUp = false;
                return matchingCommentTerminal;     // we found a matching comment terminal
            }

            else if (comment.TextLines.Length == 1)
            {
                var commentTerminal = commentTerminals.First();     // for a comment with only one line any comment terminal would be appropriate
                commentKind = GetCommentKind(commentTerminal);
                commentBreakUp = false;
                return commentTerminal;
            }

            else
            {
                var commentTerminal = commentTerminals.First();     // choose the first one since there is not even almost proper choice
                commentKind = GetCommentKind(commentTerminal);
                commentBreakUp = true;                              // comment with multiple lines -> comment break up is inevitable
                return commentTerminal;    
            }
        }

        private CommentKind GetCommentKind(CommentTerminal commentTerminal)
        {
            return GrammarHelper.GetCommentKind(commentTerminal, Formatter.NewLine);
        }

        /// <summary>
        /// Yields the utokens of <paramref name="self"/> and the children of <paramref name="self"/> to be unparsed by the caller.
        /// In case of an eager unparse (see UnparseRawEager) <paramref name="utokensEager"/> is the list of its utokens, where
        /// the utokens of an expression are added to directly. In case of a lazy unparse (see UnparseRawLazy) it is null.
        /// </summary>
        private IEnumerable<UnparseStep> UnparseRawMiddle(UnparsableAst self, List<UtokenBase> utokensEager)
        {
            Comments comments = astValueToComments(self.AstValue);

            if (comments != null && unparsedComments.Contains(comments))
                comments = null;

            if (comments != null)
            {
                unparsedComments.Add(comments);

                foreach (UtokenBase utoken in formatYielder.YieldBeforeComments(self, comments, UnparseComment))
                    yield return utoken;
            }

            if (self.BnfTerm is KeyTerm)
            {
                tsUnparse.Debug("keyterm: [{0}]", ((KeyTerm)self.BnfTerm).Text);
                tsUnparse.Debug("SetAsLeave: {0}", self);
                self.SetAsLeave();
                yield return UtokenValue.CreateText(((KeyTerm)self.BnfTerm).Text, self);
            }
            else if (self.BnfTerm is ConstantTerminal)
            {
                string lexeme = GetLexemeByValue((ConstantTerminal)self.BnfTerm, self.AstValue);

                tsUnparse.Debug("constant_terminal: [\"{0}\" ({1})]", lexeme, self.AstValue.ToString());
                tsUnparse.Debug("SetAsLeave: {0}", self);

                self.SetAsLeave();
                yield return UtokenValue.CreateText(lexeme, self);
            }
            else if (self.BnfTerm is StringLiteral)
            {
                tsUnparse.Debug("StringLiteral: [\"{0}\"]", self.AstValue.ToString());
                tsUnparse.Debug("SetAsLeave: {0}", self);
                self.SetAsLeave();

                var stringLiteral = ((StringLiteral)self.BnfTerm);
                var subType = stringLiteral._subtypes.First();

                yield return UtokenValue.CreateText(subType.Start, self).SetDiscriminator(Formatter.StringLiteralStartSymbol);
                yield return UtokenValue.NoWhitespace();

                var stringContent = self.AstValue.ToString();

                if (stringContent.Contains(subType.End))
                {
                    if (subType.Flags.HasFlag(StringOptions.AllowsDoubledQuote))
                        stringContent = stringContent.Replace(subType.End, subType.End + subType.End);

                    else if (!subType.Flags.HasFlag(StringOptions.NoEscapes))
                        stringContent = stringContent.Replace(subType.End, stringLiteral.EscapeChar + subType.End);

                    else
                        throw new UnparseException(string.Format("string literal contains end-symbol but StringOptions.AllowsDoubledQuote is turned off and StringOptions.NoEscapes is turned on: {0}", stringContent));
                }

                yield return UtokenValue.CreateText(stringContent, self).SetDiscriminator(Formatter.StringLiteralContent);

                yield return UtokenValue.NoWhitespace();
                yield return UtokenValue.CreateText(subType.End, self).SetDiscriminator(Formatter.StringLiteralEndSymbol);
            }
            else if (self.BnfTerm is DataLiteralBase)
            {
                tsUnparse.Debug("DataLiteralBase: [\"{0}\"]", self.AstValue.ToString());
                tsUnparse.Debug("SetAsLeave: {0}", self);
                self.SetAsLeave();

                DataLiteralBase dataLiteral = (DataLiteralBase)self.BnfTerm;

                if (dataLiteral is DsvLiteral)
                {
                    yield return UtokenValue.CreateText(self).SetDiscriminator(Formatter.DataLiteralContent);

                    string terminator = ((DsvLiteral)dataLiteral).Terminator;
                    if (!string.IsNullOrEmpty(terminator))
                    {
                        yield return UtokenValue.NoWhitespace();
                        yield return UtokenValue.CreateText(((DsvLiteral)dataLiteral).Terminator, self).SetDiscriminator(Formatter.DsvLiteralTerminator);
                    }
                }

                else if (dataLiteral is QuotedValueLiteral)
                {
                    yield return UtokenValue.CreateText(((QuotedValueLiteral)dataLiteral).StartSymbol, self).SetDiscriminator(Formatter.QuotedValueLiteralStartSymbol);
                    yield return UtokenValue.NoWhitespace();

                    yield return UtokenValue.CreateText(self).SetDiscriminator(Formatter.DataLiteralContent);

                    yield return UtokenValue.NoWhitespace();
                    yield return UtokenValue.CreateText(((QuotedValueLiteral)dataLiteral).EndSymbol, self).SetDiscriminator(Formatter.QuotedValueLiteralEndSymbol);
                }

                else if (dataLiteral is FixedLengthLiteral)
                {
                    string format = "{0,-" + ((FixedLengthLiteral)dataLiteral).Length + "}";
                    string text = string.Format(Formatter.FormatProvider, format, self.AstValue);

                    yield return UtokenValue.CreateText(text, self).SetDiscriminator(Formatter.DataLiteralContent);
                }
            }
            else if (self.BnfTerm is Terminal)
            {
                tsUnparse.Debug("terminal: [\"{0}\"]", self.AstValue.ToString());
                tsUnparse.Debug("SetAsLeave: {0}", self);
                self.SetAsLeave();
                yield return UtokenValue.CreateText(self);
            }
            else if (self.BnfTerm is GrammarHint)
            {
                // GrammarHint is legal, but it does not need any unparse
            }
            else if (self.BnfTerm is BnfTerm)
            {
                tsUnparse.Debug("nonterminal: {0}", self);
                tsUnparse.Indent();

                try
                {
                    IUnparsableNonTerminal unparsableSelf = self.BnfTerm as IUnparsableNonTerminal;

                    if (unparsableSelf == null && !(self.BnfTerm is BnfExpression))
                    {
                        throw new UnparseException(string.Format("Cannot unparse '{0}' (type: '{1}'). BnfTerm '{2}' is neither an IUnparsable nor a BnfExpression.",
                            self.AstValue,
                            self.AstValue.GetType().Name,
                            self.BnfTerm.Name));
                    }

                    IEnumerable<UtokenValue> directUtokens;

                    if (unparsableSelf != null && unparsableSelf.TryGetUtokensDirectly(this, self, out directUtokens))
                    {
                        tsUnparse.Debug("SetAsLeave: {0}", self);
                        self.SetAsLeave();

                        foreach (UtokenValue directUtoken in directUtokens)
                        {
                            if (directUtoken is UtokenToUnparse)
                                yield return UnparseStep.Unparse(((UtokenToUnparse)directUtoken).UnparsableAst);
                            else
                                yield return directUtoken;
                        }

                        tsUnparse.Debug("utokenized: [{0}]", self.AstValue != null ? string.Format("\"{0}\"", self.AstValue) : "<<NULL>>");
                    }
                    else
                    {
                        IEnumerable<UnparsableAst> chosenChildren = ChooseChildrenByPriority(self);

                        if (expressionUnparser.NeedsExpressionUnparse(self.BnfTerm))
                        {
                            /*
                             * NOTE: LinkChildrenToEachOthersAndToSelfLazy is being called inside expressionUnparser.Unparse,
                             * because it may extend the list with automatic parentheses.
                             * */
                            if (utokensEager != null)
                            {
                                // NOTE: the utokens we have yielded so far are already in utokensEager, so the order of the utokens remains correct
                                expressionUnparser.Unparse(self, chosenChildren, direction, utokensEager);
                            }
                            else
                            {
                                var utokensOfExpression = new List<UtokenBase>();
                                expressionUnparser.Unparse(self, chosenChildren, direction, utokensOfExpression);

                                foreach (UtokenBase utoken in utokensOfExpression)
                                    yield return utoken;
                            }
                        }
                        else
                        {
                            bool shouldUnparseParallel;
                            int numberOfParallelTasksToStartActually;
                            int subRangeCount;
                            List<UnparsableAst> chosenChildrenList;

                            shouldUnparseParallel = ShouldUnparseParallelAndAcquireTasksIfNeeded(
                                                        chosenChildren,
                                                        out numberOfParallelTasksToStartActually,
                                                        out subRangeCount,
                                                        out chosenChildrenList);

                            if (shouldUnparseParallel)
                            {
                                LinkChildrenToEachOthersAndToSelfLazy(self, chosenChildrenList, enableUnlinkOfChild: false).ConsumeAll();

                                foreach (var utoken in UnparseRawParallel(chosenChildrenList, numberOfParallelTasksToStartActually, subRangeCount))
                                    yield return utoken;
                            }
                            else
                            {
                                foreach (UnparsableAst chosenChild in LinkChildrenToEachOthersAndToSelfLazy(self, chosenChildren, enableUnlinkOfChild: true))
                                    yield return UnparseStep.Unparse(chosenChild);
                            }
                        }
                    }
                }
                finally
                {
                    tsUnparse.Unindent();
                }
            }
            else
            {
                throw new ArgumentException(string.Format("bnfTerm '{0}' with unknown type: '{1}'", self.BnfTerm.Name ?? self.BnfTerm.ToString(), self.BnfTerm.GetType().Name));
            }

            if (comments != null)
                foreach (UtokenBase utoken in formatYielder.YieldAfterComments(self, comments, UnparseComment))
                    yield return utoken;
        }

        private class SubUnparseTask
        {
            public SubUnparseTask(Task subTask, IList<UtokenBase> result)
            {
                this.SubTask = subTask;
                this.Result = result;
            }

            public Task SubTask;
            public IList<UtokenBase> Result;
        }

        private IEnumerable<UtokenBase> UnparseRawParallel(List<UnparsableAst> chosenChildrenList, int numberOfParallelTasksToStartActually, int subRangeCount)
        {
            var subUnparseTasks = new SubUnparseTask[numberOfParallelTasksToStartActually];

            // by default all task resources should be released manually, since they have not started yet, so their finally block cannot release the resource task
            int numberOfTaskResourcesToBeReleasedManually = numberOfParallelTasksToStartActually;

            try
            {
                for (int i = 0; i < subUnparseTasks.Length; i++)
                {
                    this.cancellationToken.ThrowIfCancellationRequested();  // 1st
                    numberOfTaskResourcesToBeReleasedManually--;            // 2nd (the finally block of this task will take care of the release of the resource task)

                    int taskIndex = i;      // NOTE: needed for closure working correctly

                    var subUnparseUtokens = new List<UtokenBase>();

                    subUnparseTasks[taskIndex] =
                        new SubUnparseTask(
                            result: subUnparseUtokens,
                            subTask:
                                Task.Run(
                                    () =>
                                    {
                                        try
                                        {
                                            int subRangeBeginIndex = taskIndex * subRangeCount;
                                            int subRangeEndIndex = Math.Min(subRangeBeginIndex + subRangeCount, chosenChildrenList.Count);

                                            FormatYielder.ChildLocation childLocation =
                                                chosenChildrenList.Count == 1                       ?   FormatYielder.ChildLocation.Only :
                                                subRangeBeginIndex == 0                             ?   FormatYielder.ChildLocation.First :
                                                subRangeBeginIndex == chosenChildrenList.Count - 1  ?   FormatYielder.ChildLocation.Last :
                                                                                                        FormatYielder.ChildLocation.Middle;

                                            Unparser subUnparser = this.Spawn(chosenChildrenList[subRangeBeginIndex], childLocation);

                                            for (int childIndex = subRangeBeginIndex; childIndex < subRangeEndIndex; childIndex++)
                                            {
                                                foreach (UtokenBase utoken in subUnparser.UnparseRaw(chosenChildrenList[childIndex]))
                                                {
                                                    this.cancellationToken.ThrowIfCancellationRequested();
                                                    subUnparseUtokens.Add(utoken);
                                                }
                                            }
                                        }
                                        finally
                                        {
                                            ReleaseTaskResource();
                                        }
                                    },
                                    this.cancellationToken
                                )
                        );
                }

                foreach (var subUnparseTask in subUnparseTasks)
                {
                    int subUtokenIndex = 0;

                    while (true)
                    {
                        SpinWait.SpinUntil(() => subUtokenIndex < subUnparseTask.Result.Count || subUnparseTask.SubTask.IsCompleted);

                        if (subUnparseTask.SubTask.IsCompleted)
                            break;

                        yield return subUnparseTask.Result[subUtokenIndex++];

                        this.cancellationToken.ThrowIfCancellationRequested();
                    }
                }
            }
            finally
            {
                ReleaseRemainingTaskResourcesIfAny(numberOfTaskResourcesToBeReleasedManually);
            }
        }

        private bool ShouldUnparseParallelAndAcquireTasksIfNeeded(IEnumerable<UnparsableAst> chosenChildren,
            out int numberOfParallelTasksToStartActually, out int subRangeCount, out List<UnparsableAst> chosenChildrenList)
        {
            numberOfParallelTasksToStartActually = -1;
            subRangeCount = -1;
            chosenChildrenList = null;

            if (!UseParallelProcessing)
                return false;

            chosenChildrenList = chosenChildren.ToList();

            if (chosenChildrenList.Count <= 1)
                return false;

            // heuristics
            if (chosenChildrenList.Count / 2 < parallelTaskCounter.FreeNumberOfResources)
                return false;

            int numberOfParallelTasksToStartIdeally = chosenChildrenList.Count;
            int numberOfParallelTasksCanBeStartedActually;

            if (!parallelTaskCounter.TryAcquireOrLess(numberOfParallelTasksToStartIdeally, out numberOfParallelTasksCanBeStartedActually))
                return false;

            subRangeCount = (int)Math.Ceiling((double)(chosenChildrenList.Count) / numberOfParallelTasksCanBeStartedActually);
            numberOfParallelTasksToStartActually = (int)Math.Ceiling((double)(chosenChildrenList.Count) / subRangeCount);

            if (numberOfParallelTasksToStartActually < numberOfParallelTasksCanBeStartedActually)
                parallelTaskCounter.Release(numberOfParallelTasksCanBeStartedActually - numberOfParallelTasksToStartActually);    // we don't need all the tasks

            return true;
        }

        private void ReleaseTaskResource()
        {
            parallelTaskCounter.Release(1);
        }

        private bool ReleaseRemainingTaskResourcesIfAny(int numberOfTasksToBeReleasedManually)
        {
            if (numberOfTasksToBeReleasedManually > 0)
            {
                parallelTaskCounter.Release(numberOfTasksToBeReleasedManually);
                return true;
            }
            else
                return false;
        }

        internal IEnumerable<UnparsableAst> LinkChildrenToEachOthersAndToSelfLazy(UnparsableAst self, IEnumerable<UnparsableAst> children, bool enableUnlinkOfChild = true)
        {
            UnparsableAst childPrevSibling = null;

            return children
                .ForAll(
                    executeBeforeEachIteration:
                        child =>
                        {
                            LinkChild(self, child, childPrevSibling, enableUnlinkOfChild);
                            childPrevSibling = child;
                        },

                    executeAfterFinished:
                        () =>
                            LinkChild(self, child: null, childPrevSibling: childPrevSibling, enableUnlinkOfChild: enableUnlinkOfChild)
                );
        }

        private void LinkChild(UnparsableAst self, UnparsableAst child, UnparsableAst childPrevSibling, bool enableUnlinkOfChild)
        {
            if (child != null)
            {
                tsUnparse.Debug("child is linked: {0}", child);

                child.SyntaxParent = self;

                child.AstParent =   self.BnfTerm is BnfiTermRecord  ?   self :
                                    self.IsAstParentCalculated      ?   self.AstParent :
                                                                        UnparsableAst.NonCalculated;     // NOTE: if NonCalculated then it will be calculated later

                child.AstImage =    child.AstValue != self.AstValue ?   self :
                                    self.IsAstImageCalculated       ?   self.AstImage :
                                                                        UnparsableAst.NonCalculated;     // NOTE: if NonCalculated then it will be calculated later

                if (child.AstParentMember == null)
                    child.AstParentMember = self.AstParentMember;
            }

            if (!IsPrevMostChildCalculated(self))
            {
                tsUnparse.Debug("{2} of {0} has been set to {1}", self, child, direction == Direction.LeftToRight ? "LeftMostChild" : "RightMostChild");
                SetPrevMostChild(self, child);
            }

            if (child == null)
            {
                tsUnparse.Debug("{2} of {0} has been set to {1}", self, childPrevSibling, direction == Direction.LeftToRight ? "RightMostChild" : "LeftMostChild");
                SetNextMostChild(self, childPrevSibling);
            }

            if (child != null)
                SetPrevSibling(child, childPrevSibling);

            if (childPrevSibling != null)
            {
                // NOTE: if right-to-left then the next sibling is the left sibling, which is needed for deferred utokens even if we are not building full unparse tree
                if (buildFullUnparseTree || direction == Direction.RightToLeft)
                    SetNextSibling(childPrevSibling, child);  // we have the prev sibling of childPrevSibling set already, and now we set the next sibling too

                if (enableUnlinkOfChild)
                    UnlinkChildFromChildPrevSiblingIfNotFullUnparse(childPrevSibling);      // we unlink child prev sibling if unneeded
            }
        }

        private void UnlinkChildFromChildPrevSiblingIfNotFullUnparse(UnparsableAst child, bool enforce = false)
        {
            if (!enforce && direction == Direction.LeftToRight && child.IsLeftSiblingNeededForDeferredCalculation)
                return;

            if (!buildFullUnparseTree)
                SetPrevSibling(child, UnparsableAst.ThrownOut);  // prev sibling is not needed anymore
        }

        private void SetPrevSibling(UnparsableAst current, UnparsableAst prev)
        {
            if (direction == Direction.LeftToRight)
                current.LeftSibling = prev;
            else
                current.RightSibling = prev;
        }

        private void SetNextSibling(UnparsableAst current, UnparsableAst next)
        {
            if (direction == Direction.LeftToRight)
                current.RightSibling = next;
            else
                current.LeftSibling = next;
        }

        private void SetPrevMostChild(UnparsableAst self, UnparsableAst prevMostChild)
        {
            if (direction == Direction.LeftToRight)
                self.LeftMostChild = prevMostChild;
            else
                self.RightMostChild = prevMostChild;
        }

        private void SetNextMostChild(UnparsableAst self, UnparsableAst nextMostChild)
        {
            if (direction == Direction.LeftToRight)
                self.RightMostChild = nextMostChild;
            else
                self.LeftMostChild = nextMostChild;
        }

        private bool IsPrevMostChildCalculated(UnparsableAst self)
        {
            return direction == Direction.LeftToRight
                ? self.IsLeftMostChildCalculated
                : self.IsRightMostChildCalculated;
        }

        private bool IsNextMostChildCalculated(UnparsableAst self)
        {
            return direction == Direction.LeftToRight
                ? self.IsRightMostChildCalculated
                : self.IsLeftMostChildCalculated;
        }

        private IEnumerable<UnparsableAst> ChooseChildrenByPriority(UnparsableAst self)
        {
            IUnparsableNonTerminal unparsable = self.BnfTerm as IUnparsableNonTerminal;
            BnfTerm bnfTerm = unparsable != null ? unparsable.AsNonTerminal() : self.BnfTerm;

            tsPriorities.Debug("{0} BEGIN priorities", bnfTerm);
            tsPriorities.Indent();

            var childrenWithPriority = GetChildrenWithMaxPriority(self);

            if (childrenWithPriority.Priority.Value == null)
            {
                throw new UnparseException(string.Format("Cannot unparse '{0}' (type: '{1}'). BnfTerm '{2}' has no appropriate production rule.",
                    self.AstValue, self.AstValue.GetType().Name, self.BnfTerm.Name));
            }

            tsPriorities.Unindent();
            tsPriorities.Debug("{0} END priorities", bnfTerm);
            tsPriorities.Debug("");

            return childrenWithPriority.Children;
        }

        private ChildrenWithPriority GetChildrenWithMaxPriority(UnparsableAst self)
        {
            IUnparsableNonTerminal unparsable = self.BnfTerm as IUnparsableNonTerminal;
            BnfTerm bnfTerm = unparsable != null ? unparsable.AsNonTerminal() : self.BnfTerm;

            return GetChildBnfTermLists(bnfTerm)
                .Select(
                    (childBnfTerms, childBnfTermsIndex) =>
                    {
                        var unparsableAstChildren = unparsable != null
                            ? unparsable.GetChildren(new ChildBnfTerms(childBnfTerms, childBnfTermsIndex), self.AstValue, direction)
                            : GetChildrenForBnfExpression(new ChildBnfTerms(childBnfTerms, childBnfTermsIndex), self.AstValue);

                        Children children = new Children(unparsableAstChildren, childBnfTermsIndex);

                        return new ChildrenWithPriority(
                            children,
                            GetChildrenPriority(self, children, childBnfTermsIndex)
                                .DebugWriteLinePriority(tsPriorities, self)
                        );
                    }
                )
                .Where(childrenWithPriority => !childrenWithPriority.Children.Contains(self))
                .MaxItem(childrenWithPriority => childrenWithPriority.Priority);
        }

        private IEnumerable<UnparsableAst> GetChildrenForBnfExpression(Unparser.ChildBnfTerms childBnfTerms, object astValue)
        {
            // NOTE: childBnfTerms are already in the order of the direction (see GetChildBnfTermLists), so they must not be reversed here
            return childBnfTerms.Select(childBnfTerm => new UnparsableAst(childBnfTerm, astValue));
        }

        private Priority GetChildrenPriority(UnparsableAst self, Unparser.Children children, int childrenIndex)
        {
            IUnparsableNonTerminal unparsable = self.BnfTerm as IUnparsableNonTerminal;
            BnfTerm bnfTerm = unparsable != null ? unparsable.AsNonTerminal() : self.BnfTerm;

            UnparseHint unparseHint = self.BnfTerm is BnfiTermNonTerminal
                ? ((BnfiTermNonTerminal)self.BnfTerm).GetUnparseHint(childrenIndex)
                : null;

            if (unparseHint != null)
                return new Priority(PriorityKind.User, unparseHint.GetChildrenPriority(self.AstValue, children.Select(childUnparsableAst => childUnparsableAst.AstValue)));
            else if (unparsable != null)
                return new Priority(PriorityKind.System, unparsable.GetChildrenPriority(this, self.AstValue, children, direction));
            else
                return new Priority(PriorityKind.System, GetChildrenPriorityForBnfExpression(self.AstValue, children));
        }

        private int? GetChildrenPriorityForBnfExpression(object astValue, Children children)
        {
            return children.SumIncludingNullValues(child => ((IUnparser)this).GetPriority(child));
        }

        internal static IEnumerable<BnfTermList> GetChildBnfTermListsLeftToRight(BnfTerm bnfTerm)
        {
            var nonTerminal = bnfTerm as NonTerminal;
            var bnfExpression = bnfTerm as BnfExpression;

            if (nonTerminal == null && bnfExpression == null)
                throw new UnparseException(string.Format("Cannot unparse bnfTerm '{0}'. It should be a nonterminal or a bnfexpression.", bnfTerm.Name));

            return nonTerminal != null
                ? nonTerminal.Productions.Select(production => production.RValues)
                : bnfExpression.GetBnfTermsList();
        }

        internal IEnumerable<IEnumerable<BnfTerm>> GetChildBnfTermLists(BnfTerm bnfTerm)
        {
            return GetChildBnfTermListsLeftToRight(bnfTerm)
                .Select(bnfTerms => direction == Direction.LeftToRight ? bnfTerms : bnfTerms.ReverseOptimized());
        }

        private bool buildFullUnparseTree { get { return EnablePartialInvalidation; } }

        private string GetLexemeByValue(ConstantTerminal constantTerminal, object value)
        {
            value = ObjectToDictionaryKeySafe(value);
            Dictionary<object, string> inverseConstantTable;

            /*
             * First we just try to get the value without locking on constantTerminalToInverseConstantTable since the desired inverseConstantTable
             * will be in constantTerminalToInverseConstantTable after the first access, so most of the time we just get the value, and we are done.
             * Always locking on it would be a waste of time, since lock is a time consuming operation.
             * */
            if (!constantTerminalToInverseConstantTable.TryGetValue(constantTerminal, out inverseConstantTable))
            {
                // first access -> we don't have the desired inverseConstantTable -> lock on it, because we will create it and store it in constantTerminalToInverseConstantTable
                lock (constantTerminalToInverseConstantTable)
                {
                    /*
                     * But first we have to query constantTerminalToInverseConstantTable again since we locked only *after* the first query,
                     * and during this period (after the first query, but before the lock) a parallel task might have already locked on constantTerminalToInverseConstantTable,
                     * created the desired inverseConstantTable and stored it in constantTerminalToInverseConstantTable, and released the lock.
                     * */
                    if (!constantTerminalToInverseConstantTable.TryGetValue(constantTerminal, out inverseConstantTable))
                    {
                        inverseConstantTable = CreateInverseConstantTable(constantTerminal);
                        constantTerminalToInverseConstantTable.Add(constantTerminal, inverseConstantTable);
                    }
                }
            }

            return inverseConstantTable[value];
        }

        private static Dictionary<object, string> CreateInverseConstantTable(ConstantTerminal constantTerminal)
        {
            /*
             * NOTE: constantTerminal.Constants might not be bijective
             * */

            var inverseConstantTable = new Dictionary<object, string>();

            foreach (var pair in constantTerminal.Constants)
            {
                object value = ObjectToDictionaryKeySafe(pair.Value);

                if (!inverseConstantTable.ContainsKey(value))
                    inverseConstantTable.Add(value, pair.Key);
            }

            return inverseConstantTable;
        }

        private static object ObjectToDictionaryKeySafe(object obj)
        {
            return obj != null ? obj : dictionaryKeySafe_null;
        }

        #endregion

        #region IUnparser implementation

        int? IUnparser.GetPriority(UnparsableAst unparsableAst)
        {
            IUnparsableNonTerminal unparsable = unparsableAst.BnfTerm as IUnparsableNonTerminal;

            if (unparsable != null)
            {

                tsPriorities.Indent();

                Priority priority = GetChildrenWithMaxPriority(unparsableAst).Priority;

                tsPriorities.Unindent();

                priority.DebugWriteLinePriority(tsPriorities, unparsableAst, messageAfter: " (MAX)");

                return priority.Value;
            }
            else
            {
                Misc.DebugWriteLinePriority(0, tsPriorities, unparsableAst, messageAfter: " (for terminal)");
                return 0;
            }
        }

        IFormatProvider IUnparser.FormatProvider { get { return this.Formatter.FormatProvider; } }

        #endregion

        #region IPostProcessHelper implementation

        Formatter IPostProcessHelper.Formatter { get { return this.Formatter; } }

        Unparser.Direction IPostProcessHelper.Direction
        {
            get { return this.direction; }
        }

        Action<UnparsableAst> IPostProcessHelper.UnlinkChildFromChildPrevSiblingIfNotFullUnparse
        {
            get
            {
                return child =>
                    {
                        if (direction == Direction.LeftToRight && child.IsLeftSiblingNeededForDeferredCalculation)
                            this.UnlinkChildFromChildPrevSiblingIfNotFullUnparse(child, enforce: true);
                    };
            }
        }

        #endregion

        #region Types

        public enum Direction { LeftToRight, RightToLeft }

        public class ChildBnfTerms : IEnumerable<BnfTerm>
        {
            public IEnumerable<BnfTerm> Content { get; private set; }
            public int ContentIndex { get; private set; }
            private int? countCache;

            public ChildBnfTerms(IEnumerable<BnfTerm> content, int contentIndex)
            {
                this.Content = content;
                this.ContentIndex = contentIndex;
                this.countCache = null;
            }

            public IEnumerator<BnfTerm> GetEnumerator()
            {
                return Content.GetEnumerator();
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }

            /*
             * NOTE that Content is either a BnfTermList or a ReverseList<BnfTerm>. Both of them implements the ICollection<BnfTerm> interface,
             * so Enumerable.Count method when calling Content.Count() will notice it and will use the ICollection<BnfTerm>.Count property
             * instead of iterating through the whole enumeration and counting all the items.
             * */
            public int Count { get { return countCache ?? (int)(countCache = Content.Count()); } }
        }

        public class Children : IEnumerable<UnparsableAst>
        {
            public IEnumerable<UnparsableAst> Content { get; private set; }
            public int ContentIndex { get; private set; }

            public Children(IEnumerable<UnparsableAst> content, int contentIndex)
            {
                this.Content = content;
                this.ContentIndex = contentIndex;
            }

            public IEnumerator<UnparsableAst> GetEnumerator()
            {
                return Content.GetEnumerator();
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }
        }

        /// <summary>
        /// A step of the unparse of a node: either a utoken of the node itself, or a child of the node to be unparsed at that point.
        /// </summary>
        private struct UnparseStep
        {
            public readonly bool IsUnparseOfChild;
            public readonly UtokenBase Utoken;                  // it is valid only if !IsUnparseOfChild
            public readonly UnparsableAst ChildToUnparse;       // it is valid only if IsUnparseOfChild

            private UnparseStep(bool isUnparseOfChild, UtokenBase utoken, UnparsableAst childToUnparse)
            {
                this.IsUnparseOfChild = isUnparseOfChild;
                this.Utoken = utoken;
                this.ChildToUnparse = childToUnparse;
            }

            public static implicit operator UnparseStep(UtokenBase utoken)
            {
                return new UnparseStep(isUnparseOfChild: false, utoken: utoken, childToUnparse: null);
            }

            public static UnparseStep Unparse(UnparsableAst child)
            {
                return new UnparseStep(isUnparseOfChild: true, utoken: null, childToUnparse: child);
            }
        }

        /// <summary>
        /// A node being unparsed by UnparseRawLazy.
        /// </summary>
        private struct OngoingUnparse
        {
            public readonly IEnumerable<UtokenBase> UtokensBefore;
            public readonly IEnumerator<UnparseStep> StepsOfMiddle;
            public readonly IEnumerable<UtokenBase> UtokensAfter;

            public OngoingUnparse(IEnumerable<UtokenBase> utokensBefore, IEnumerator<UnparseStep> stepsOfMiddle, IEnumerable<UtokenBase> utokensAfter)
            {
                this.UtokensBefore = utokensBefore;
                this.StepsOfMiddle = stepsOfMiddle;
                this.UtokensAfter = utokensAfter;
            }
        }

        private class ChildrenWithPriority
        {
            public readonly Children Children;
            public readonly Priority Priority;

            public ChildrenWithPriority(Children children, Priority priority)
            {
                this.Children = children;
                this.Priority = priority;
            }
        }

        internal enum PriorityKind { System, User }

        internal struct Priority : IComparable<Priority>
        {
            public readonly PriorityKind Kind;
            public readonly int? Value;

            public Priority(PriorityKind kind, int? value)
            {
                this.Kind = kind;
                this.Value = value;
            }

            public int CompareTo(Priority that)
            {
                if (this.Kind == PriorityKind.User && that.Kind == PriorityKind.System)
                    return this.Value != null ? 1 : Compare(this.Value, that.Value);
                else if (this.Kind == PriorityKind.System && that.Kind == PriorityKind.User)
                    return that.Value != null ? -1 : Compare(this.Value, that.Value);
                else // this.Kind == that.Kind
                    return Compare(this.Value, that.Value);
            }

            private static int Compare(int? priorityValue1, int? priorityValue2)
            {
                if (priorityValue1 == null && priorityValue2 == null)
                    return 0;
                else if (priorityValue1 != null && priorityValue2 == null)
                    return 1;
                else if (priorityValue1 == null && priorityValue2 != null)
                    return -1;
                else
                    return priorityValue1.Value.CompareTo(priorityValue2.Value);
            }
        }

        #endregion
    }
}
