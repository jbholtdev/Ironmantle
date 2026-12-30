using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;

namespace Ironmantle.Scripting;

/// <summary>Helps the script editor: what could come next, what it means, and what is wrong.</summary>
internal sealed class CodeHelper
{
    private readonly AdhocWorkspace _workspace = new(MefHostServices.DefaultHost);
    private readonly DocumentId _script;
    private Document? _asked;
    private IReadOnlyList<CompletionItem> _items = [];

    public CodeHelper()
    {
        var project = _workspace.AddProject(ProjectInfo.Create(
            ProjectId.CreateNewId(), VersionStamp.Default, "script", "script", LanguageNames.CSharp,
            compilationOptions: ScriptCompiler.Options, parseOptions: ScriptCompiler.Reading, metadataReferences: ScriptCompiler.References.Value));
        _workspace.AddDocument(project.Id, "usings.cs", SourceText.From(ScriptCompiler.Usings));
        _script = _workspace.AddDocument(project.Id, ScriptCompiler.FileName, SourceText.From(string.Empty)).Id;
    }

    private Document With(string code) => _workspace.CurrentSolution.GetDocument(_script)!.WithText(SourceText.From(code));

    public async Task<FromHost> CompleteAsync(ToHost question)
    {
        var document = With(question.Code);
        var service = CompletionService.GetService(document)!;
        var trigger = question.Typed.Length == 1 ? CompletionTrigger.CreateInsertionTrigger(question.Typed[0]) : CompletionTrigger.Invoke;
        var found = question.Typed.Length == 1 && !service.ShouldTriggerCompletion(await document.GetTextAsync(), question.At, trigger)
            ? CompletionList.Empty
            : await service.GetCompletionsAsync(document, question.At, trigger);
        _asked = document;
        _items = found.ItemsList;
        return new FromHost
        {
            Say = "items",
            Id = question.Id,
            Start = found.Span.Start,
            Items = found.ItemsList.Select(item => new CodeItem(item.DisplayText, item.DisplayText + item.DisplayTextSuffix, item.Tags.FirstOrDefault() ?? string.Empty)).ToList()
        };
    }

    public async Task<FromHost> DescribeAsync(ToHost question)
    {
        var text = string.Empty;
        if (_asked is { } document && question.At >= 0 && question.At < _items.Count)
        {
            text = (await CompletionService.GetService(document)!.GetDescriptionAsync(document, _items[question.At]))?.Text ?? string.Empty;
        }

        return new FromHost { Say = "about", Id = question.Id, Text = text };
    }

    public async Task<FromHost> CheckAsync(ToHost question)
    {
        var document = With(question.Code);
        var compilation = await document.Project.GetCompilationAsync();
        var script = (await document.GetSyntaxTreeAsync())!;
        return new FromHost { Say = "problems", Id = question.Id, Problems = ScriptCompiler.Problems(compilation!, script), Hints = ScriptCompiler.Hints(compilation!, script) };
    }
}
