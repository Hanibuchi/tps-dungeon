// 召喚した味方のモブにまとわせる青い霊気。元の素材の上に重ねる（Renderer の素材の最後に 1 枚足す）。
// 縁（視線に対して寝ている面）ほど強く青く光り（フレネル）、中はうっすら青む。上へ流れる縞でゆらぎ、全体がゆっくり明滅する。
// 加算で重ね、深度は書かない（元の素材が書いた深度で奥の面は隠れる）。
// 値は素材（Resources/SummonAura.mat）のインスペクタで変えればその場で反映される。
Shader "TpsDungeon/SummonAura"
{
    Properties
    {
        [HDR] _RimColor("縁の光の色", Color) = (0.35, 0.75, 1.6, 1)
        _RimPower("縁の光の鋭さ（大きいほど縁だけ光る）", Range(0.5, 8)) = 2.2
        [HDR] _FillColor("中の色（加算）", Color) = (0.04, 0.12, 0.3, 1)
        _BandScale("縞の細かさ（1 m あたり）", Float) = 5
        _BandSpeed("縞が上へ流れる速さ (m/秒)", Float) = 0.6
        _BandStrength("縞の強さ", Range(0, 1)) = 0.35
        _PulseSpeed("明滅の速さ（1 秒あたり）", Float) = 0.8
        _PulseStrength("明滅の強さ", Range(0, 1)) = 0.25
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Aura"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _RimColor;
                float _RimPower;
                half4 _FillColor;
                float _BandScale;
                float _BandSpeed;
                float _BandStrength;
                float _PulseSpeed;
                float _PulseStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 normal = normalize(input.normalWS);
                float3 view = normalize(GetWorldSpaceViewDir(input.positionWS));
                float rim = pow(1.0 - saturate(abs(dot(normal, view))), _RimPower);

                float band = 0.5 + 0.5 * sin((input.positionWS.y - _Time.y * _BandSpeed) * _BandScale * 6.2831853);
                float wave = lerp(1.0, band, _BandStrength);
                float pulse = 1.0 + _PulseStrength * sin(_Time.y * _PulseSpeed * 6.2831853);

                half3 color = (_RimColor.rgb * rim + _FillColor.rgb) * wave * pulse;
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
