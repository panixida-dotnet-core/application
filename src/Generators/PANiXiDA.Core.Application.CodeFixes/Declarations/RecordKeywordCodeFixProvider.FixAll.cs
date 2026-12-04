using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

namespace PANiXiDA.Core.Application.CodeFixes;

public sealed partial class RecordKeywordCodeFixProvider
{
    private sealed class RecordKeywordFixAll : FixAllProvider
    {
        internal static RecordKeywordFixAll Instance { get; } = new();

        public override IEnumerable<FixAllScope> GetSupportedFixAllScopes()
        {
            return WellKnownFixAllProviders.BatchFixer.GetSupportedFixAllScopes();
        }

        public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext)
        {
            if (fixAllContext.CodeActionEquivalenceKey is not null)
            {
                return WellKnownFixAllProviders.BatchFixer.GetFixAsync(fixAllContext);
            }

            var diagnostics = new ContextDiagnostics(fixAllContext);
            var batchContext = fixAllContext.Document is { } document
                ? new FixAllContext(document, fixAllContext.CodeFixProvider, fixAllContext.Scope, EquivalenceKey, fixAllContext.DiagnosticIds,
                    diagnostics, fixAllContext.CancellationToken)
                : new FixAllContext(fixAllContext.Project, fixAllContext.CodeFixProvider, fixAllContext.Scope, EquivalenceKey, fixAllContext.DiagnosticIds,
                    diagnostics, fixAllContext.CancellationToken);
            return WellKnownFixAllProviders.BatchFixer.GetFixAsync(batchContext);
        }
    }

    internal sealed class ContextDiagnostics(FixAllContext context) : FixAllContext.DiagnosticProvider
    {
        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            return await context.GetDocumentDiagnosticsAsync(document).ConfigureAwait(false);
        }

        public override async Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            return await context.GetProjectDiagnosticsAsync(project).ConfigureAwait(false);
        }

        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            return await context.GetAllDiagnosticsAsync(project).ConfigureAwait(false);
        }
    }
}
