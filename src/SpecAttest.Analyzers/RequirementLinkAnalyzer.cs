using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SpecAttest.Analyzers;

#pragma warning disable RS1004 // The package targets analyzers/dotnet/cs and is tested with the C# compiler.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
#pragma warning restore RS1004
public sealed class RequirementLinkAnalyzer : DiagnosticAnalyzer
{
    private const string CatalogName = "specattest.requirements.txt";
    private const string Category = "SpecAttest";

    private static readonly DiagnosticDescriptor InvalidId = new(
        "SAT001", "Use a nonempty requirement ID",
        "Provide a requirement ID without leading or trailing whitespace",
        Category, DiagnosticSeverity.Warning, true);

    private static readonly DiagnosticDescriptor Duplicate = new(
        "SAT002", "Remove the duplicate trace link",
        "Requirement '{0}' already has this {1} link on '{2}'",
        Category, DiagnosticSeverity.Warning, true);

    private static readonly DiagnosticDescriptor InvalidKind = new(
        "SAT003", "Use a declared proof kind",
        "Value '{0}' is not a declared SpecAttest.ProofKind",
        Category, DiagnosticSeverity.Warning, true);

    private static readonly DiagnosticDescriptor MissingCatalog = new(
        "SAT004", "Supply the requirement catalog",
        "Include one readable, nonempty '{0}' as an AdditionalFile to check requirement IDs",
        Category, DiagnosticSeverity.Warning, true, customTags: WellKnownDiagnosticTags.CompilationEnd);

    private static readonly DiagnosticDescriptor UnknownId = new(
        "SAT005", "Reference a requirement in the catalog",
        "Requirement '{0}' was not found in '{1}' (case-sensitive)",
        Category, DiagnosticSeverity.Warning, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(InvalidId, Duplicate, InvalidKind, MissingCatalog, UnknownId);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(Start);
    }

    private static void Start(CompilationStartAnalysisContext context)
    {
        var implements = context.Compilation.GetTypeByMetadataName("SpecAttest.ImplementsRequirementAttribute");
        var verifies = context.Compilation.GetTypeByMetadataName("SpecAttest.VerifiesRequirementAttribute");
        if (implements is null && verifies is null)
            return;

        var kinds = context.Compilation.GetTypeByMetadataName("SpecAttest.ProofKind")?.GetMembers()
            .OfType<IFieldSymbol>().Where(f => f.HasConstantValue)
            .Select(f => f.ConstantValue).OfType<int>().ToImmutableHashSet() ?? ImmutableHashSet<int>.Empty;
        var catalog = ReadCatalog(context.Options, context.CancellationToken);
        int used = 0;
        if (catalog is null)
        {
            context.RegisterCompilationEndAction(end =>
            {
                if (Volatile.Read(ref used) != 0)
                    end.ReportDiagnostic(Diagnostic.Create(MissingCatalog, Location.None, CatalogName));
            });
        }

        context.RegisterSymbolAction(symbol => Inspect(symbol.Symbol, symbol.ReportDiagnostic, symbol.CancellationToken),
            SymbolKind.NamedType, SymbolKind.Method, SymbolKind.Property);
        // Method annotations can also occur inside a method body.
        context.RegisterOperationAction(op =>
        {
            var symbol = op.Operation is ILocalFunctionOperation local
                ? local.Symbol
                : ((IAnonymousFunctionOperation)op.Operation).Symbol;
            Inspect(symbol, op.ReportDiagnostic, op.CancellationToken);
        }, OperationKind.LocalFunction, OperationKind.AnonymousFunction);

        void Inspect(ISymbol symbol, Action<Diagnostic> report, CancellationToken cancellationToken)
        {
            HashSet<(string Id, int? ProofKind)>? seen = null;
            foreach (var attribute in symbol.GetAttributes())
            {
                if (attribute.AttributeClass is null || attribute.ApplicationSyntaxReference is not { } syntax)
                    continue;
                bool verification = SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, verifies);
                if (!verification && !SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, implements))
                    continue;

                if (catalog is null)
                    Interlocked.Exchange(ref used, 1);

                var args = attribute.ConstructorArguments;
                if (args.Length != (verification ? 2 : 1) || args.Any(a => a.Kind == TypedConstantKind.Error))
                    continue;

                var location = syntax.GetSyntax(cancellationToken).GetLocation();
                var id = args[0].Value as string;
                if (id is null || id.Length == 0 || id.Trim() != id)
                {
                    report(Diagnostic.Create(InvalidId, location));
                    continue;
                }

                if (catalog is not null && !catalog.Contains(id))
                    report(Diagnostic.Create(UnknownId, location, id, CatalogName));

                int? kind = verification ? args[1].Value as int? : null;
                if (verification && (kind is null || !kinds.Contains(kind.Value)))
                {
                    report(Diagnostic.Create(InvalidKind, location, args[1].Value));
                    continue;
                }

                seen ??= new HashSet<(string, int?)>();
                if (!seen.Add((id, kind)))
                    report(Diagnostic.Create(Duplicate, location, id, verification ? "verification" : "implementation", symbol.Name));
            }
        }
    }

    private static ImmutableHashSet<string>? ReadCatalog(AnalyzerOptions options, CancellationToken cancellationToken)
    {
        var files = options.AdditionalFiles.Where(file =>
            string.Equals(Path.GetFileName(file.Path), CatalogName, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (files.Length != 1 || files[0].GetText(cancellationToken) is not { } text)
            return null;

        var ids = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        foreach (var line in text.Lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string id = line.ToString().Trim();
            if (id.Length > 0 && id[0] != '#')
                ids.Add(id);
        }
        return ids.Count == 0 ? null : ids.ToImmutable();
    }
}
