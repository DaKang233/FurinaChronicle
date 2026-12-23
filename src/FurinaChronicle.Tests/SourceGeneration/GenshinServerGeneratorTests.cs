// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.SourceGeneration;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace FurinaChronicle.Tests.SourceGeneration;

public sealed class GenshinServerGeneratorTests
{
    private const string Mainland =
        """[GenshinServerCode(GenshinGameRoleIdentity.MainlandGameBiz, "cn_gf01")] ChinaOfficial = 1""";
    private const string America =
        """[GenshinServerCode(GenshinGameRoleIdentity.GlobalGameBiz, "os_usa")] America = 3""";
    private const string Asia =
        """[GenshinServerCode(GenshinGameRoleIdentity.GlobalGameBiz, "os_asia")] Asia = 5""";
    private const string Valid = $"Unknown = 0, {Mainland}, {America}, {Asia}";

    [Fact]
    public void GeneratedLookupsCompileWithTheConsumer()
    {
        var driver = CreateDriver().RunGeneratorsAndUpdateCompilation(Input(Valid),
            out var result, out var diagnostics);
        Assert.Empty(diagnostics);
        GeneratedSource(driver);

        var consumer = CSharpSyntaxTree.ParseText("""
            #nullable enable
            using FurinaChronicle.Core.Archives;
            public static class Consumer
            {
                public static GenshinServer? Resolve(GameServerRegion region) => GenshinServer.FromRegion(region);
                public static GenshinServer? Resolve(string? code) => GenshinServer.FromCode(code);
            }
            """);
        Assert.DoesNotContain(result.AddSyntaxTrees(consumer).GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void DeclarationOrderDoesNotChangeTheGeneratedSource()
    {
        string first = GeneratedSource(CreateDriver().RunGenerators(Input(Valid)));
        var reversed = Input($"{Asia}, {America}, {Mainland}, Unknown = 0");
        Assert.Equal(first, GeneratedSource(CreateDriver().RunGenerators(reversed)));
    }

    [Fact]
    public void IgnoresUnrelatedRegionsWithTheSameEnumName()
    {
        var result = Result(CreateDriver().RunGenerators(Input("Unknown, Unannotated", "Other.Game")));
        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.GeneratedSources);
    }

    [Theory]
    [InlineData("FCG005", Valid + ", Unannotated = 7")]
    [InlineData("FCG006", """Unknown, [GenshinServerCode(null, "cn_gf01")] Invalid""")]
    [InlineData("FCG006", """Unknown, [GenshinServerCode("hk4e_cn", null)] Invalid""")]
    [InlineData("FCG006", """Unknown, [GenshinServerCode("hk4e_cn", "")] Invalid""")]
    [InlineData("FCG006", """Unknown, [GenshinServerCode("hk4e_cn", "cn_")] Invalid""")]
    [InlineData("FCG006", """Unknown, [GenshinServerCode("hk4e_cn", "cn_GF01")] Invalid""")]
    [InlineData("FCG006", """Unknown, [GenshinServerCode("hk4e_cn", "cn_gf０１")] Invalid""")]
    [InlineData("FCG006", """Unknown, [GenshinServerCode("hk4e_global", "os_a_b")] Invalid""")]
    [InlineData("FCG006", """Unknown, [GenshinServerCode("hk4e_global", "os_usa ")] Invalid""")]
    [InlineData("FCG006", """Unknown, [GenshinServerCode("hk4e_global", "cn_gf01")] Invalid""")]
    [InlineData("FCG006", """Unknown, [GenshinServerCode("hk4e_cn", "os_usa")] Invalid""")]
    [InlineData("FCG006", """Unknown, [GenshinServerCode("other", "os_usa")] Invalid""")]
    [InlineData("FCG007", Valid + """, [GenshinServerCode("hk4e_global", "os_usa")] Duplicate = 7""")]
    [InlineData("FCG008", Valid + """, [GenshinServerCode("hk4e_cn", "cn_qd01")] Alias = 1""")]
    [InlineData("FCG008", Valid + """, [GenshinServerCode("hk4e_cn", "cn_qd01")] Alias = 0""")]
    [InlineData("FCG008", Mainland)]
    [InlineData("FCG008", "Unknown = 2, " + Mainland)]
    [InlineData("FCG008", """[GenshinServerCode("hk4e_cn", "cn_qd01")] Unknown = 0, """ + Mainland)]
    public void InvalidDefinitionsReportErrorsAtTheSource(string diagnosticId, string members)
    {
        var result = Result(CreateDriver().RunGenerators(Input(members)));
        Assert.Empty(result.GeneratedSources);
        Assert.Contains(result.Diagnostics, d => d.Id == diagnosticId &&
            d.Severity == DiagnosticSeverity.Error && d.Location.IsInSource);
    }

    [Fact]
    public void ReusedDriverClearsErrorsAndRegeneratesAfterACodeChanges()
    {
        var original = Input(Valid);
        var driver = CreateDriver().RunGenerators(original);
        string first = GeneratedSource(driver);
        driver = driver.RunGenerators(Input(Valid.Replace("os_asia", "os_usa", StringComparison.Ordinal)));
        Assert.Contains(Result(driver).Diagnostics, d => d.Id == "FCG007");
        Assert.Empty(Result(driver).GeneratedSources);

        var updated = Input(Valid.Replace("os_asia", "os_asia2", StringComparison.Ordinal));
        driver = driver.RunGenerators(updated);
        string changed = GeneratedSource(driver);
        Assert.NotEqual(first, changed);
        Assert.Equal(GeneratedSource(CreateDriver().RunGenerators(updated)), changed);
        Assert.Equal(first, GeneratedSource(driver.RunGenerators(original)));
    }

    private static GeneratorDriver CreateDriver() =>
        CSharpGeneratorDriver.Create(new GenshinServerGenerator().AsSourceGenerator());

    private static GeneratorRunResult Result(GeneratorDriver driver)
    {
        var result = Assert.Single(driver.GetRunResult().Results);
        Assert.Null(result.Exception);
        return result;
    }

    private static string GeneratedSource(GeneratorDriver driver)
    {
        var result = Result(driver);
        Assert.Empty(result.Diagnostics);
        var source = Assert.Single(result.GeneratedSources);
        Assert.Equal("GenshinServer.g.cs", source.HintName);
        return source.SourceText.ToString();
    }

    private static CSharpCompilation Input(string members, string ns = "FurinaChronicle.Core.Archives")
    {
        var syntax = CSharpSyntaxTree.ParseText($$"""
            namespace {{ns}};
            public static class GenshinGameRoleIdentity
            {
                public const string MainlandGameBiz = "hk4e_cn";
                public const string GlobalGameBiz = "hk4e_global";
            }
            [System.AttributeUsage(System.AttributeTargets.Field)]
            public sealed class GenshinServerCodeAttribute : System.Attribute
            {
                public GenshinServerCodeAttribute(string gameBiz, string code) { }
            }
            public enum GameServerRegion
            {
                {{members}}
            }
            public sealed partial class GenshinServer
            {
                private GenshinServer(GameServerRegion region, string gameBiz, string code) { }
            }
            """, path: "GameServerRegion.cs");
        var compilation = CSharpCompilation.Create("GeneratorFixture",
            syntaxTrees: [syntax],
            references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.DoesNotContain(compilation.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        return compilation;
    }
}
