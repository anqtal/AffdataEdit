Shader "Hidden/AffdataEdit/Grid Menu Backdrop"
{
    Properties
    {
        [PerRendererData] _MainTex ("Tile Sprite", 2D) = "white" {}
        _BlurTex ("Frozen Blurred Screen", 2D) = "black" {}
        _FillWeight ("Fill Weight", Range(0, 1)) = 0.75
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            struct Attributes
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 screen : TEXCOORD1;
            };

            sampler2D _MainTex, _BlurTex;
            float _FillWeight;

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.color = input.color;
                output.uv = input.uv;
                output.screen = ComputeScreenPos(output.position);
                return output;
            }

            // The tile's themed fill is laid over the frozen blur at a fixed weight; the
            // sprite alpha keeps the rounded edge and the vertex alpha keeps the fades.
            float4 Frag(Varyings input) : SV_Target
            {
                float4 tile = tex2D(_MainTex, input.uv);
                float3 blurred = tex2D(_BlurTex, input.screen.xy / input.screen.w).rgb;
                return float4(lerp(blurred, tile.rgb * input.color.rgb, _FillWeight), tile.a * input.color.a);
            }
            ENDHLSL
        }
    }
}
