namespace DrillPress;

internal sealed class CandidateRule<T>(
    CodeQuery<T> query,
    RuleDescriptor descriptor,
    Func<T, ReportTarget?>? target,
    Func<T, FixProposal?>? fix,
    Func<T, object?>? reportKey,
    Func<T, string>? detail,
    Func<T, string?>? evidence,
    Func<T, IReadOnlyList<CoverageEvidence>>? coverageFacts,
    Func<T, ConditionFailure>? failure,
    CodeQuery<AnalysisProject>? coverageScope
) : CompiledRule(descriptor.Id)
{
    public override void Prepare(AnalysisSolution solution) => _ = query.In(solution);

    public override IEnumerable<AnalysisProject> CoverageContexts(
        AnalysisSolution planning,
        ReportingScope reporting
    )
    {
        // An explicit scope skips projects in which nothing can report.
        if (coverageScope is not null)
            return coverageScope
                .In(planning)
                .Where(project => !reporting.ExcludesAllSourceOf(project));
        if (!query.RequiresCoverage)
            return [];
        return query
            .Evaluate(planning)
            .SelectMany(candidate =>
                (target?.Invoke(candidate), candidate) switch
                {
                    // Unlocated candidates without ReportAt fail later in evaluation; plan every context for them.
                    (null, not (ICodeElement or AnalysisProject)) => planning.Projects,
                    var (report, _) => (report ?? DefaultTarget(candidate, reporting)) switch
                    {
                        null => [],
                        { Source: var source } when !IsReportable(reporting, source) => [],
                        var located => candidate switch
                        {
                            AnalysisProject project => [project],
                            ICodeElement element => [element.Source.Project],
                            _ => [located.Source.Project],
                        },
                    },
                }
            );
    }

    private ReportTarget? Target(T candidate, ReportingScope reporting) =>
        target?.Invoke(candidate) ?? DefaultTarget(candidate, reporting);

    // A project reports at its first ordinary source the scope includes. Null for a project in which nothing can
    // report, so an excluded project needs no ordinary source to report at.
    private static ReportTarget? DefaultTarget(T candidate, ReportingScope reporting) =>
        candidate is AnalysisProject project && reporting.ExcludesAllSourceOf(project)
            ? null
            : ReportingLocation.Default(candidate, reporting.Includes);

    // Eligibility follows where a finding lands, so ReportAt cannot anchor findings in generated, non-target or
    // excluded source.
    private static bool IsReportable(ReportingScope reporting, AnalysisSource source) =>
        !source.Document.IsGenerated && reporting.Includes(source);

    // Condition evidence comes first; an author's evidence must stay on the single line the output gives it.
    private string? Evidence(T candidate)
    {
        var supplied = detail?.Invoke(candidate);
        if (evidence?.Invoke(candidate) is not { } written)
            return supplied;
        var breaksLine = written.Any(character =>
            character is '\r' or '\n' or '\u0085' or '\u2028' or '\u2029'
        );
        if (!breaksLine && string.IsNullOrWhiteSpace(written))
            return supplied;
        if (breaksLine || written.Any(char.IsControl))
            throw new InvalidOperationException(
                $"Rule '{descriptor.Id}' returned evidence that is not a single line of text: '{written}'."
            );
        return supplied is null ? written : supplied + "; " + written;
    }

    public override IEnumerable<RuleDiagnostic> Evaluate(
        AnalysisSolution solution,
        ReportingScope reporting
    )
    {
        var candidates = query
            .Evaluate(solution)
            .Select(candidate =>
            {
                solution.CancellationToken.ThrowIfCancellationRequested();
                return (Candidate: candidate, Report: Target(candidate, reporting));
            })
            .Where(item => item.Report is not null && IsReportable(reporting, item.Report.Source))
            .Select(item =>
            {
                var candidate = item.Candidate;
                var report = item.Report!;
                var proposal = fix?.Invoke(candidate);
                var outcome = failure?.Invoke(candidate);
                return (
                    Key: reportKey?.Invoke(candidate),
                    Diagnostic: new RuleDiagnostic(descriptor, report.Location)
                    {
                        Evidence = Evidence(candidate),
                        Disposition = outcome?.Disposition ?? FindingDisposition.Violation,
                        OutcomeRemediation = outcome?.Remediation,
                        Coverage = (coverageFacts?.Invoke(candidate) ?? [])
                            .Select(evidence =>
                                solution.Options.ExplainCoverage
                                    ? evidence
                                    : evidence with
                                    {
                                        Ranges = [],
                                        Calls = null,
                                    }
                            )
                            .ToArray(),
                        Source = report.Source,
                        Fix = proposal,
                        Fixes = proposal is null ? [] : [proposal],
                    }
                );
            })
            .OrderBy(item => item.Diagnostic.Location.FilePath, StringComparer.Ordinal)
            .ThenBy(item => item.Diagnostic.Location.Start)
            .ToArray();
        return reportKey is null
            ? candidates.Select(item => item.Diagnostic)
            : candidates
                .GroupBy(item => (item.Diagnostic.Source?.Project, item.Key))
                .Select(group =>
                    group.OrderBy(item => item.Diagnostic.Disposition).First().Diagnostic with
                    {
                        Fixes = Array.AsReadOnly(
                            group.SelectMany(item => item.Diagnostic.Fixes).ToArray()
                        ),
                    }
                );
    }
}
