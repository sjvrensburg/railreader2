using Avalonia;
using Avalonia.Controls;

namespace RailReader2.Controls;

/// <summary>
/// Holds content that should take whatever height is left over inside a <see cref="ScrollViewer"/>.
/// A scroll viewer measures with unlimited height, where a uniformly stretched image asks for its full
/// height at that width and forces scrolling. This asks for only <see cref="Layoutable.MinHeight"/>
/// there, and the content is still arranged into all the space it is given.
/// </summary>
public sealed class FillRemaining : Decorator
{
    protected override Size MeasureOverride(Size availableSize)
        => base.MeasureOverride(double.IsInfinity(availableSize.Height)
            ? availableSize.WithHeight(MinHeight)
            : availableSize);
}
