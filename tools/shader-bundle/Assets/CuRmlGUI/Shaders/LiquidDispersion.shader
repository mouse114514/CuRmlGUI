Shader "CuRmlGUI/LiquidDispersion"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        // 与内置 UI/Default 同队列/混合：GpuGlassLayer 用 GL.DrawMeshNow（立即模式，
        // 绕过 SRP）执行本 pass，所以在游戏（URP）里同样可靠渲染。
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "PreviewType"="Plane" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            fixed4 _Color;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv  : TEXCOORD0;   // 中性（绿）通道采样坐标
                float2 uvR : TEXCOORD1;   // 红通道采样坐标（色散偏移 ×1.105）
                float2 uvB : TEXCOORD2;   // 蓝通道采样坐标（色散偏移 ×0.895）
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv  : TEXCOORD0;
                float2 uvR : TEXCOORD1;
                float2 uvB : TEXCOORD2;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv  = v.uv;
                o.uvR = v.uvR;
                o.uvB = v.uvB;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // 三通道各自按折射偏移采样：R 用 uvR、G 用中性 uv、B 用 uvB。
                // 边缘三路位移不同（R 比 G 多推 1.105 倍、B 收 0.895 倍）→ 一圈彩边（色散）。
                // 用 tex2D（与 UI/Default 相同）保持与现有中性渲染一致的色彩行为。
                float3 col;
                col.r = tex2D(_MainTex, i.uvR).r;
                col.g = tex2D(_MainTex, i.uv).g;
                col.b = tex2D(_MainTex, i.uvB).b;
                return fixed4(col, _Color.a);
            }
            ENDCG
        }
    }
    Fallback Off
}
