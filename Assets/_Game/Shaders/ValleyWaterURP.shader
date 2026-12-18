Shader "JetCombat/ValleyWaterURP"
{
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.14, 0.45, 0.48, 0.82)
        _DeepColor ("Deep Color", Color) = (0.04, 0.16, 0.24, 0.94)
        _FoamColor ("Foam Color", Color) = (0.90, 0.95, 0.98, 0.90)
        _FlowSpeed ("Flow Speed", Vector) = (0.05, 0.28, 0, 0)
        _WaveScale ("Wave Scale", Float) = 0.08
        _FresnelPower ("Fresnel Power", Range(1, 8)) = 4.0
        _SpecPower ("Specular Power", Range(8, 256)) = 96.0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float fogCoord : TEXCOORD2;
                float4 color : COLOR;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _FoamColor;
                float4 _FlowSpeed;
                float _WaveScale;
                float _FresnelPower;
                float _SpecPower;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionHCS = TransformWorldToHClip(OUT.positionWS);
                OUT.uv = IN.uv;
                OUT.fogCoord = ComputeFogFactor(OUT.positionHCS.z);
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.positionWS.xz * _WaveScale;
                float t = _Time.y;
                float2 uv1 = p + _FlowSpeed.xy * t;
                float2 uv2 = p * 1.7 - _FlowSpeed.xy * (t * 0.7);

                float w1 = sin(uv1.x * 6.28 + cos(uv1.y * 4.1));
                float w2 = cos(uv2.y * 7.5 + sin(uv2.x * 5.3));
                float3 n = normalize(float3((w1 - w2) * 0.14, 1.0, (w1 + w2) * 0.14));

                float3 viewDir = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float fresnel = pow(saturate(1.0 - dot(viewDir, n)), _FresnelPower);

                Light mainLight = GetMainLight();
                float3 halfVec = normalize(mainLight.direction + viewDir);
                float spec = pow(saturate(dot(n, halfVec)), _SpecPower);

                half3 skyRefl = half3(0.48, 0.68, 0.90);
                half3 waterCol = lerp(_DeepColor.rgb, _ShallowColor.rgb, saturate(IN.color.r));
                waterCol = lerp(waterCol, skyRefl, fresnel * 0.72);
                waterCol += mainLight.color * spec * 1.3;

                // Edge / crest foam
                float edgeMask = saturate(1.0 - IN.color.a);
                float foamWave = smoothstep(0.35, 0.75, w1 * 0.5 + 0.5);
                half foam = saturate(edgeMask * 1.4 + foamWave * edgeMask * 0.6);
                waterCol = lerp(waterCol, _FoamColor.rgb, foam * 0.75);

                half alpha = lerp(_DeepColor.a, _ShallowColor.a, saturate(IN.color.r));
                alpha = max(alpha, foam * 0.85);

                waterCol = MixFog(waterCol, IN.fogCoord);
                return half4(waterCol, alpha);
            }
            ENDHLSL
        }
    }
}
