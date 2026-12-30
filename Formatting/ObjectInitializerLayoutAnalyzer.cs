using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace AIFactory.Formatting;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ObjectInitializerLayoutAnalyzer : DiagnosticAnalyzer
{
    public const string DIAGNOSTIC_ID = "AT0003";
    public const string INDENT_PROPERTY = "Indent";

    private static readonly DiagnosticDescriptor _rule = new(
        DIAGNOSTIC_ID,
        "Object initializer layout",
        "Put this part of the initializer on its own line with the correct indentation",
        "Formatting",
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [_rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeAnonymous, SyntaxKind.AnonymousObjectCreationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeInitializer,
            SyntaxKind.ObjectInitializerExpression,
            SyntaxKind.WithInitializerExpression,
            SyntaxKind.ArrayInitializerExpression,
            SyntaxKind.CollectionInitializerExpression,
            SyntaxKind.ComplexElementInitializerExpression);
    }

    private static void AnalyzeAnonymous(SyntaxNodeAnalysisContext context)
    {
        var node = (AnonymousObjectCreationExpressionSyntax)context.Node;
        Analyze(context, node, node.OpenBraceToken, node.Initializers.Select(member => member.GetFirstToken()), node.CloseBraceToken);
    }

    private static void AnalyzeInitializer(SyntaxNodeAnalysisContext context)
    {
        var node = (InitializerExpressionSyntax)context.Node;

        if (!IsLayoutInitializer(node))
        {
            return;
        }

        Analyze(context, node, node.OpenBraceToken,
            node.Expressions.Where(member => member is not InitializerExpressionSyntax nested || !IsLayoutInitializer(nested))
                .Select(member => member.GetFirstToken()),
            node.CloseBraceToken);
    }

    private static void Analyze(
        SyntaxNodeAnalysisContext context,
        SyntaxNode initializer,
        SyntaxToken openBrace,
        IEnumerable<SyntaxToken> members,
        SyntaxToken closeBrace)
    {
        var text = initializer.SyntaxTree.GetText(context.CancellationToken);
        var indent = GetIndent(initializer, text);
        Check(context, text, openBrace, indent);
        CheckOpeningBraceComment(context, initializer, text, openBrace, indent);

        foreach (var member in members)
        {
            Check(context, text, member, indent + "    ");
        }

        Check(context, text, closeBrace, indent);
    }

    private static void Check(SyntaxNodeAnalysisContext context, SourceText text, SyntaxToken token, string indent)
    {
        if (token.IsMissing)
        {
            return;
        }

        Check(context, text, token.GetLocation(), token.SpanStart, indent);
    }

    private static void CheckOpeningBraceComment(
        SyntaxNodeAnalysisContext context,
        SyntaxNode initializer,
        SourceText text,
        SyntaxToken openBrace,
        string indent)
    {
        if (openBrace.IsMissing)
        {
            return;
        }

        var line = text.Lines.GetLineFromPosition(openBrace.SpanStart);
        var nextToken = openBrace.GetNextToken(includeZeroWidth: true);
        var comment = initializer.DescendantTrivia().FirstOrDefault(trivia =>
            trivia.SpanStart >= openBrace.Span.End
            && trivia.SpanStart < line.End
            && trivia.SpanStart < nextToken.SpanStart
            && (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)));

        if (comment.RawKind != 0)
        {
            Check(context, text, comment.GetLocation(), comment.SpanStart, indent + "    ");
        }
    }

    private static void Check(SyntaxNodeAnalysisContext context, SourceText text, Location location, int position, string indent)
    {
        var line = text.Lines.GetLineFromPosition(position);
        var prefix = text.ToString(TextSpan.FromBounds(line.Start, position));

        if (prefix != indent)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                _rule,
                location,
                ImmutableDictionary<string, string?>.Empty.Add(INDENT_PROPERTY, indent)));
        }
    }

    private static string GetIndent(SyntaxNode initializer, SourceText text)
    {
        var parent = initializer.Ancestors().FirstOrDefault(IsLayoutInitializer);
        var anchor = GetAnchor(initializer);
        var anchorLine = text.Lines.GetLineFromPosition(anchor.SpanStart);
        var actualIndent = GetLeadingWhitespace(text, anchorLine);

        if (parent is null)
        {
            return actualIndent;
        }

        var parentIndent = GetIndent(parent, text);
        var minimumIndent = parentIndent + "    ";
        var containingMember = GetMembers(parent).FirstOrDefault(member => member.Span.Contains(initializer.Span));

        // Preserve a deeper continuation indent when the nested expression starts on a later line.
        // Otherwise its brace aligns with the containing member after that member is expanded.
        if (containingMember is not null
            && anchorLine.LineNumber > text.Lines.GetLineFromPosition(containingMember.SpanStart).LineNumber
            && actualIndent.Length > minimumIndent.Length
            && actualIndent.StartsWith(minimumIndent, StringComparison.Ordinal))
        {
            return actualIndent;
        }

        return minimumIndent;
    }

    private static string GetLeadingWhitespace(SourceText text, TextLine line)
    {
        var end = line.Start;

        while (end < line.End && (text[end] == ' ' || text[end] == '\t'))
        {
            end++;
        }

        return text.ToString(TextSpan.FromBounds(line.Start, end));
    }

    private static SyntaxToken GetAnchor(SyntaxNode initializer) => initializer switch
    {
        AnonymousObjectCreationExpressionSyntax anonymous => anonymous.NewKeyword,
        InitializerExpressionSyntax { Parent: ObjectCreationExpressionSyntax creation } => creation.NewKeyword,
        InitializerExpressionSyntax { Parent: ImplicitObjectCreationExpressionSyntax creation } => creation.NewKeyword,
        InitializerExpressionSyntax { Parent: ArrayCreationExpressionSyntax creation } => creation.NewKeyword,
        InitializerExpressionSyntax { Parent: ImplicitArrayCreationExpressionSyntax creation } => creation.NewKeyword,
        InitializerExpressionSyntax { Parent: WithExpressionSyntax withExpression } => withExpression.WithKeyword,
        InitializerExpressionSyntax { Parent: AssignmentExpressionSyntax assignment } => assignment.Left.GetFirstToken(),
        _ => initializer.GetFirstToken()
    };

    private static IEnumerable<SyntaxNode> GetMembers(SyntaxNode initializer) => initializer switch
    {
        AnonymousObjectCreationExpressionSyntax anonymous => anonymous.Initializers,
        InitializerExpressionSyntax expression => expression.Expressions,
        _ => []
    };

    private static bool IsLayoutInitializer(SyntaxNode node)
    {
        if (node is AnonymousObjectCreationExpressionSyntax)
        {
            return true;
        }

        if (node is not InitializerExpressionSyntax initializer)
        {
            return false;
        }

        if (initializer.IsKind(SyntaxKind.ObjectInitializerExpression)
            || initializer.IsKind(SyntaxKind.WithInitializerExpression)
            || initializer.IsKind(SyntaxKind.CollectionInitializerExpression)
            || initializer.IsKind(SyntaxKind.ComplexElementInitializerExpression))
        {
            return true;
        }

        return initializer.IsKind(SyntaxKind.ArrayInitializerExpression)
            && initializer.DescendantNodes().Any(descendant => descendant is AnonymousObjectCreationExpressionSyntax
                || descendant is InitializerExpressionSyntax nested
                    && (nested.IsKind(SyntaxKind.ObjectInitializerExpression) || nested.IsKind(SyntaxKind.WithInitializerExpression)));
    }
}
