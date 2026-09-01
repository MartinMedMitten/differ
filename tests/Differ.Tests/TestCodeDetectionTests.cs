using Differ.Core;
using Differ.CSharp;

namespace Differ.Tests;

public sealed class TestCodeDetectionTests
{
    private readonly CSharpStructureAnalyzer _analyzer = new();

    [Fact]
    public void Xunit_class_without_class_attribute_is_test_code_including_helpers()
    {
        const string source = """
            namespace Demo.Tests;

            public sealed class CalculatorTests
            {
                private readonly int _seed = 1;

                [Fact]
                public void Adds_numbers()
                {
                }

                public int Helper()
                {
                    return _seed;
                }
            }

            public sealed class Calculator
            {
                public int Add(int left, int right)
                {
                    return left + right;
                }
            }
            """;

        var symbols = _analyzer.Analyze("CalculatorTests.cs", source);

        Assert.True(Single(symbols, "Demo.Tests.CalculatorTests").IsTest);
        Assert.True(Single(symbols, "Demo.Tests.CalculatorTests.Adds_numbers()").IsTest);
        Assert.True(Single(symbols, "Demo.Tests.CalculatorTests.Helper()").IsTest);
        Assert.True(Single(symbols, "Demo.Tests.CalculatorTests._seed").IsTest);
        Assert.False(Single(symbols, "Demo.Tests.Calculator").IsTest);
        Assert.False(Single(symbols, "Demo.Tests.Calculator.Add(int,int)").IsTest);
    }

    [Fact]
    public void NUnit_fixture_and_mstest_class_attributes_mark_all_members()
    {
        const string source = """
            namespace Demo.Tests;

            [TestFixture]
            public sealed class NUnitTests
            {
                public void PlainHelper()
                {
                }
            }

            [TestClass]
            public sealed class MsTests
            {
                public void PlainHelper()
                {
                }
            }
            """;

        var symbols = _analyzer.Analyze("Fixtures.cs", source);

        Assert.True(Single(symbols, "Demo.Tests.NUnitTests.PlainHelper()").IsTest);
        Assert.True(Single(symbols, "Demo.Tests.MsTests.PlainHelper()").IsTest);
    }

    [Fact]
    public void Diff_items_carry_the_test_flag()
    {
        const string oldSource = """
            namespace Demo.Tests;

            public sealed class CalculatorTests
            {
                [Fact]
                public void Adds_numbers()
                {
                    var expected = 1;
                }
            }
            """;

        const string newSource = """
            namespace Demo.Tests;

            public sealed class CalculatorTests
            {
                [Fact]
                public void Adds_numbers()
                {
                    var expected = 2;
                }
            }
            """;

        var diff = new StructuralDiffEngine().Compare(
            _analyzer.Analyze("CalculatorTests.cs", oldSource),
            _analyzer.Analyze("CalculatorTests.cs", newSource));

        var item = Assert.Single(diff);
        Assert.Equal(DiffItemKind.Changed, item.Kind);
        Assert.True(item.IsTest);
    }

    private static CodeSymbol Single(IReadOnlyList<CodeSymbol> symbols, string id)
    {
        return Assert.Single(symbols, symbol => symbol.Id == id);
    }
}
