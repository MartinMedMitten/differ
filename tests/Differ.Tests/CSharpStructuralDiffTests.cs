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

    [Fact]
    public void Changed_parameter_list_is_one_change_not_removed_plus_added()
    {
        const string oldSource = """
            namespace Demo;

            public sealed class OrderService
            {
                public OrderService(int version)
                {
                }

                public decimal Calculate(decimal amount)
                {
                    return amount;
                }
            }
            """;

        const string newSource = """
            namespace Demo;

            public sealed class OrderService
            {
                public OrderService(int version, string region)
                {
                }

                public decimal Calculate(decimal amount, bool rounded)
                {
                    return amount;
                }
            }
            """;

        var diff = _diffEngine.Compare(
            _analyzer.Analyze("OrderService.cs", oldSource),
            _analyzer.Analyze("OrderService.cs", newSource));

        var constructor = Assert.Single(diff, item => item.SymbolKind == CodeSymbolKind.Constructor);
        Assert.Equal(DiffItemKind.Changed, constructor.Kind);
        Assert.Equal("Demo.OrderService.ctor(int,string)", constructor.Id);
        Assert.Contains("OrderService(int version)", constructor.OldSource);
        Assert.Contains("OrderService(int version, string region)", constructor.NewSource);

        var method = Assert.Single(diff, item => item.SymbolKind == CodeSymbolKind.Method);
        Assert.Equal(DiffItemKind.Changed, method.Kind);
        Assert.Equal("Demo.OrderService.Calculate(decimal,bool)", method.Id);
    }

    [Fact]
    public void Ambiguous_overload_changes_stay_removed_plus_added()
    {
        const string oldSource = """
            namespace Demo;

            public sealed class Formatter
            {
                public string Format(int value)
                {
                    return value.ToString();
                }
            }
            """;

        const string newSource = """
            namespace Demo;

            public sealed class Formatter
            {
                public string Format(long value)
                {
                    return value.ToString();
                }

                public string Format(double value)
                {
                    return value.ToString();
                }
            }
            """;

        var diff = _diffEngine.Compare(
            _analyzer.Analyze("Formatter.cs", oldSource),
            _analyzer.Analyze("Formatter.cs", newSource));

        Assert.Contains(diff, item =>
            item.Kind == DiffItemKind.Removed && item.Id == "Demo.Formatter.Format(int)");
        Assert.Contains(diff, item =>
            item.Kind == DiffItemKind.Added && item.Id == "Demo.Formatter.Format(long)");
        Assert.Contains(diff, item =>
            item.Kind == DiffItemKind.Added && item.Id == "Demo.Formatter.Format(double)");
        Assert.DoesNotContain(diff, item => item.Kind == DiffItemKind.Changed);
    }

    [Fact]
    public void Whitespace_only_changes_are_not_reported()
    {
        const string oldSource = """
            namespace Demo;

            public sealed class Calculator
            {
                public int Sum(int left, int right)
                {
                    var total = left + right;
                    return total;
                }
            }
            """;

        const string newSource = """
            namespace Demo;

            public sealed class Calculator
            {

                public int Sum(int left, int right)
                {
                        var total = left + right;

                    return total;
                }
            }
            """;

        var diff = _diffEngine.Compare(
            _analyzer.Analyze("Calculator.cs", oldSource),
            _analyzer.Analyze("Calculator.cs", newSource));

        Assert.Empty(diff);
    }

    [Fact]
    public void Whitespace_change_inside_string_literal_is_still_a_change()
    {
        const string oldSource = """
            namespace Demo;

            public sealed class Greeter
            {
                public string Greet()
                {
                    return "hello world";
                }
            }
            """;

        const string newSource = """
            namespace Demo;

            public sealed class Greeter
            {
                public string Greet()
                {
                    return "hello  world";
                }
            }
            """;

        var diff = _diffEngine.Compare(
            _analyzer.Analyze("Greeter.cs", oldSource),
            _analyzer.Analyze("Greeter.cs", newSource));

        Assert.Contains(diff, item =>
            item.Kind == DiffItemKind.Changed &&
            item.Id == "Demo.Greeter.Greet()");
    }
}
