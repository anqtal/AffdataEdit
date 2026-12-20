// Preserve the source HUD alpha/shape while mapping its grayscale artwork to editor colors.
Shader "AffdataEdit/UI/Hud Palette"
{
    Properties
    {
        [HideInInspector] _HudDissolve ("HUD dissolve", Float) = 0
        [PerRendererData] _MainTex ("HUD Artwork", 2D) = "white" {}
        [HideInInspector] _LabelMasks ("Label masks", 2D) = "black" {}
        [HideInInspector] _Transport ("0 Score, 1 Play, 2 Pause", Float) = 0
        _SurfaceColor ("Surface", Color) = (0.13,0.13,0.13,1)
        _RaisedColor ("Raised Surface", Color) = (0.19,0.19,0.19,1)
        _BorderColor ("Border", Color) = (0.31,0.31,0.31,1)
        _TextColor ("Text", Color) = (0.93,0.93,0.93,1)
        _ClipRect ("Clip Rect", Vector) = (-32767,-32767,32767,32767)
        _MaskSoftnessX ("Mask SoftnessX", Float) = 0
        _MaskSoftnessY ("Mask SoftnessY", Float) = 0
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _CullMode ("Cull Mode", Float) = 0
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull [_CullMode]
        ZWrite Off
        Lighting Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile __ UNITY_UI_CLIP_RECT
            #pragma multi_compile __ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "Assets/Resources/HudDissolve.cginc"
            #include "UnityUI.cginc"

            struct VertexInput
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct FragmentInput
            {
                UNITY_VERTEX_OUTPUT_STEREO
                float4 vertex : SV_POSITION;
                fixed4 face : COLOR;
                
                float2 uv : TEXCOORD0;
                float4 mask : TEXCOORD1;
            };

            sampler2D _MainTex, _LabelMasks;
            float _Transport;
            fixed4 _SurfaceColor, _RaisedColor, _BorderColor, _TextColor;
            float4 _ClipRect;
            float _MaskSoftnessX, _MaskSoftnessY;
            float _UIMaskSoftnessX, _UIMaskSoftnessY;
            int _UIVertexColorAlwaysGammaSpace;

            FragmentInput Vert(VertexInput input)
            {
                FragmentInput output;
                UNITY_INITIALIZE_OUTPUT(FragmentInput, output);
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                // Keep the original geometry and alpha mask.
                output.vertex = UnityObjectToClipPos(input.vertex);
                if (_UIVertexColorAlwaysGammaSpace && !IsGammaSpace())
                    input.color.rgb = UIGammaToLinear(input.color.rgb);
                output.face = input.color;
                output.uv = input.uv;

                float2 pixelSize = output.vertex.w
                    / abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy));
                float4 rect = clamp(_ClipRect, -2e10, 2e10);
                float2 softness = float2(max(_UIMaskSoftnessX, _MaskSoftnessX),
                    max(_UIMaskSoftnessY, _MaskSoftnessY));
                output.mask = float4(input.vertex.xy * 2 - rect.xy - rect.zw,
                    0.25 / (0.25 * softness + pixelSize));
                return output;
            }

            // Signed distances in the 356 x 140 button's design coordinates.
            float TransportDistance(float2 q, bool pause)
            {
                const float radius = 1.9;
                const float halfHeight = 20.38;
                if (pause)
                {
                    float2 d = abs(float2(abs(q.x) - 8.06, q.y)) - float2(4.59, halfHeight) + radius;
                    return length(max(d, 0)) + min(max(d.x, d.y), 0) - radius;
                }

                // Round all three corners of an equilateral PLAY triangle while
                // keeping its outer height equal to the PAUSE bars.
                float h = halfHeight - radius;
                float w = h * .8660254;
                q.y = abs(q.y);
                float2 tip = q - float2(w, 0);
                float2 back = float2(-w - q.x, q.y - h);
                if (back.x > 0) return length(float2(back.x, max(back.y, 0))) - radius;
                if (dot(tip, float2(-.8660254, .5)) < 0) return length(tip) - radius;
                return max(back.x, dot(tip, float2(.5, .8660254))) - radius;
            }

            // Three Kazesawa Semibold labels, each 72 x 26. Red stores the
            // glyph coverage and green the expanded, round-joined outline.
            fixed4 HudArtwork(float2 uv, out float3 icon)
            {
                icon = 0;
                bool button = _Transport > .5;
                bool pause = _Transport > 1.5;
                float2 size = button ? float2(356, 140) : float2(616, 314);
                float2 p = float2(uv.x, 1 - uv.y) * size;
                float2 label = p - (button ? float2(248, 31) : float2(153, 28));
                fixed4 artwork = tex2D(_MainTex, uv);
                if (abs(label.x) < 35 && abs(label.y) < 12)
                {
                    float2 cell = label + float2(36, 13 + 26 * _Transport);
                    float2 mask = tex2D(_LabelMasks, float2(cell.x / 72, 1 - cell.y / 78)).rg;
                    artwork = tex2D(_MainTex, float2((button ? 208 : 113) / size.x, uv.y));
                    icon = float3(.24 * mask.g, mask.r, 1);
                }
                else if (button && abs(label.x) < 27 && p.y > 45 && p.y < 101)
                {
                    // Replace the baked symbol with its own plate, including the pressed state.
                    artwork = tex2D(_MainTex, float2(.5, .5));
                    float2 q = p - float2(pause ? 245.0 : 248.0, 72);
                    float edge = TransportDistance(q, pause);
                    float shadow = TransportDistance(q - float2(5, 5), pause);
                    icon.x = .22 * (1 - smoothstep(-1.5, 1.5, shadow));
                    icon.y = .84 * saturate(.5 - edge / max(fwidth(edge), .001));
                }
                return artwork;
            }

            fixed4 Frag(FragmentInput input) : SV_Target
            {
                float3 icon;
                fixed4 coverage = HudArtwork(input.uv, icon);
                half shade = IsGammaSpace() ? coverage.r : LinearToGammaSpace(coverage.rgb).r;
                fixed4 color = lerp(_SurfaceColor, _RaisedColor, saturate((shade - 0.0941) / 0.0432));
                color = lerp(color, _BorderColor, saturate((shade - 0.1373) / 0.1764));
                color = lerp(color, _TextColor, saturate((shade - 0.3137) / 0.4902));
                color.a *= coverage.a;
                // Composite after palette mapping so it cannot clip the soft shadow
                // or turn the antialiased edges into solid white.
                if (icon.x + icon.y > 0)
                {
                    half plate = color.a * (1 - icon.x) * (1 - icon.y);
                    color.a = plate + icon.x * (1 - icon.y) + icon.y;
                    color.rgb = (plate * color.rgb + icon.y * lerp(_TextColor.rgb, 1, icon.z)) / color.a;
                }
                color = ApplyHudDissolveSprite(color, input.vertex.xy) * input.face;
                color.rgb *= color.a;
                #if UNITY_UI_CLIP_RECT
                half2 mask = saturate((_ClipRect.zw - _ClipRect.xy - abs(input.mask.xy)) * input.mask.zw);
                color *= mask.x * mask.y;
                #endif
                #if UNITY_UI_ALPHACLIP
                clip(color.a - 0.001);
                #endif
                return color;
            }
            ENDCG
        }
    }
}
