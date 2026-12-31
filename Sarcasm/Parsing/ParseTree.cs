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
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Irony;
using Irony.Parsing;
using Sarcasm.DomainCore;
using Sarcasm.GrammarAst;
using Sarcasm.Utility;

namespace Sarcasm.Parsing
{
    public class ParseTree
    {
        private readonly Irony.Parsing.ParseTree parseTree;

        private Dictionary<object, ParseTreeNode> astValueToParseTreeNode;
        private HashSet<Token> decoratedComments;
        private Dictionary<ParseTreeNode, ParseTreeNode> parseTreeNodeToParent;
        private ParseTreeNode prevLine;
        private ParseTreeNode currentLine;

        internal ICommentCleaner CommentCleaner { get; set; }

        public ParseTree(Irony.Parsing.ParseTree parseTree)
        {
            this.parseTree = parseTree;
        }

        public string FileName { get { return parseTree.FileName; } }
        public TokenList OpenBraces { get { return parseTree.OpenBraces; } }
        public LogMessageList ParserMessages { get { return parseTree.ParserMessages; } }
        public long ParseTimeMilliseconds { get { return parseTree.ParseTimeMilliseconds; } }
        public string SourceText { get { return parseTree.SourceText; } }
        public object Tag { get { return parseTree.Tag; } }
        public TokenList Tokens { get { return parseTree.Tokens; } }
        public ParseTreeStatus Status { get { return parseTree.Status; } }

        public ParseTreeNode Root { get { return parseTree.Root; } }

        public object RootAstValue
        {
            get
            {
                MakeBuiltAstValueToParseTreeNode();
                return parseTree.Root != null ? GrammarHelper.AstNodeToValue(parseTree.Root.AstNode) : null;
            }
        }

        public ParseTree SetCommentCleaner(ICommentCleaner commentCleaner)
        {
            this.CommentCleaner = commentCleaner;
            return this;
        }

        public bool HasErrors()
        {
            return parseTree.HasErrors();
        }

        public static explicit operator ParseTree(Irony.Parsing.ParseTree parseTree)
        {
            return new ParseTree(parseTree);
        }

        public static implicit operator Irony.Parsing.ParseTree(ParseTree parseTree)
        {
            return parseTree.parseTree;
        }

        public ParseTree<TRoot> ConvertToTypesafe<TRoot>()
        {
            return new ParseTree<TRoot>(this.parseTree);
        }

        public ParseTreeNode GetParseTreeNodeForAstValue(object astValue)
        {
            MakeBuiltAstValueToParseTreeNode();
            return astValueToParseTreeNode[astValue];
        }

        public ParseTreeNode GetParent(ParseTreeNode parseTreeNode)
        {
            MakeBuiltAstValueToParseTreeNode();
            return parseTreeNodeToParent[parseTreeNode];
        }

        private void MakeBuiltAstValueToParseTreeNode()
        {
            if (astValueToParseTreeNode != null)
                return;

            astValueToParseTreeNode = new Dictionary<object, ParseTreeNode>();
            parseTreeNodeToParent = new Dictionary<ParseTreeNode, ParseTreeNode>();
            decoratedComments = new HashSet<Token>();
            prevLine = null;
            currentLine = null;

            // NOTE: there is no root if the parse was unsuccessful
            if (Root != null)
            {
                parseTreeNodeToParent.Add(parseTree.Root, null);
                StoreAstValueToParseTreeNodeRecursive(parseTree.Root, nodeIndex: 0, astValueParent: null);

                // decorate comments at the end (Irony does not put these comments into the parse tree)
                var commentsAtTheEnd = Tokens
                    .ReverseOptimized()
                    .SkipWhile(token => token.Terminal == token.Terminal.Grammar.Eof)
                    .TakeWhile(token => token.Terminal is CommentTerminal);

                var lastNonCommentToken = Tokens
                    .ReverseOptimized()
                    .FirstOrDefault(token => token.Terminal != token.Terminal.Grammar.Eof && !(token.Terminal is CommentTerminal));

                // NOTE: there is no such token if the source has no content (it is empty, or it has nothing but comments), then we count from the beginning of the source
                int lastNonCommentLineIndex = lastNonCommentToken != null ? lastNonCommentToken.Location.Line : 0;

                foreach (Token commentAtTheEnd in commentsAtTheEnd.Reverse())
                    AddCommentToRightOfAstValue(parseTree.Root, commentAtTheEnd, lineIndexDistanceFromOwnerExplicit: Math.Abs(commentAtTheEnd.Location.Line - lastNonCommentLineIndex));
            }
        }

        private void StoreAstValueToParseTreeNodeRecursive(ParseTreeNode currentNode, int nodeIndex, object astValueParent)
        {
            object astValue = GrammarHelper.AstNodeToValue(currentNode.AstNode);

            if (astValue != null && astValue.GetType().IsClass && !astValueToParseTreeNode.ContainsKey(astValue))
                astValueToParseTreeNode.Add(astValue, currentNode);

            // NOTE: the parent node can have the very same AST value (e.g. a choice just passes up the AST value of its child), and an AST value is not the parent of itself
            if (astValue != null && astValue != astValueParent && astValue.GetDirectParent() == null)
                astValue.SetDirectParent(astValueParent);

            foreach (var parseTreeChild in currentNode.ChildNodes.Select((parseTreeChild, childIndex) => new { Value = parseTreeChild, Index = childIndex }))
            {
                parseTreeNodeToParent.Add(parseTreeChild.Value, currentNode);
                StoreAstValueToParseTreeNodeRecursive(parseTreeChild.Value, parseTreeChild.Index, astValueParent: astValue);
            }

            if (currentNode.Comments != null && currentNode.Comments.Count > 0)
            {
                bool isTextInLineAtLeftOfFirstComment = IsTextInLineAtLeftOfComment(currentNode.Comments[0]);
                int lineIndexForFirstComment = currentNode.Comments[0].Location.Line;

                foreach (Token comment in currentNode.Comments)
                {
                    if (decoratedComments.Contains(comment))
                        continue;   // we have already decorated this comment

                    ParseTreeNode parentNode = GetParent(currentNode);

                    bool isCommentInLineOfFirstComment = comment.Location.Line == lineIndexForFirstComment;
                    bool isTextInLineAtLeftOfComment = isTextInLineAtLeftOfFirstComment && isCommentInLineOfFirstComment;

                    if (!isTextInLineAtLeftOfComment && parentNode != null && parentNode.Comments.Contains(comment) &&
                        parentNode.Span.Location.Line == currentNode.Span.Location.Line && !(GrammarHelper.AstNodeToValue(parentNode.AstNode) is IEnumerable))
                    {
                        /*
                         * Try to go up so we decorate the comment on the largest "subparsetree", but stop before lists
                         * */
                        continue;
                    }

                    if (isTextInLineAtLeftOfComment && currentLine != null && comment.Location.Line == currentLine.Span.Location.Line && HasAstValue(currentLine))
                    {
                        /*
                         * The comment belongs to the previous node (they are in the same line).
                         * 
                         * Now we have one of the followings:
                         * 
                         * code_prev (*comment*) code_this
                         * */

                        AddCommentToRightOfAstValue(currentLine, comment);
                    }
                    else if (isTextInLineAtLeftOfComment && prevLine != null && comment.Location.Line == prevLine.Span.Location.Line && HasAstValue(prevLine))
                    {
                        /*
                         * The comment belongs to the previous node (they are in the same line).
                         * 
                         * code_prev (*comment*)
                         * code_this
                         * */

                        AddCommentToRightOfAstValue(prevLine, comment);
                    }
                    else if (HasAstValue(currentNode))
                        AddCommentToLeftOfAstValue(currentNode, comment);         // the comment belongs to this node

                    else if (nodeIndex > 0)
                    {
                        // could not decorate comment, because we have no ast (if nodeIndex == 0 then Irony has already copied it onto the parent)

                        Debug.Assert(parentNode != null);

                        if (currentLine != null)
                            AddCommentToRightOfAstValue(currentLine, comment);     // decorate the comment onto currentLine
                        else
                            parentNode.Comments.Add(comment);   // copy the comment onto the parent and handle it there
                    }
                }
            }

            if (currentLine == null || currentNode.Term is Terminal || currentNode.Span.Location.Line == currentLine.Span.Location.Line)
            {
                if (currentLine != null && currentNode.Span.Location.Line > currentLine.Span.Location.Line)
                    prevLine = currentLine;

                currentLine = currentNode;
            }
        }

        private bool IsTextInLineAtLeftOfComment(Token comment)
        {
            var commentCleaner = GetCommentCleaner((CommentTerminal)comment.Terminal);

            for (int position = comment.Location.Position - 1; !IsLineStart(position, commentCleaner.NewLine); position--)
                if (!char.IsWhiteSpace(this.SourceText, position))
                    return true;

            return false;
        }

        private bool IsLineStart(int position, string newLine)
        {
            // NOTE: we handle '\n' and '\r' as well to deal with wrongly formatted input
            return position <= 0 || this.SourceText.Substring(position, newLine.Length) == newLine || this.SourceText[position].EqualToAny('\n', '\r');
        }

        // NOTE: a node can have an AST node without having an AST value: a null AST value is wrapped into an AstNodeWrapper as well
        private static bool HasAstValue(ParseTreeNode parseTreeNode) => GrammarHelper.AstNodeToValue(parseTreeNode.AstNode) != null;

        private void AddCommentToLeftOfAstValue(ParseTreeNode owner, Token comment, int? lineIndexDistanceFromOwnerExplicit = null)
        {
            AddCommentToSideOfAstValue(owner, comment, CommentPlacement.OwnerLeft, lineIndexDistanceFromOwnerExplicit);
        }

        private void AddCommentToRightOfAstValue(ParseTreeNode owner, Token comment, int? lineIndexDistanceFromOwnerExplicit = null)
        {
            AddCommentToSideOfAstValue(owner, comment, CommentPlacement.OwnerRight, lineIndexDistanceFromOwnerExplicit);
        }

        private void AddCommentToSideOfAstValue(ParseTreeNode owner, Token comment, CommentPlacement commentPlacement, int? lineIndexDistanceFromOwnerExplicit)
        {
            // first we calculate the lineIndexDistanceFromOwner, then we find a proper node with an AST value to decorate (it can be in another line)
            int lineIndexDistanceFromOwner = lineIndexDistanceFromOwnerExplicit ?? Math.Abs(comment.Location.Line - owner.Span.Location.Line);
            owner = Util.RecurseStopBeforeNull(owner, GetParent).FirstOrDefault(HasAstValue);

            // NOTE: there is no AST value at all to decorate e.g. if the AST creation is turned off
            if (owner == null)
                return;

            object astValue = GrammarHelper.AstNodeToValue(owner.AstNode);

            Comments domainComments = astValue.GetComments();

            if (domainComments == null)
            {
                domainComments = new Comments();
                astValue.SetComments(domainComments);
            }

            var commentList = commentPlacement == CommentPlacement.OwnerLeft
                ? domainComments.left
                : domainComments.right;

            commentList.Add(CommentToDomainComment(comment, owner, commentPlacement, lineIndexDistanceFromOwner));

            decoratedComments.Add(comment);
        }

        private Comment CommentToDomainComment(Token comment, ParseTreeNode parseTreeNodeOwner, CommentPlacement placement, int lineIndexDistanceFromOwner)
        {
            CommentTerminal commentTerminal = (CommentTerminal)comment.Terminal;
            bool isDecorated;

            return new Comment(
                CommentTextToDomainCommentTextLines(comment, out isDecorated),
                CommentCategoryToDomainCommentCategory(comment.Category),
                placement,
                lineIndexDistanceFromOwner,
                GrammarHelper.GetCommentKind(commentTerminal, GetCommentCleaner(commentTerminal).NewLine),
                isDecorated
            );
        }

        private string[] CommentTextToDomainCommentTextLines(Token comment, out bool isDecorated)
        {
            CommentTerminal commentTerminal = (CommentTerminal)comment.Terminal;

            CommentKind commentKind = GrammarHelper.GetCommentKind(commentTerminal, GetCommentCleaner(commentTerminal).NewLine);

            string startSymbol = commentTerminal.StartSymbol;

            string endSymbol = commentKind == CommentKind.Delimited
                ? commentTerminal.EndSymbols.First(_endSymbol => comment.Text.EndsWith(_endSymbol))
                : string.Empty;

            string text = comment.Text;

            text = text
                .Remove(text.Length - endSymbol.Length, endSymbol.Length)
                .Remove(0, startSymbol.Length);

            var commentCleaner = GetCommentCleaner(commentTerminal);
            // NOTE: we handle "\n" and "\r" as well to deal with wrongly formatted input
            string[] textLines = text.Split(new[] { commentCleaner.NewLine, "\r", "\n" }, StringSplitOptions.None);
            textLines = commentCleaner.GetCleanedUpCommentTextLines(textLines, comment.Location.Column, commentTerminal, out isDecorated);

            return textLines;
        }

        private static CommentCategory CommentCategoryToDomainCommentCategory(TokenCategory category)
        {
            switch (category)
            {
                case TokenCategory.Outline:
                    return CommentCategory.Outline;

                case TokenCategory.Comment:
                    return CommentCategory.Comment;

                case TokenCategory.Directive:
                    return CommentCategory.Directive;

                default:
                    throw new ArgumentException("Invalid comment category: " + category, "category");
            }
        }

        private ICommentCleaner GetCommentCleaner(CommentTerminal commentTerminal)
        {
            return CommentCleaner ?? ((Sarcasm.GrammarAst.Grammar)commentTerminal.Grammar).GetDefaultCommentCleaner();
        }
    }

    public class ParseTree<TRoot> : ParseTree
    {
        public ParseTree(Irony.Parsing.ParseTree parseTree)
            : base(parseTree)
        {
        }

        // NOTE: there is no AST if the parse was unsuccessful, and null cannot be returned as TRoot if it is a (non-nullable) value type
        public new TRoot RootAstValue =>
            base.RootAstValue is { } rootAstValue
                ? (TRoot)rootAstValue
                : default(TRoot) == null
                    ? default
                    : throw new InvalidOperationException(
                        string.Format("The parse tree has no root AST value (e.g. because of an unsuccessful parse), therefore it cannot be returned as a value of type '{0}'", typeof(TRoot).FullName)
                    );

        public static explicit operator ParseTree<TRoot>(Irony.Parsing.ParseTree parseTree)
        {
            return new ParseTree<TRoot>(parseTree);
        }

        public static implicit operator Irony.Parsing.ParseTree(ParseTree<TRoot> parseTree)
        {
            // NOTE: the cast is needed in order to use the conversion of the base class, otherwise this operator would call itself
            return (ParseTree)parseTree;
        }
    }
}
