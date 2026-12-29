using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace Ironmantle.Scripting;

/// <summary>Turns a script into code that can run, or says what is wrong with it.</summary>
internal static class ScriptCompiler
{
    public const string FileName = "script.cs";

    /// <summary>What every script has without asking.</summary>
    public const string Usings = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Text.RegularExpressions;
        global using System.Threading.Tasks;
        global using Ironmantle.Scripting;
        global using static Ironmantle.Scripting.Toolkit;
        global using Group = Ironmantle.Scripting.Group;
        """;

    public static readonly CSharpParseOptions Reading = new(LanguageVersion.Latest);

    // Warnings are for programmers. Forgetting await is told in plain words below.
    public static readonly CSharpCompilationOptions Options = new(OutputKind.ConsoleApplication, optimizationLevel: OptimizationLevel.Debug, nullableContextOptions: NullableContextOptions.Disable, warningLevel: 0);

    /// <summary>.NET itself and the toolkit, not the rest of Ironmantle.</summary>
    public static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
    {
        var own = typeof(Toolkit).Assembly.Location;
        var about = Path.ChangeExtension(own, ".xml");
        return
        [
            .. ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty).Split(Path.PathSeparator)
                .Where(path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "mscorlib.dll" or "netstandard.dll" or "Microsoft.CSharp.dll" or "Microsoft.Data.Sqlite.dll"))
                .Select(path => MetadataReference.CreateFromFile(path)),
            MetadataReference.CreateFromFile(own, documentation: File.Exists(about) ? XmlDocumentationProvider.CreateFromFile(about) : null)
        ];
    });

    public static (byte[]? Code, byte[] Symbols, List<CodeProblem> Problems) Compile(string name, string code)
    {
        var script = CSharpSyntaxTree.ParseText(SourceText.From(code, System.Text.Encoding.UTF8), Reading, FileName);
        var compilation = CSharpCompilation.Create(
            $"script-{name}-{Guid.NewGuid():N}",
            [script, CSharpSyntaxTree.ParseText(Usings, Reading)],
            References.Value,
            Options);
        var problems = Problems(compilation, script);
        if (problems.Count > 0)
        {
            return (null, [], problems);
        }

        using var assembly = new MemoryStream();
        using var symbols = new MemoryStream();
        var result = compilation.Emit(assembly, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        return result.Success ? (assembly.ToArray(), symbols.ToArray(), []) : (null, [], result.Diagnostics.Where(IsError).Select(Tell).ToList());
    }

    /// <summary>Everything that keeps the script from running, first line first.</summary>
    public static List<CodeProblem> Problems(Compilation compilation, SyntaxTree script)
    {
        var problems = compilation.GetDiagnostics().Where(IsError).Select(Tell).ToList();
        if (problems.Count == 0)
        {
            problems.AddRange(Unawaited(compilation.GetSemanticModel(script)));
        }

        return problems.OrderBy(problem => problem.Start).ToList();
    }

    // Without await, "Pause(5);" does nothing and "Game.Send" may come after what follows it.
    private static IEnumerable<CodeProblem> Unawaited(SemanticModel model) =>
        from statement in model.SyntaxTree.GetRoot().DescendantNodes().OfType<ExpressionStatementSyntax>()
        where statement.Expression is InvocationExpressionSyntax call
              && model.GetSymbolInfo(call).Symbol is IMethodSymbol { ReturnType: var type, Name: var name, ContainingType.Name: var home }
              && type is { Name: "Task" or "ValueTask", ContainingNamespace.Name: "Tasks" }
              && !(name == nameof(Toolkit.Start) && home == nameof(Toolkit))
        select Tell(statement.GetLocation(), $"Write await in front of this: await {statement.Expression}");

    private static bool IsError(Diagnostic problem) => problem.Severity == DiagnosticSeverity.Error;

    private static CodeProblem Tell(Diagnostic problem) => Tell(problem.Location, problem.GetMessage());

    private static CodeProblem Tell(Location where, string message) =>
        new(where.GetLineSpan().StartLinePosition.Line + 1, where.SourceSpan.Start, where.SourceSpan.End, message);
}
