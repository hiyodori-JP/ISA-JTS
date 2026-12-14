Shader "Custom/ScopeLens"
{
    // PIPスコープ用レンズ。HDRP。値の計算はPipScope(C#)が行い、ここは描画だけ。
    //   映像     : RenderTextureをそのまま貼る(動かさない。倍率はスコープカメラFOVで決まる)
    //   レティクル: _ReticleShift(UV)だけ映像に対してずれる = 実物の視差
    //   ケラレ   : _VigShift(明るい円の移動) と _VigScale(明るい円の大きさ = アイレリーフ)
    // 描画の順番: ポストプロセス(被写界深度ぼかし・露出・トーンマップ)の「あと」に描く(Queue = Transparent+700)。
    //   レンズの映像はスコープカメラがすでに仕上げたもので、手前のボケや露出の影響を受けない(レンズだけは、くっきり見える)。
    //   この描画先は、見えたままの色を書く。半透明の混ぜ方は、HDRP の「ポストプロセス後」用(アルファの欄は Zero / OneMinusSrcAlpha)。
    // _ExposureWeight は、ポストプロセス前に描く場合のための項目。このままなら 0 のまま。
    Properties
    {
        _MainTex ("Scope RenderTexture", 2D) = "black" {}
        _MaskRadius ("Mask Radius", Range(0.05, 0.5)) = 0.5
        _EdgeSoftness ("Edge Softness", Range(0.0, 0.1)) = 0.01
        _ReticleTex ("Reticle Texture (任意)", 2D) = "black" {}
        _UseReticleTex ("Use Reticle Texture", Float) = 0
        _ReticleScale ("Reticle Texture Scale", Float) = 1
        _ReticleBrightness ("Reticle Texture Brightness", Float) = 1
        _ReticleColor ("Reticle Color", Color) = (1, 0, 0, 1)
        _ReticleThickness ("Reticle Thickness", Range(0.001, 0.02)) = 0.003
        _ReticleDot ("Center Dot Radius", Range(0, 0.02)) = 0.004

        _Overscan ("Camera Overscan", Float) = 1.0
        _Brightness ("Overall Brightness", Range(0, 1.5)) = 0.8
        _EdgeDarkness ("Edge Darkness (周辺を暗くする強さ)", Range(0, 1)) = 0.5
        _EdgeStart ("Edge Darkness Start (マスク半径比)", Range(0, 1)) = 0.4
        _TubeShift ("Tube Rear Aperture Shift (UV)", Vector) = (0,0,0,0)
        _ImageShift ("Image Shift (UV)", Vector) = (0,0,0,0)
        _ReticleZoom ("Reticle Zoom (基準の視野 ÷ 今の視野)", Float) = 1
        _TubeColor ("Tube Interior / Shadow Color (筒の内側・影)", Color) = (0, 0, 0, 1)
        _ReticleShift ("Reticle Parallax Shift (UV)", Vector) = (0,0,0,0)
        _VigShift ("Vignette Center Shift (UV)", Vector) = (0,0,0,0)
        _VigScale ("Vignette Bright Radius Scale", Range(0.1, 1.5)) = 1.0
        _VignetteSoftness ("Vignette Softness", Range(0.01, 0.5)) = 0.2
        _VignetteStrength ("Vignette Strength", Range(0, 1)) = 1.0
        _VignetteColor ("Vignette Color (ケラレの色。筒の色とは別)", Color) = (0, 0, 0, 1)
        _ExposureWeight ("Exposure Weight (0=メインカメラの露出の影響を受けない)", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "RenderType"="Transparent" "Queue"="Transparent+700" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }

            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, Zero OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_ReticleTex);
            SAMPLER(sampler_ReticleTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _ReticleTex_ST;
                float _MaskRadius;
                float _EdgeSoftness;
                float4 _ReticleColor;
                float _UseReticleTex;
                float _ReticleScale;
                float _ReticleBrightness;
                float _ReticleThickness;
                float _ReticleDot;
                float _Overscan;
                float _Brightness;
                float _EdgeDarkness;
                float _EdgeStart;
                float4 _TubeShift;
                float4 _ImageShift;
                float _ReticleZoom;
                float4 _TubeColor;
                float4 _ReticleShift;
                float4 _VigShift;
                float _VigScale;
                float _VignetteSoftness;
                float _VignetteStrength;
                float4 _VignetteColor;
                float _ExposureWeight;
            CBUFFER_END

            struct appdata { float3 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                // HDRPは、カメラからの相対座標で描く(TransformObjectToWorld の結果は、カメラ相対)
                float3 positionRWS = TransformObjectToWorld(v.vertex);
                o.pos = TransformWorldToHClip(positionRWS);
                o.uv = v.uv;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 d = i.uv - 0.5;
                float r = length(d);

                float alpha = 1.0 - smoothstep(_MaskRadius - _EdgeSoftness, _MaskRadius, r);
                clip(alpha - 0.001);

                // ---- 筒の奥の開口(後ろの円) ----
                // 斜めから覗くと、筒の奥の円は手前の円に対してずれる(_TubeShift)。
                // 手前の円の中で、奥の円に入らない部分 = 筒の内壁が見える部分。
                float2 dRear = d - _TubeShift.xy;
                float rearDist = length(dRear);
                float inside = 1.0 - smoothstep(_MaskRadius - 0.006, _MaskRadius + 0.006, rearDist);

                // ============ 映像側(奥の円の内側) ============
                float2 dImg = d - _ImageShift.xy;   // 映像は、奥の円とは別に動かせる
                float2 imgUV = 0.5 + dImg / _Overscan;
                float3 img = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, saturate(imgUV)).rgb;

                // 全体を暗くする + 周辺を中心より暗くする(レティクルには掛けない)
                float edgeT = smoothstep(_EdgeStart * _MaskRadius, _MaskRadius, r);
                img *= _Brightness * (1.0 - edgeT * _EdgeDarkness);

                // レティクル: 映像と同じ座標(奥の円)に置く = 斜めから見ても映像に対して動かない
                // 映像に対して一定の大きさに保つ(目の距離で視野が変わっても、レティクルは映像と一緒に見える)
                // (レティクルの中心のずれも、映像に対する角度が変わらないよう、同じ比で動く)
                float2 rd = dImg / max(_ReticleZoom, 0.05) - _ReticleShift.xy;
                if (_UseReticleTex > 0.5)
                {
                    float2 ruv = 0.5 + rd / (2.0 * _MaskRadius * _ReticleScale);
                    if (all(ruv >= 0.0) && all(ruv <= 1.0))
                    {
                        float4 rt = SAMPLE_TEXTURE2D_LOD(_ReticleTex, sampler_ReticleTex, ruv, 0);
                        img = lerp(img, rt.rgb * _ReticleBrightness, rt.a);
                    }
                }
                else
                {
                    float rr = length(rd);
                    float cross = (abs(rd.x) < _ReticleThickness || abs(rd.y) < _ReticleThickness) ? 1.0 : 0.0;
                    float dotMask = rr < _ReticleDot ? 1.0 : 0.0;
                    float ret = saturate(cross * step(rr, _MaskRadius * 0.95) + dotMask);
                    img = lerp(img, _ReticleColor.rgb, ret * _ReticleColor.a);
                }

                // ============ 筒の内側(奥の円の外側) ============
                // 奥の円の縁に近いほど暗く(深い)、手前の縁に近いほど少し明るい(外光が入る)
                float depthT = saturate((rearDist - _MaskRadius) / (_MaskRadius * 0.9));
                float3 tube = _TubeColor.rgb * lerp(0.85, 1.25, depthT);

                // 筒(内壁)は、映像より奥に描く。ケラレは、その手前に、映像と筒の両方へ重ねる
                float3 col = lerp(tube, img, inside);

                // ケラレ: 目が寄った側の縁が暗くなる。色(_VignetteColor)は、筒の内側の色(_TubeColor)とは別
                float vigDist = length(d - _VigShift.xy);
                float brightR = _MaskRadius * _VigScale;
                float soft = _VignetteSoftness * _MaskRadius;
                // にじみは、明るい円の外側へだけ出す(内側へにじませると、正しい位置で覗いても、縁が最初から暗くなる)。
                // 目が合っていれば、brightR = レンズの縁なので、縁の内側は、まったく暗くならない
                float vig = smoothstep(brightR, brightR + soft * 2.0, vigDist);
                col = lerp(col, _VignetteColor.rgb, vig * _VignetteStrength);

                // HDRPの画面の色は、露出を掛けた値。_ExposureWeight=0 なら、露出を掛けず、見えたまま(スコープカメラ側で露出済み)を出す
                col *= lerp(1.0, GetCurrentExposureMultiplier(), _ExposureWeight);

                return float4(col, alpha);
            }
            ENDHLSL
        }
    }
}
