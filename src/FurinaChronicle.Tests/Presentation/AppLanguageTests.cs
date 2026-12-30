// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Collections;
using System.Resources;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Tests.Presentation;

public sealed class AppLanguageTests
{
    [Theory]
    [InlineData(null, "en-US", "en")]
    [InlineData(null, "en-GB", "en")]
    [InlineData(null, "zh-CN", "zh-Hans")]
    [InlineData(null, "zh-SG", "zh-Hans")]
    [InlineData(null, "zh-TW", "en")]
    [InlineData("system", "fr-CA", "en")]
    [InlineData("en", "zh-CN", "en")]
    [InlineData("EN", "ja-JP", "en")]
    [InlineData("zh-Hans", "en-GB", "zh-Hans")]
    [InlineData("de", "zh-CN", "en")]
    [InlineData("invalid_language", "en-US", "en")]
    public void ResolvePrefersSavedSelectionAndUsesEnglishForUnsupportedLanguages(
        string? preference, string systemLanguage, string expected)
    {
        Assert.Equal(expected, AppLanguage.Resolve(preference, CultureInfo.GetCultureInfo(systemLanguage)));
    }

    [Fact]
    public void ResolvesBundledResourcesAndFormatsMissingTranslationsInEnglish()
    {
        Assert.Equal("System default", AppLanguage.DisplayName(AppLanguage.System));
        Assert.Equal("No achievements", AppLanguage.Text("No achievements"));
        Assert.Equal("5 records", AppLanguage.Format($"{5} records"));
    }

    [Theory]
    [InlineData("zh-Hans", "设置")]
    [InlineData("en", "Settings")]
    [InlineData("ja", "Settings")]
    public void LooksUpBilingualResourcesAndFallsBackToEnglish(string language, string expected) =>
        Assert.Equal(expected, AppLanguage.Text("Settings", CultureInfo.GetCultureInfo(language)));

    [Fact]
    public void ChineseBackupLabelsDistinguishMergeFromScopedReplace()
    {
        var chinese = CultureInfo.GetCultureInfo("zh-Hans");
        Assert.Equal("合并", AppLanguage.Text("Merge", chinese));
        Assert.Equal("单个账号", AppLanguage.Text("Single account", chinese));
        Assert.Equal("单一领域", AppLanguage.Text("Single domain", chinese));
        Assert.NotEqual(AppLanguage.Text("Scoped Replace", chinese), AppLanguage.Text("Merge", chinese));
        Assert.Contains("替换", AppLanguage.Text("Scoped replacement", chinese));
        Assert.DoesNotContain("合并", AppLanguage.Text("Scoped replacement", chinese));
    }

    [Theory]
    [InlineData("\nThis message includes archive UIDs and requires your consent.", "包含档案中的 UID")]
    [InlineData("\nThis request includes UIDs for the entire archive. Explicit consent is required.", "整个档案内的 UID")]
    [InlineData("\nGame data is sent without UIDs.", "不包含 UID")]
    [InlineData("\nThis request excludes UIDs from game data.", "不包含 UID")]
    [InlineData("Send with UIDs", "携带 UID 并发送")]
    [InlineData("Agree to include UIDs and send", "携带 UID 并发送")]
    [InlineData("Use anonymous IDs", "改用匿名编号")]
    [InlineData("Use reference IDs instead", "改用匿名编号")]
    [InlineData("Delete chat", "删除对话")]
    [InlineData("Delete this chat and its attachment copies? Original files and archive data are kept.", "附件副本")]
    [InlineData("This model accepts images", "图片输入")]
    [InlineData("Run Ollama on CPU only", "CPU")]
    [InlineData("Disable thinking for services with a thinking parameter", "关闭思考")]
    public void ChineseChatLabelsDescribeTheAssociatedAction(string key, string expected)
    {
        Assert.Contains(expected, AppLanguage.Text(key, CultureInfo.GetCultureInfo(AppLanguage.SimplifiedChinese)));
    }

    [Fact]
    public void UsesChineseWhenTheEnglishSatelliteIsUnavailable()
    {
        var source = typeof(AppLanguage).Assembly.Location;
        var context = new AssemblyLoadContext("App language fallback test", isCollectible: true);
        context.Resolving += (_, request) =>
        {
            if (request.Name != "FurinaChronicle.Presentation.resources" || request.CultureName != "zh-Hans")
                return null;

            var path = Path.Combine(Path.GetDirectoryName(source)!, "zh-Hans", request.Name + ".dll");
            using var satellite = File.OpenRead(path);
            return context.LoadFromStream(satellite);
        };
        try
        {
            using var library = File.OpenRead(source);
            var copy = context.LoadFromStream(library);
            var type = copy.GetType(typeof(AppLanguage).FullName!, throwOnError: true)!;
            var lookup = type.GetMethod(nameof(AppLanguage.Text), [typeof(string), typeof(CultureInfo)])!;
            Assert.Equal("设置", lookup.Invoke(null, ["Settings", CultureInfo.GetCultureInfo("en")]));
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void ChineseCatalogCoversEveryEnglishKeyAndPreservesFormatParameters()
    {
        var resources = new ResourceManager("FurinaChronicle.Presentation.Localization.AppStrings",
            typeof(AppLanguage).Assembly);
        var english = resources.GetResourceSet(CultureInfo.GetCultureInfo("en"), true, false);
        var chinese = resources.GetResourceSet(CultureInfo.GetCultureInfo("zh-Hans"), true, false);
        Assert.NotNull(english);
        Assert.NotNull(chinese);
        Assert.Contains("Settings", english.Cast<DictionaryEntry>().Select(entry => entry.Key));
        foreach (DictionaryEntry entry in english)
        {
            string key = Assert.IsType<string>(entry.Key);
            string? translated = chinese.GetString(key);
            Assert.False(string.IsNullOrWhiteSpace(translated), key);
            Assert.Equal(Arguments(key), Arguments(translated));
        }
    }

    private static int[] Arguments(string value) =>
        Regex.Matches(value, @"(?<!\{)\{(\d+)(?:[,:][^}]+)?\}(?!\})")
            .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            .Distinct()
            .Order()
            .ToArray();
}
