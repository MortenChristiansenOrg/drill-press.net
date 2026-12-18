using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace DrillPress;

/// <summary>A reportable C# document. Linked memberships and alternate frameworks remain distinct.</summary>
public sealed class CodeFile(AnalysisSource source) : ICodeElement
{
    /// <summary>The document's semantic context.</summary>
    public AnalysisSource Source { get; } = source;

    /// <summary>Captured path with forward slashes, independent of the host operating system.</summary>
    public string Path => Source.Document.Path.Replace('\\', '/');

    /// <summary>The last component of the captured path.</summary>
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];

    /// <summary>The containing path, or an empty string for a bare filename.</summary>
    public string Folder => Path.LastIndexOf('/') is var index && index >= 0 ? Path[..index] : "";

    /// <summary>The path below the project directory, with forward slashes, such as <c>Orders/OrderService.cs</c>; null for a file outside it, such as a linked file. Loose sources are read from the directory analysis was started in.</summary>
    public string? RelativePath => ScopeQueries.RelativePath(Source, null);

    /// <summary>Whether the project's SDK default compile glob selects this file in this context; false for linked, explicitly listed and generated files, loose sources, and projects whose Compile items are customized. Only such files can be renamed or moved by a fix.</summary>
    public bool IsDefaultCompileItem => Source.Document.IsDefaultCompileItem;

    /// <summary>Whether the file contains top-level statements, which make it the program's entry point.</summary>
    public bool HasTopLevelStatements =>
        Source.Tree.GetRoot(Source.Project.CancellationToken) is CompilationUnitSyntax unit
        && unit.Members.OfType<GlobalStatementSyntax>().Any();

    /// <summary>The physical lines in the file, as an editor numbers them; a final line break does not start another line, and an empty file has none.</summary>
    public int Lines
    {
        get
        {
            var lines = Text.Lines;
            return lines[^1].Span.IsEmpty ? lines.Count - 1 : lines.Count;
        }
    }

    /// <summary>The lines holding code: part of a token or a preprocessor directive. Blank lines, comments, including documentation comments, and disabled text do not count; every line of a multi-line string does.</summary>
    public int CodeLines
    {
        get
        {
            var text = Text;
            var root = Source.Tree.GetRoot(Source.Project.CancellationToken);
            var counted = new bool[text.Lines.Count];
            foreach (var token in root.DescendantTokens())
                Mark(text, token.Span, counted);
            // Blank lines inside an interpolation are trivia, but they belong to the string.
            foreach (var interpolated in Source.Nodes<InterpolatedStringExpressionSyntax>())
                Mark(text, interpolated.Span, counted);
            foreach (var trivia in root.DescendantTrivia())
                if (trivia.IsDirective)
                    Mark(text, trivia.Span, counted);
            return counted.Count(line => line);
        }
    }

    private SourceText Text => Source.Tree.GetText(Source.Project.CancellationToken);

    private static void Mark(SourceText text, TextSpan span, bool[] counted)
    {
        if (span.IsEmpty)
            return;
        var first = text.Lines.GetLineFromPosition(span.Start).LineNumber;
        var last = text.Lines.GetLineFromPosition(span.End - 1).LineNumber;
        for (var line = first; line <= last; line++)
            counted[line] = true;
    }

    /// <summary>The start of the existing file, suitable for missing-counterpart diagnostics.</summary>
    public SourceLocation Location => Source.Locate(new(0, 0));

    /// <summary>Enumerates syntax in this document, including its root and structured trivia.</summary>
    public IEnumerable<CodeNode<TSyntax>> Nodes<TSyntax>()
        where TSyntax : SyntaxNode =>
        Source.Nodes<TSyntax>().Select(syntax => new CodeNode<TSyntax>(Source, syntax));
}
