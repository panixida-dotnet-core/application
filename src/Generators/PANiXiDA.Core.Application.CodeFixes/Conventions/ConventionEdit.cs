using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.CodeFixes.Conventions;

internal readonly struct ConventionEdit
{
    private ConventionEdit(string? name, string? @namespace, bool seal, bool publish, bool markReadModel, bool recordOnly)
    {
        Name = name;
        Namespace = @namespace;
        Seal = seal;
        Publish = publish;
        MarkReadModel = markReadModel;
        RecordOnly = recordOnly;
    }

    internal string? Name { get; }
    internal string? Namespace { get; }
    internal bool Seal { get; }
    internal bool Publish { get; }
    internal bool MarkReadModel { get; }
    internal bool RecordOnly { get; }
    internal int Order
    {
        get
        {
            if (Seal || Publish)
            {
                return 0;
            }

            return MarkReadModel ? 2 : 1;
        }
    }

    internal static bool TryCreate(Diagnostic diagnostic, out ConventionEdit edit)
    {
        diagnostic.Properties.TryGetValue(ApplicationDiagnosticProperties.ExpectedName, out var name);
        diagnostic.Properties.TryGetValue(ApplicationDiagnosticProperties.ExpectedNamespace, out var @namespace);
        var id = diagnostic.Id;
        edit = new ConventionEdit(name, @namespace,
            id == ApplicationDiagnosticIds.SealHandler || id == ApplicationDiagnosticIds.SealValidator || id == ApplicationDiagnosticIds.RecordShape,
            id == ApplicationDiagnosticIds.ValidatorVisibility, id == ApplicationDiagnosticIds.ReadModelMarker, id == ApplicationDiagnosticIds.RecordShape);
        return !diagnostic.Properties.ContainsKey(ApplicationDiagnosticProperties.GeneratedCode)
            && (name is not null || @namespace is not null || edit.Seal || edit.Publish || edit.MarkReadModel);
    }
}
