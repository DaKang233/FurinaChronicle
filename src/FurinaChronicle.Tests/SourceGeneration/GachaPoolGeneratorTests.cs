// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.SourceGeneration;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace FurinaChronicle.Tests.SourceGeneration;

public sealed class GachaPoolGeneratorTests
{
    private const string ValidPools = """
        [GachaPool(GachaSystem.Prayer, "301", "400", HasEventPeriods = true)] CharacterEvent,
        [GachaPool(GachaSystem.Prayer, "302", HasEventPeriods = true)] WeaponEvent,
        Unknown,
        [GachaPool(GachaSystem.Ode, "1000", HasEventPeriods = false)] StandardOde,
        [GachaPool(GachaSystem.Ode, "2000", "20011", "20012", "20021", "20022", HasEventPeriods = true)] EventOde
        """;

    [Fact]
    public void GeneratesOneDeterministicResolverForBothSystems()
    {
        string first = Resolver(CreateDriver().RunGenerators(Input(ValidPools)));
        string second = Resolver(CreateDriver().RunGenerators(Input(ValidPools)));
        Assert.Equal(first, second);
        Assert.Contains("public static partial class GachaPoolGroupResolver", first);
        foreach (var code in new[] { "301", "400", "302", "1000", "2000", "20011", "20012", "20021", "20022" })
            Assert.Contains($"\"{code}\"", first);
        Assert.Contains("CharacterEvent", first);
        Assert.Contains("EventOde", first);
    }

    [Fact]
    public void GeneratedMethodsCompileWithTheConsumer()
    {
        CreateDriver().RunGeneratorsAndUpdateCompilation(Input(ValidPools), out var result, out var diagnostics);
        Assert.Empty(diagnostics);
        Assert.DoesNotContain(result.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void DoesNotProcessAnUnrelatedEnumWithTheSameName()
    {
        var result = Result(CreateDriver().RunGenerators(Input("Unknown, Unannotated", "Other.Game")));
        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.GeneratedSources);
    }

    [Theory]
    [InlineData("FCG001", "CharacterEvent")]
    [InlineData("FCG004", """[GachaPool(GachaSystem.Prayer, "301")] CharacterEvent""")]
    [InlineData("FCG002", """[GachaPool((GachaSystem)42, "300", HasEventPeriods = true)] CharacterEvent""")]
    [InlineData("FCG002", """[GachaPool(GachaSystem.Prayer, "301", null, HasEventPeriods = true)] CharacterEvent""")]
    [InlineData("FCG002", """[GachaPool(GachaSystem.Prayer, "301", (string)null, HasEventPeriods = true)] CharacterEvent""")]
    [InlineData("FCG002", """[GachaPool(GachaSystem.Prayer, "", HasEventPeriods = true)] CharacterEvent""")]
    [InlineData("FCG002", """[GachaPool(GachaSystem.Prayer, null, HasEventPeriods = true)] CharacterEvent""")]
    [InlineData("FCG002", """[GachaPool(GachaSystem.Prayer, "30x", HasEventPeriods = true)] CharacterEvent""")]
    [InlineData("FCG002", """[GachaPool(GachaSystem.Prayer, "３０１", HasEventPeriods = true)] CharacterEvent""")]
    [InlineData("FCG002", """[GachaPool(GachaSystem.Ode, "2000", "2001A", HasEventPeriods = true)] EventOde""")]
    [InlineData("FCG002", """[GachaPool(GachaSystem.Ode, "2000", "", HasEventPeriods = true)] EventOde""")]
    [InlineData("FCG003", """[GachaPool(GachaSystem.Prayer, "301", "301", HasEventPeriods = true)] CharacterEvent""")]
    [InlineData("FCG003", """[GachaPool(GachaSystem.Ode, "2000", "20011", "20011", HasEventPeriods = true)] EventOde""")]
    [InlineData("FCG003", """
        [GachaPool(GachaSystem.Prayer, "301", HasEventPeriods = true)] CharacterEvent,
        [GachaPool(GachaSystem.Ode, "301", HasEventPeriods = true)] EventOde
        """)]
    [InlineData("FCG003", """
        [GachaPool(GachaSystem.Prayer, "301", "400", HasEventPeriods = true)] CharacterEvent,
        [GachaPool(GachaSystem.Prayer, "400", HasEventPeriods = true)] WeaponEvent
        """)]
    [InlineData("FCG003", """
        [GachaPool(GachaSystem.Prayer, "301", "400", HasEventPeriods = true)] CharacterEvent,
        [GachaPool(GachaSystem.Prayer, "302", "400", HasEventPeriods = true)] WeaponEvent
        """)]
    public void ReportsInvalidDefinitionsAtTheirSource(string diagnosticId, string members)
    {
        var result = Result(CreateDriver().RunGenerators(Input($"Unknown, {members}")));
        Assert.Empty(result.GeneratedSources);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == diagnosticId &&
            diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Location.IsInSource);
    }

    [Fact]
    public void ChangingOnlyTheEventFlagUpdatesTheGeneratedDefinition()
    {
        var driver = CreateDriver().RunGenerators(Input(ValidPools));
        Assert.Contains("hasEventPeriods: false, \"1000\"", Resolver(driver));
        driver = driver.RunGenerators(Input(ValidPools.Replace("= false", "= true", StringComparison.Ordinal)));
        Assert.Contains("hasEventPeriods: true, \"1000\"", Resolver(driver));
    }

    [Fact]
    public void ReusedDriverRefreshesAliasesAndClearsObsoleteErrors()
    {
        var original = Input(ValidPools);
        var driver = CreateDriver().RunGenerators(original);
        string first = Resolver(driver);
        driver = driver.RunGenerators(Input(ValidPools.Replace("20022", "20021", StringComparison.Ordinal)));
        Assert.Contains(Result(driver).Diagnostics, diagnostic => diagnostic.Id == "FCG003");
        driver = driver.RunGenerators(Input(ValidPools.Replace("20022", "20032", StringComparison.Ordinal)));
        string changed = Resolver(driver);
        Assert.Contains("\"20032\"", changed);
        Assert.DoesNotContain("\"20022\"", changed);
        Assert.Equal(first, Resolver(driver.RunGenerators(original)));
    }

    private static GeneratorDriver CreateDriver() =>
        CSharpGeneratorDriver.Create(new GachaPoolGenerator().AsSourceGenerator());

    private static GeneratorRunResult Result(GeneratorDriver driver)
    {
        var result = Assert.Single(driver.GetRunResult().Results);
        Assert.Null(result.Exception);
        return result;
    }

    private static string Resolver(GeneratorDriver driver)
    {
        var result = Result(driver);
        Assert.Empty(result.Diagnostics);
        var source = Assert.Single(result.GeneratedSources);
        Assert.Equal("GachaPoolGroupResolver.g.cs", source.HintName);
        return source.SourceText.ToString();
    }

    private static CSharpCompilation Input(string members, string ns = "FurinaChronicle.Core.Gacha")
    {
        var syntax = CSharpSyntaxTree.ParseText($$"""
            namespace {{ns}};
            public enum GachaSystem { Prayer, Ode }
            [System.AttributeUsage(System.AttributeTargets.Field)]
            public sealed class GachaPoolAttribute : System.Attribute
            {
                public GachaPoolAttribute(GachaSystem system, string queryType, params string[] aliases) { }
                public bool HasEventPeriods { get; set; }
            }
            public sealed class GachaPoolDefinition
            {
                internal GachaPoolDefinition(GachaSystem system, bool hasEventPeriods, params string[] types) { }
            }
            public enum GachaPoolGroup
            {
                {{members}}
            }
            """, path: "GachaPoolGroup.cs");
        var compilation = CSharpCompilation.Create("GeneratorFixture",
            syntaxTrees: [syntax],
            references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.DoesNotContain(compilation.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        return compilation;
    }
}
