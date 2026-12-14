// ISA: カメラ映像を画面に写す。映像のアルファは使わず、_Alpha の濃さで重ねる(HDRP の映像はアルファ 0 のことがある)
Shader "Hidden/ISA/FcPicture"
{
    Properties { _MainTex ("Picture", 2D) = "black" {} _Alpha ("Alpha", Float) = 1 }
    SubShader
    {
        Pass
        {
            ZTest Always Cull Off ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Alpha;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_img v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }
            fixed4 frag(v2f i) : SV_Target { return fixed4(tex2D(_MainTex, i.uv).rgb, _Alpha); }
            ENDCG
        }
    }
}
