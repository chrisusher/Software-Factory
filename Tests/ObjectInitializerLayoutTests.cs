using System.Collections.Immutable;
using AIFactory.Formatting;
using AIFactory.Formatting.CodeFixes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;

namespace Tests;

[TestFixture]
public sealed class ObjectInitializerLayoutTests
{
    [Test]
    public async Task FixAll_ExpandsAndIndentsNestedObjectAndArrayInitializers()
    {
        const string source = """
            class C
            {
                object M() => new[] { new { op = "test", value = new { rel = "link", attributes = new { name = "pull" } } }, new { op = "add", value = new { rel = "other", attributes = new { name = "x" } } } };
            }
            """;
        const string expected = """
            class C
            {
                object M() => new[]
                {
                    new
                    {
                        op = "test",
                        value = new
                        {
                            rel = "link",
                            attributes = new
                            {
                                name = "pull"
                            }
                        }
                    },
                    new
                    {
                        op = "add",
                        value = new
                        {
                            rel = "other",
                            attributes = new
                            {
                                name = "x"
                            }
                        }
                    }
                };
            }
            """;
        var document = CreateDocument(source);
        Assert.That(await GetDiagnosticsAsync(document), Is.Not.Empty);

        var fixedDocument = await FixAllAsync(document);
        Assert.That((await fixedDocument.GetTextAsync()).ToString(), Is.EqualTo(expected));
        Assert.That(await GetDiagnosticsAsync(fixedDocument), Is.Empty);
        AssertSameTokens(source, (await fixedDocument.GetTextAsync()).ToString());
    }

    [Test]
    public async Task FixAll_ExpandsSingleMemberCollectionInitializers()
    {
        const string source = "class C { object M() => new System.Collections.Generic.List<object> { new object() }; }";
        const string expected = "class C { object M() => new System.Collections.Generic.List<object>\n{\n    new object()\n}; }";
        var document = CreateDocument(source);

        Assert.That(await GetDiagnosticsAsync(document), Is.Not.Empty);
        var fixedDocument = await FixAllAsync(document);
        Assert.That((await fixedDocument.GetTextAsync()).ToString(), Is.EqualTo(expected));
        Assert.That(await GetDiagnosticsAsync(fixedDocument), Is.Empty);
        AssertSameTokens(source, expected);
    }

    [Test]
    public async Task FixAll_HandlesObjectWithAndNestedMemberInitializers()
    {
        const string source = """
            class C
            {
                object M(C original) => original with { A = new C { B = 1, Child = { B = 2 } }, B = 3 };
            }
            """;
        const string expected = """
            class C
            {
                object M(C original) => original with
                {
                    A = new C
                    {
                        B = 1,
                        Child =
                        {
                            B = 2
                        }
                    },
                    B = 3
                };
            }
            """;
        var fixedDocument = await FixAllAsync(CreateDocument(source));
        Assert.That((await fixedDocument.GetTextAsync()).ToString(), Is.EqualTo(expected));
        Assert.That(await GetDiagnosticsAsync(fixedDocument), Is.Empty);
        AssertSameTokens(source, (await fixedDocument.GetTextAsync()).ToString());
    }

    [Test]
    public async Task FixAll_HandlesTargetTypedObjectInitializers()
    {
        const string source = """
            class C
            {
                C M() => new() { Value = 1, Name = "test" };
            }
            """;
        const string expected = """
            class C
            {
                C M() => new()
                {
                    Value = 1,
                    Name = "test"
                };
            }
            """;
        var fixedDocument = await FixAllAsync(CreateDocument(source));
        Assert.That((await fixedDocument.GetTextAsync()).ToString(), Is.EqualTo(expected));
        Assert.That(await GetDiagnosticsAsync(fixedDocument), Is.Empty);
        AssertSameTokens(source, (await fixedDocument.GetTextAsync()).ToString());
    }

    [Test]
    public async Task FixAll_IndentsObjectsInsideComplexCollectionElements()
    {
        const string source = """
            class C
            {
                object M() => new System.Collections.Generic.Dictionary<string, object> { { "key", new { Value = 1 } } };
            }
            """;
        const string expected = """
            class C
            {
                object M() => new System.Collections.Generic.Dictionary<string, object>
                {
                    {
                        "key",
                        new
                        {
                            Value = 1
                        }
                    }
                };
            }
            """;
        var fixedDocument = await FixAllAsync(CreateDocument(source));
        Assert.That((await fixedDocument.GetTextAsync()).ToString(), Is.EqualTo(expected));
        Assert.That(await GetDiagnosticsAsync(fixedDocument), Is.Empty);
        AssertSameTokens(source, (await fixedDocument.GetTextAsync()).ToString());
    }

    [Test]
    public async Task FixAll_PreservesCommentsRawStringContentsAndCrLf()
    {
        const string input = """"
            class C
            {
                object M() => new { /* explains A */ A = """
                    literal text
                    """, // explains B
                    B = new { Value = 2 } };
            }
            """";
        var source = input.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\n", "\r\n", StringComparison.Ordinal);
        var fixedDocument = await FixAllAsync(CreateDocument(source));
        var actual = (await fixedDocument.GetTextAsync()).ToString();

        Assert.That(await GetDiagnosticsAsync(fixedDocument), Is.Empty);
        Assert.That(actual.Replace("\r\n", "", StringComparison.Ordinal), Does.Not.Contain("\n"));
        Assert.That(actual, Does.Not.Contain("\r\r\n"));
        Assert.That(actual.Replace("\r\n", "\n", StringComparison.Ordinal),
            Does.Contain("{\n        /* explains A */\n        A ="));
        AssertSameTokens(source, actual);
        var originalComments = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantTrivia()
            .Where(trivia => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            .Select(trivia => trivia.ToFullString());
        var fixedComments = CSharpSyntaxTree.ParseText(actual).GetRoot().DescendantTrivia()
            .Where(trivia => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            .Select(trivia => trivia.ToFullString());
        Assert.That(fixedComments, Is.EqualTo(originalComments));
    }

    [TestCase("new { }")]
    [TestCase("new { /* empty */ }")]
    [TestCase("new { Value = 1 }")]
    public async Task FixAll_ExpandsEmptyAndSingleMemberInitializersWithoutAnExistingLineEnding(string initializer)
    {
        var source = $"class C {{ object Value = {initializer}; }}";
        var document = CreateDocument(source);
        Assert.That(await GetDiagnosticsAsync(document), Is.Not.Empty);
        var fixedDocument = await FixAllAsync(document);
        var actual = (await fixedDocument.GetTextAsync()).ToString();
        Assert.That(await GetDiagnosticsAsync(fixedDocument), Is.Empty);
        Assert.That(actual, Does.Contain("new\n{"));
        AssertSameTokens(source, actual);
    }

    [Test]
    public async Task FixAll_MovesLineCommentOffTheOpeningBrace()
    {
        const string source = """
            class C
            {
                object M() => new { // comment
                    A = 1
                };
            }
            """;
        const string expected = """
            class C
            {
                object M() => new
                {
                    // comment
                    A = 1
                };
            }
            """;
        var fixedDocument = await FixAllAsync(CreateDocument(source));
        Assert.That((await fixedDocument.GetTextAsync()).ToString(), Is.EqualTo(expected));
        Assert.That(await GetDiagnosticsAsync(fixedDocument), Is.Empty);
        AssertSameTokens(source, (await fixedDocument.GetTextAsync()).ToString());
    }

    [Test]
    public async Task Analyzer_DetectsMisindentedMembersEvenWhenEveryTokenHasItsOwnLine()
    {
        const string source = """
            class C
            {
                object M() => new
                {
            A = 1,
            B = 2
                };
            }
            """;
        var document = CreateDocument(source);
        Assert.That(await GetDiagnosticsAsync(document), Has.Length.EqualTo(2));
        var fixedDocument = await FixAllAsync(document);
        Assert.That(await GetDiagnosticsAsync(fixedDocument), Is.Empty);
        Assert.That((await fixedDocument.GetTextAsync()).ToString().Replace("\r\n", "\n", StringComparison.Ordinal),
            Does.Contain("        A = 1,\n        B = 2"));
    }

    [Test]
    public async Task Analyzer_AcceptsFormattedObjectsAndCollectionInitializers()
    {
        const string source = """
            class C
            {
                object M() => new
                {
                    A = new C
                    {
                        B = 1
                    },
                    Empty = new
                    {
                    },
                    Values = new[] { 1, 2, 3 },
                    List = new System.Collections.Generic.List<int>
                    {
                        1,
                        2
                    }
                };
            }
            """;
        Assert.That(await GetDiagnosticsAsync(CreateDocument(source)), Is.Empty);
    }

    [Test]
    public async Task Analyzer_ChecksItsOwnProjectsWhichCannotReferenceThemselves()
    {
        DirectoryInfo? directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AI-Factory.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.That(directory, Is.Not.Null, "Could not find the repository root.");

        foreach (var projectName in new[] { "Formatting", "Formatting.CodeFixes" })
        {
            var projectPath = Path.Combine(directory!.FullName, projectName);
            var files = Directory.EnumerateFiles(projectPath, "*.cs", SearchOption.AllDirectories)
                .Where(path => !Path.GetRelativePath(projectPath, path).Split(Path.DirectorySeparatorChar)
                    .Any(part => part is "bin" or "obj"));

            foreach (var file in files)
            {
                var diagnostics = await GetDiagnosticsAsync(CreateDocument(await File.ReadAllTextAsync(file)));
                Assert.That(diagnostics, Is.Empty, $"Initializer layout violation in {file}.");
            }
        }
    }

    [Test]
    public async Task FixAll_HandlesAnonymousObjectsInsideLambdaExpressions()
    {
        const string source = """
            class C
            {
                object M() => new { A = F(() => new { B = 1, C = 2 }) };
            }
            """;
        var fixedDocument = await FixAllAsync(CreateDocument(source));
        var actual = (await fixedDocument.GetTextAsync()).ToString();
        Assert.That(await GetDiagnosticsAsync(fixedDocument), Is.Empty);
        Assert.That(actual.Replace("\r\n", "\n", StringComparison.Ordinal),
            Does.Contain("A = F(() => new\n        {\n            B = 1,\n            C = 2\n        })"));
        AssertSameTokens(source, actual);
    }

    private static Document CreateDocument(string source)
    {
        var workspace = new AdhocWorkspace();
        var project = workspace.AddProject("LayoutTests", LanguageNames.CSharp)
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Preview))
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddMetadataReference(MetadataReference.CreateFromFile(typeof(object).Assembly.Location));

        return project.AddDocument("Test.cs", SourceText.From(source));
    }

    private static async Task<ImmutableArray<Diagnostic>> GetDiagnosticsAsync(Document document, CancellationToken cancellationToken = default)
    {
        var compilation = await document.Project.GetCompilationAsync(cancellationToken);

        return await compilation!.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ObjectInitializerLayoutAnalyzer()))
            .GetAnalyzerDiagnosticsAsync(cancellationToken);
    }

    private static async Task<Document> FixAllAsync(Document document)
    {
        var provider = new ObjectInitializerLayoutCodeFixProvider();
        var context = new FixAllContext(
            document,
            provider,
            FixAllScope.Document,
            "InitializerNewLine",
            [ObjectInitializerLayoutAnalyzer.DIAGNOSTIC_ID],
            new LayoutDiagnosticProvider(),
            CancellationToken.None);
        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        Assert.That(action, Is.Not.Null);
        var operations = await action!.GetOperationsAsync(CancellationToken.None);
        var changed = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution;

        return changed.GetDocument(document.Id)!;
    }

    private static void AssertSameTokens(string before, string after)
    {
        var originalTokens = CSharpSyntaxTree.ParseText(before).GetRoot().DescendantTokens()
            .Select(token => (token.RawKind, token.Text));
        var fixedTokens = CSharpSyntaxTree.ParseText(after).GetRoot().DescendantTokens()
            .Select(token => (token.RawKind, token.Text));
        Assert.That(fixedTokens, Is.EqualTo(originalTokens));
    }

    private sealed class LayoutDiagnosticProvider : FixAllContext.DiagnosticProvider
    {
        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            return await GetDiagnosticsAsync(document, cancellationToken);
        }

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            return Task.FromResult<IEnumerable<Diagnostic>>([]);
        }

        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            var diagnostics = new List<Diagnostic>();

            foreach (var document in project.Documents)
            {
                diagnostics.AddRange(await GetDiagnosticsAsync(document, cancellationToken));
            }

            return diagnostics;
        }
    }
}
