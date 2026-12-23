// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using Microsoft.UI.Xaml.Markup;

namespace FurinaChronicle.Windows.Localization;

[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed class TextExtension : MarkupExtension
{
    public string Value { get; set; } = "";

    protected override object ProvideValue() => AppLanguage.Text(Value);
}
