Shader "Gameplay/LongNoteParticle"
{
	Properties
	{
		_MainTex ("Texture", 2D) = "white" {}
		_Alpha ("Alpha", Range(0,1)) = 1
		[HideInInspector] _SourceFactor ("Source blend factor", Float) = 5
	}
	SubShader
	{
		Tags { "IgnoreProjector" = "True" "Queue" = "Overlay" }

		Blend [_SourceFactor] One
		ZWrite Off
		ZTest Always

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile_local _ ARC_ADDITIVE

			#include "UnityCG.cginc"

			struct appdata
			{
				float4 vertex : POSITION;
				float2 uv : TEXCOORD0;
				fixed4 color : COLOR;
			};

			struct v2f
			{
				float4 vertex : SV_POSITION;
				fixed4 color : COLOR;
				float2 uv : TEXCOORD0;
			};

			sampler2D _MainTex;
			float4 _MainTex_ST;
			
			uniform float _Alpha;

			v2f vert (appdata v)
			{
				v2f o;
				o.vertex = UnityObjectToClipPos(v.vertex);
				o.uv = TRANSFORM_TEX(v.uv, _MainTex);
				o.color.rgb = v.color.rgb * v.color.a;
				o.color.a = v.color.a * _Alpha;
				#ifdef ARC_ADDITIVE
				// Fold the source blend factor into the constant billboard color.
				o.color *= o.color.a;
				#endif
				return o;
			}
			
			fixed4 frag (v2f i) : SV_Target
			{
				fixed4 texel = tex2D(_MainTex, i.uv);
				#ifdef ARC_ADDITIVE
				if (texel.a == 0) discard;
				return fixed4(texel.rgb, 1) * (texel.a * texel.a) * i.color;
				#else
				texel.rgb *= texel.a;
				return texel * i.color;
				#endif
			}
			ENDCG
		}
	}
}
