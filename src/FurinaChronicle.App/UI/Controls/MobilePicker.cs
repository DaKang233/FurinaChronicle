// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.App.UI.Controls;

public sealed class MobilePicker : Picker
{
#if ANDROID
    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (Handler?.PlatformView is not Android.Widget.TextView input || input.Context is not { } context) return;
        input.SetSingleLine(false);
        input.SetMaxLines(2);
        input.SetHorizontallyScrolling(false);
        input.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        using var background = new Android.Util.TypedValue();
        if (context.Theme?.ResolveAttribute(Android.Resource.Attribute.SelectableItemBackground, background, true) == true)
            input.SetBackgroundResource(background.ResourceId);
        int gap = (int)Math.Ceiling(4 * (context.Resources?.DisplayMetrics?.Density ?? 1));
        input.SetPaddingRelative(0, gap, 0, gap);
        input.CompoundDrawablePadding = gap;
        input.SetCompoundDrawablesRelativeWithIntrinsicBounds(null, null, context.GetDrawable(Resource.Drawable.mobile_picker_arrow), null);
    }
#endif
}
