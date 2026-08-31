using Differ.Core;
using Differ.CSharp;

namespace Differ.Tests;

public sealed class CSharpStructuralDiffTests
{
    private readonly CSharpStructureAnalyzer _analyzer = new();
    private readonly StructuralDiffEngine _diffEngine = new();

    [Fact]
    public void Analyzer_extracts_type_and_member_symbols()
    {
        const string source = """
            namespace Demo.Services;

            public sealed class OrderService
            {
                private readonly int version;

                public int Count { get; init; }

                public OrderService(int version)
                {
                    this.version = version;
                }

                public decimal Calculate(decimal amount, string region)
                {
                    return amount;
                }
            }
            """;

        var symbols = _analyzer.Analyze("OrderService.cs", source);

        Assert.Contains(symbols, symbol => symbol.Id == "Demo.Services.OrderService");
        Assert.Contains(symbols, symbol => symbol.Id == "Demo.Services.OrderService.ctor(int)");
        Assert.Contains(symbols, symbol => symbol.Id == "Demo.Services.OrderService.Calculate(decimal,string)");
        Assert.Contains(symbols, symbol => symbol.Id == "Demo.Services.OrderService.Count");
        Assert.Contains(symbols, symbol => symbol.Id == "Demo.Services.OrderService.version");

        var method = Assert.Single(symbols, symbol => symbol.Id == "Demo.Services.OrderService.Calculate(decimal,string)");
        Assert.StartsWith("public decimal Calculate", method.Source);
        Assert.Contains("\n{", method.Source);
    }

    [Fact]
    public void Diff_engine_classifies_added_removed_and_changed_members()
    {
        const string oldSource = """
            namespace Demo;

            public sealed class Calculator
            {
                public int Keep()
                {
                    return 1;
                }

                public int Change()
                {
                    return 2;
                }

                public int Remove()
                {
                    return 3;
                }
            }
            """;

        const string newSource = """
            namespace Demo;

            public sealed class Calculator
            {
                public int Keep()
                {
                    return 1;
                }

                public int Change()
                {
                    return 20;
                }

                public int Add()
                {
                    return 4;
                }
            }
            """;

        var oldSymbols = _analyzer.Analyze("Calculator.cs", oldSource);
        var newSymbols = _analyzer.Analyze("Calculator.cs", newSource);

        var diff = _diffEngine.Compare(oldSymbols, newSymbols);

        Assert.Contains(diff, item =>
            item.Kind == DiffItemKind.Changed &&
            item.Id == "Demo.Calculator.Change()");
        Assert.Contains(diff, item =>
            item.Kind == DiffItemKind.Removed &&
            item.Id == "Demo.Calculator.Remove()");
        Assert.Contains(diff, item =>
            item.Kind == DiffItemKind.Added &&
            item.Id == "Demo.Calculator.Add()");
        Assert.DoesNotContain(diff, item => item.Id == "Demo.Calculator.Keep()");
        Assert.DoesNotContain(diff, item =>
            item.Kind == DiffItemKind.Changed &&
            item.Id == "Demo.Calculator");
    }
}
