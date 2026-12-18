using DrillPress;
using DrillPress.Testing;
using Xunit;

namespace DrillPress.UnitTests.RuleAuthoring.Queries;

public sealed class CodeFileTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData("class C { }", 1)]
    [InlineData("class C { }\n", 1)]
    [InlineData("class C\r\n{\r\n}\r\n\r\n", 4)]
    [InlineData("class C\n{\n}\n  ", 4)]
    public void Lines_count_physical_lines_without_the_one_after_a_final_line_break(
        string source,
        int expected
    )
    {
        var file = File(source);

        var lines = file.Lines;

        Assert.Equal(expected, lines);
    }

    [Fact]
    public void Code_lines_leave_out_blank_lines_comments_and_disabled_text()
    {
        var file = File(
            """"
            // File header.
            using System;

            namespace Sample;

            /// <summary>
            /// Documented.
            /// </summary>
            class C
            {
                /* Block
                   comment. */
                #region Members
                string Text = """
                    first

                    last
                    """; // Trailing comment.
                string Sum = $"""
                    {1 +

                        2}
                    """;
            #if false
                int Disabled;
            #endif
                #endregion
            }

            """"
        );

        var lines = (file.Lines, file.CodeLines);

        Assert.Equal((28, 19), lines);
    }

    private static CodeFile File(string source)
    {
        var workspace = new RuleTestWorkspace();
        workspace.AddProject("Sample", [new("C.cs", source)]);
        var solution = workspace.Analyze(TestContext.Current.CancellationToken);
        return Code.Files.In(solution).Single();
    }
}
