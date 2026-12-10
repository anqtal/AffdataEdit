#ifndef AFFDATA_HUD_DISSOLVE_INCLUDED
#define AFFDATA_HUD_DISSOLVE_INCLUDED
float _HudDissolve;

half4 ApplyHudDissolve(half4 color, float2 pixel, half4 rim)
{
    if (_HudDissolve <= 0) return color;
    if (_HudDissolve >= 1 || color.a <= 0.001) return 0;
    float2 screen = pixel / _ScreenParams.xy;
#if UNITY_UV_STARTS_AT_TOP
    screen.y = 1 - screen.y;
#endif
    if (_ProjectionParams.x < 0) screen.y = 1 - screen.y;
    float y = screen.y;
    float edge = lerp(-1.0, 1.0, _HudDissolve) + 2*y - 1
        + 0.025 * (sin(50*y) + sin(70*y));
    float d = edge - screen.x;
    if (d <= 0) return color;
    if (d >= 0.05) return 0;
    half glow = 1 - pow(saturate(abs(d - 0.025) / 0.025), 0.65);
    return d < 0.025 ? lerp(color, rim, glow) : rim * glow;
}

// Convert straight-alpha sprites to the same working space as the text and HUD filters.
half4 ApplyHudDissolveSprite(half4 color, float2 pixel)
{
    if (_HudDissolve <= 0) return color;
    color.rgb *= color.a;
    color = ApplyHudDissolve(color, pixel, half4(1, 1, 1, 1));
    if (color.a > 0) color.rgb /= color.a;
    return color;
}
#endif
