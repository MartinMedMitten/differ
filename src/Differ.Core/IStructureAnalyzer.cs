namespace Differ.Core;

public interface IStructureAnalyzer
{
    IReadOnlyList<CodeSymbol> Analyze(string path, string source);
}
