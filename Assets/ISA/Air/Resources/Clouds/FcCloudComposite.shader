// 自前の雲を画面に重ねる(0: 深度を雲の解像度へ縮める、1: 重ねる。地面の雲の影もここで)
Shader "Hidden/ISA/FcCloudComposite"
{
    HLSLINCLUDE
    #pragma target 4.5
    #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RenderPass/CustomPass/CustomPassCommon.hlsl"

    TEXTURE2D_X(_FcSceneDepth);
    TEXTURE2D(_FcCloudTex);
    TEXTURE2D(_FcCloudDepthTex);
    TEXTURE2D(_FcShadowTex);
    float4 _FcCamAbs, _FcCamRight, _FcCamUp, _FcCamFwd;
    float4 _FcTraceSize, _FcMaxDist, _FcSunDir;
    float4 _FcShadowCenter, _FcShadowRight, _FcShadowUp;
    float4 _FcGround;   // x 地面の影の濃さ

    float AltitudeOf(float3 v)
    {
        float R = _FcCamAbs.w;
        float y = _FcCamAbs.y + v.y;
        float hx = v.x * v.x + v.z * v.z;
        return (hx + y * (2 * R + y)) / (sqrt(hx + (R + y) * (R + y)) + R);
    }

    float4 FragDepth(Varyings input) : SV_Target
    {
        float2 full = (floor(input.positionCS.xy) + 0.5) * _FcTraceSize.zw * _ScreenSize.xy;
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
        uint2 p = min((uint2)full, (uint2)_ScreenSize.xy - 1);
        return LOAD_TEXTURE2D_X(_FcSceneDepth, p).r;
    }

    float4 FragComposite(Varyings input) : SV_Target
    {
        float2 pos = input.positionCS.xy;
        float2 uv = pos * _ScreenSize.zw;
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
        float raw = LOAD_TEXTURE2D_X(_FcSceneDepth, (uint2)pos).r;
        float2 ndc = uv * 2 - 1;
        float3 dir = normalize(_FcCamFwd.xyz + ndc.x * _FcCamRight.xyz + ndc.y * _FcCamUp.xyz);
        bool sky = raw <= 1e-7;
        float sceneDist = sky ? 1e12 : LinearEyeDepth(raw, _ZBufferParams) / max(1e-4, dot(dir, _FcCamFwd.xyz));

        // 雲の解像度から 4 つ取り、景色より奥の雲は使わない
        float2 tp = uv * _FcTraceSize.xy - 0.5;
        float2 f = frac(tp);
        int2 b = (int2)floor(tp);
        float4 sum = 0; float wsum = 0;
        [unroll] for (int k = 0; k < 4; k++)
        {
            int2 o = int2(k & 1, k >> 1);
            int2 q = clamp(b + o, 0, (int2)_FcTraceSize.xy - 1);
            float w = (o.x ? f.x : 1 - f.x) * (o.y ? f.y : 1 - f.y) + 1e-4;
            float cd = LOAD_TEXTURE2D(_FcCloudDepthTex, q).r;
            float4 c = LOAD_TEXTURE2D(_FcCloudTex, q);
            if (cd > sceneDist * 1.02 + 50 && c.a < 0.999) w *= 1e-3;
            sum += c * w; wsum += w;
        }
        float4 c = sum / wsum;

        // 地面に落ちる雲の影
        float shade = 1;
        if (!sky)
        {
            float3 v = dir * sceneDist;
            float3 pa = float3(_FcCamAbs.x + v.x, AltitudeOf(v), _FcCamAbs.z + v.z);
            float3 rel = pa - float3(_FcShadowCenter.x, 0, _FcShadowCenter.z);
            float2 suv = float2(dot(rel, _FcShadowRight.xyz), dot(rel, _FcShadowUp.xyz)) / _FcShadowCenter.w + 0.5;
            if (all(suv > 0) && all(suv < 1))
            {
                float4 tb = SAMPLE_TEXTURE2D_LOD(_FcShadowTex, s_linear_clamp_sampler, suv, 0);
                float t = tb.x * tb.y * tb.z * tb.w;
                float edge = saturate(min(min(suv.x, suv.y), min(1 - suv.x, 1 - suv.y)) * 10);
                shade = lerp(1, t, _FcGround.x * edge);
            }
        }
        float3 L = c.rgb * _FcMaxDist.w * GetCurrentExposureMultiplier();
        return float4(L, saturate(c.a) * shade);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" }
        Pass
        {
            Name "Depth"
            ZWrite Off ZTest Always Blend Off Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDepth
            ENDHLSL
        }
        Pass
        {
            Name "Composite"
            ZWrite Off ZTest Always Cull Off
            Blend One SrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragComposite
            ENDHLSL
        }
    }
    Fallback Off
}
