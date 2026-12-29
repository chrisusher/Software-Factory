using System.Collections.Immutable;
using System.Composition;
using AIFactory.Formatting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

namespace AIFactory.Formatting.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ObjectInitializerLayoutCodeFixProvider)), Shared]
public sealed class ObjectInitializerLayoutCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => [ObjectInitializerLayoutAnalyzer.DIAGNOSTIC_ID];

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var diagnostic = context.Diagnostics[0];
        context.RegisterCodeFix(CodeAction.Create(
            "Put initializer item on its own line",
            cancellationToken => ApplyAsync(context.Document, diagnostic, cancellationToken),
            equivalenceKey: "InitializerNewLine"), diagnostic);

        return Task.CompletedTask;
    }

    private static async Task<Document> ApplyAsync(Document document, Diagnostic diagnostic, CancellationToken cancellationToken)
    {
        var text = await document.GetTextAsync(cancellationToken);
        var tokenStart = diagnostic.Location.SourceSpan.Start;
        var line = text.Lines.GetLineFromPosition(tokenStart);
        var indent = diagnostic.Properties[ObjectInitializerLayoutAnalyzer.INDENT_PROPERTY] ?? string.Empty;
        var whitespaceStart = tokenStart;

        while (whitespaceStart > line.Start && (text[whitespaceStart - 1] == ' ' || text[whitespaceStart - 1] == '\t'))
        {
            whitespaceStart--;
        }

        var isOnOwnLine = whitespaceStart == line.Start;
        var replacement = isOnOwnLine ? indent : GetLineEnding(text, line) + indent;
        var change = new TextChange(TextSpan.FromBounds(whitespaceStart, tokenStart), replacement);
        return document.WithText(text.WithChanges(change));
    }

    private static string GetLineEnding(SourceText text, TextLine line)
    {
        if (line.EndIncludingLineBreak > line.End)
        {
            return text.ToString(TextSpan.FromBounds(line.End, line.EndIncludingLineBreak));
        }

        if (line.LineNumber > 0)
        {
            var previous = text.Lines[line.LineNumber - 1];
            return text.ToString(TextSpan.FromBounds(previous.End, previous.EndIncludingLineBreak));
        }

        return "\n";
    }
}
