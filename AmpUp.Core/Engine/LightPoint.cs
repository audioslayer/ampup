namespace AmpUp.Core.Engine;

/// <summary>One dot of a light that can be painted dot by dot.</summary>
/// <param name="X">Place in the room effect, 0 = left, 1 = right.</param>
/// <param name="Y">Height in the room effect, 0 = bottom, 1 = top.</param>
/// <param name="ScreenX">The part of the screen it sits next to, 0 = left, 1 = right.</param>
/// <param name="ScreenY">The same from the top (0) to the bottom (1).</param>
public readonly record struct LightPoint(float X, float Y, float ScreenX, float ScreenY);
