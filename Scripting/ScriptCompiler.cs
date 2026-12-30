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
        var (forms, wrong) = FormText.Read(script.ToString(), ruby: false);
        problems.AddRange(wrong);
        if (problems.Count == 0)
        {
            var model = compilation.GetSemanticModel(script);
            problems.AddRange(Unawaited(model));
            problems.AddRange(Misnamed(model, forms));
        }

        return problems.OrderBy(problem => problem.Start).ToList();
    }

    /// <summary>Where something is used that can be null, such as the target when there is none. These never stop a script from running.</summary>
    public static List<CodeProblem> Hints(Compilation compilation, SyntaxTree script)
    {
        var careful = compilation.WithOptions(Options.WithNullableContextOptions(NullableContextOptions.Warnings).WithWarningLevel(1));
        return careful.GetSemanticModel(script).GetDiagnostics()
            .Where(problem => problem.Id is "CS8602" or "CS8629")
            .Select(problem => Tell(problem.Location, CanBeNull(problem, script)))
            .OrderBy(problem => problem.Start)
            .ToList();
    }

    private static string CanBeNull(Diagnostic problem, SyntaxTree script)
    {
        var what = script.GetRoot().FindNode(problem.Location.SourceSpan, getInnermostNodeForTie: true).ToString();
        what = what.Length > 40 || what.Contains('\n') ? "This" : what;
        return problem.Id == "CS8629" ? $"{what} can be null here. Check it first, or use ?? to say what to use instead." : $"{what} can be null here. Use ?. or check it first.";
    }

    // Without await, "Pause(5);" does nothing and "Game.Send" may come after what follows it.
    private static IEnumerable<CodeProblem> Unawaited(SemanticModel model) =>
        from statement in model.SyntaxTree.GetRoot().DescendantNodes().OfType<ExpressionStatementSyntax>()
        where statement.Expression is InvocationExpressionSyntax call
              && model.GetSymbolInfo(call).Symbol is IMethodSymbol { ReturnType: var type, Name: var name, ContainingType.Name: var home }
              && type is { Name: "Task" or "ValueTask", ContainingNamespace.Name: "Tasks" }
              && !(name == nameof(Toolkit.Start) && home == nameof(Toolkit))
        select Tell(statement.GetLocation(), $"Write await in front of this: await {statement.Expression}");

    /// <summary>Forms and controls that are asked for by a name nothing has.</summary>
    private static IEnumerable<CodeProblem> Misnamed(SemanticModel model, List<FormDesign> forms)
    {
        foreach (var name in model.SyntaxTree.GetRoot().DescendantNodes().OfType<LiteralExpressionSyntax>().Where(literal => literal.IsKind(SyntaxKind.StringLiteralExpression)))
        {
            var text = name.Token.ValueText;
            bool Is(string other) => other.Equals(text, StringComparison.OrdinalIgnoreCase);
            if (name.Parent is not ArgumentSyntax { Parent.Parent: var use } argument)
            {
                continue;
            }

            if (use is InvocationExpressionSyntax call && call.ArgumentList.Arguments[0] == argument && IsForm(model.GetSymbolInfo(call).Symbol?.ContainingType) && !forms.Exists(form => Is(form.Name)))
            {
                yield return Tell(name.GetLocation(), $"There is no form called {text} in this script. One starts with /* form {text} \"Its title\"");
            }
            else if (use is ElementAccessExpressionSyntax access && IsForm(model.GetTypeInfo(access.Expression).Type) && !forms.Exists(form => form.All().Any(part => Is(part.Name))))
            {
                yield return Tell(name.GetLocation(), $"Nothing in a form is called {text}.");
            }
        }

        static bool IsForm(ITypeSymbol? type) => type is { Name: nameof(Form), ContainingNamespace: { Name: "Scripting", ContainingNamespace.Name: "Ironmantle" } };
    }

    private static bool IsError(Diagnostic problem) => problem.Severity == DiagnosticSeverity.Error;

    private static CodeProblem Tell(Diagnostic problem) => Tell(problem.Location, IsMaybe(problem)
        ? "With ?. this can be null as well as true or false. Write == true after it."
        : problem.GetMessage());

    /// <summary>if (GameObj.Target?.IsDead) and the like. The compiler's own words are about converting types.</summary>
    private static bool IsMaybe(Diagnostic problem) => problem.Id is "CS0266" or "CS0029" && problem.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Contains("'bool?' to 'bool'", StringComparison.Ordinal);

    private static CodeProblem Tell(Location where, string message) =>
        new(where.GetLineSpan().StartLinePosition.Line + 1, where.SourceSpan.Start, where.SourceSpan.End, message);
}
