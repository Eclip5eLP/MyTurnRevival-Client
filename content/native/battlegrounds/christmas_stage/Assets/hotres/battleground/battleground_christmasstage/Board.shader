// A painted board: the picture as it is, without lighting, see-through where it is under half opaque. _Color is what the battle tweens to black during skills
// (FightSkillPerformPlayer.BattlegroundFadeOut). Drawn as geometry, before the sprites. The raised props' material does not
// write depth (_ZWrite 0), so they never cut a sprite or an effect off; StageBoards sets the order they are drawn in.
Shader "Revival/Board"
{
    Properties
    {
        _MainTex ("Picture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _ZWrite ("Writes depth", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            ZWrite [_ZWrite]
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 picture = tex2D(_MainTex, i.uv);
                clip(picture.a - 0.5);
                return fixed4(picture.rgb * _Color.rgb, 1);
            }
            ENDCG
        }
    }
}
