#ifndef AFFDATA_HUD_DISSOLVE_INCLUDED
#define AFFDATA_HUD_DISSOLVE_INCLUDED
float _HudDissolve;

half4 ApplyHudDissolve(half4 color, float2 pixel, bool premultiplied)
{
    if (_HudDissolve <= 0) return color;
    float2 screen = pixel / _ScreenParams.xy;
#if UNITY_UV_STARTS_AT_TOP
    screen.y = 1 - screen.y;
#endif
    if (_ProjectionParams.x < 0) screen.y = 1 - screen.y;
    float y = screen.y;
    float edge = lerp(-1.05, 2.10, _HudDissolve) + 2*y - 1
        + 0.025 * (sin(50*y) + sin(70*y));
    float d = edge - screen.x;
    if (d <= 0) return color;
    if (d >= 0.05) return 0;
    half glow = 1 - pow(saturate(abs(d - 0.025) / 0.025), 0.65);
    half white = premultiplied ? color.a : 1;
    if (d < 0.025) color.rgb = lerp(color.rgb, white.xxx, glow);
    else
    {
        color.rgb = white.xxx * (premultiplied ? glow : 1);
        color.a *= glow;
    }
    return color;
}
#endif
