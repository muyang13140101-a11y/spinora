// GPU Scene Backdrop Synthesizer for Spinora MainWindow:
// Samples exact XAML-captured AmbientBackdropGrid (when available) or faithful alpha-blended
// fallback stops + bokeh orbs, then composites live 60fps 3D DX12 StageTex + optional ModalDim & OverlaySnapTex.

cbuffer SceneComposeParams : register(b0)
{
    float2 WinSize;         // physical window size (px)
    float2 CoverSize;       // CoverTex size (px)
    float4 Stop1;           // RGB + unused
    float4 Stop2;           // RGB + unused
    float4 Stop3;           // RGB + unused
    float4 Orb1Color;       // RGB + alpha
    float4 Orb2Color;       // RGB + alpha
    float4 StageRect;       // x, y, w, h in physical window px
    float4 OverlayRect;     // x, y, w, h of modal/popover snapshot in physical window px
    float Mode;             // 0..3 = 3D stage + ambient, 4 = Unified Dynamic Cover
    float StageVisible;     // 1.0 = composite StageTex
    float ModalDim;         // e.g. 0.30 for #4C060914 modal dim
    float HasOverlaySnap;   // 1.0 = composite OverlaySnapTex over OverlayRect
    float HasAmbientSnap;   // 1.0 = sample exact XAML AmbientBackdropGrid texture
    float HasUnifiedTex;    // 1.0 = UnifiedTex is populated
    float2 ScenePad;
    float4 MotionVideoParams; // x = alpha (0..1), y = videoWidthFrac, z = videoAspect, w = featherStartRatio (0.68)
};

Texture2D CoverTex : register(t0);
Texture2D StageTex : register(t1);
Texture2D UnifiedTex : register(t2);
Texture2D OverlaySnapTex : register(t3);
Texture2D AmbientSnapTex : register(t4);
Texture2D MotionVideoTex : register(t5);
SamplerState LinearClamp : register(s0);

struct VSOut {
    float4 pos : SV_Position;
    float2 uv : TEXCOORD0;
};

VSOut VS(uint id : SV_VertexID)
{
    VSOut o;
    float2 uv = float2((id << 1) & 2, id & 2);
    o.uv = uv;
    o.pos = float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

float3 blendOrb(float3 dst, float2 px, float2 center, float radius, float4 col, float opacity)
{
    float dist = length(px - center) / max(radius, 1.0);
    float w = saturate(1.0 - dist);
    float a = saturate(w * (1.0 - 0.35 * dist) * col.a * opacity);
    return lerp(dst, col.rgb, a);
}

float4 PS(VSOut i) : SV_Target
{
    float2 uv = i.uv;
    float2 px = uv * WinSize;
    float3 col;

    // Compute procedural ambient gradient as exact fallback/underlay
    float2 dVec = WinSize;
    float diag = saturate(dot(px, dVec) / max(dot(dVec, dVec), 1.0));
    float3 fallbackCol;
    if (diag < 0.52) {
        fallbackCol = lerp(Stop1.rgb, Stop2.rgb, diag / 0.52);
    } else {
        fallbackCol = lerp(Stop2.rgb, Stop3.rgb, (diag - 0.52) / 0.48);
    }

    if (Mode >= 3.5 && HasUnifiedTex > 0.5) {
        float4 uni = UnifiedTex.SampleLevel(LinearClamp, uv, 0);
        col = uni.rgb + fallbackCol * saturate(1.0 - uni.a);

        // Live hardware-decoded Apple Music / TIDAL dynamic video stream composited across BOTH left cover AND right lyrics backdrop
        if (MotionVideoParams.x > 0.001 && MotionVideoParams.y > 0.001) {
            float vidWFrac = MotionVideoParams.y;
            float vidAspect = max(MotionVideoParams.z, 0.1);
            float hostAspect = (vidWFrac * WinSize.x) / max(WinSize.y, 1.0);
            float alphaLive = saturate(MotionVideoParams.x);

            // Sample soft blurred right-edge extension of the live motion video for the right lyrics zone
            float syBase = uv.y;
            if (hostAspect > vidAspect) {
                float scaleY = vidAspect / hostAspect;
                syBase = (syBase - 0.5) * scaleY + 0.5;
            }
            float3 rightEdge =
                MotionVideoTex.SampleLevel(LinearClamp, saturate(float2(0.95, syBase)), 0).rgb * 0.28 +
                MotionVideoTex.SampleLevel(LinearClamp, saturate(float2(0.88, syBase - 0.12)), 0).rgb * 0.18 +
                MotionVideoTex.SampleLevel(LinearClamp, saturate(float2(0.88, syBase + 0.12)), 0).rgb * 0.18 +
                MotionVideoTex.SampleLevel(LinearClamp, saturate(float2(0.96, syBase - 0.24)), 0).rgb * 0.18 +
                MotionVideoTex.SampleLevel(LinearClamp, saturate(float2(0.96, syBase + 0.24)), 0).rgb * 0.18;
            // Match MainWindow UpdateLiveMotionVideoSeamAndPalette gentle readability scrim on the right lyrics zone
            float rightScrim = lerp(0.14, 0.24, saturate((uv.x - vidWFrac) / max(1.0 - vidWFrac, 0.01)));
            float3 rightBackdrop = lerp(rightEdge, float3(6.0 / 255.0, 8.0 / 255.0, 16.0 / 255.0), rightScrim);

            if (uv.x < vidWFrac) {
                float2 vuv = float2(uv.x / vidWFrac, uv.y);
                if (hostAspect > vidAspect) {
                    float scaleY = vidAspect / hostAspect;
                    vuv.y = (vuv.y - 0.5) * scaleY + 0.5;
                } else {
                    float scaleX = hostAspect / vidAspect;
                    vuv.x = (vuv.x - 0.5) * scaleX + 0.5;
                }
                float3 vidRgb = MotionVideoTex.SampleLevel(LinearClamp, saturate(vuv), 0).rgb;
                float featherRatio = MotionVideoParams.w > 0.01 ? MotionVideoParams.w : 0.68;
                float featherStart = vidWFrac * featherRatio;
                float seamAlpha = 0.0;
                if (uv.x > featherStart) {
                    float t = saturate((uv.x - featherStart) / max(vidWFrac - featherStart, 0.0001));
                    seamAlpha = 0.5 * (1.0 - cos(3.14159265 * t));
                }
                float3 liveLeft = lerp(vidRgb, rightBackdrop, seamAlpha);
                col = lerp(col, liveLeft, alphaLive);
            } else {
                col = lerp(col, rightBackdrop, alphaLive);
            }
        }
    } else if (HasAmbientSnap > 0.5) {
        // Exact XAML-rendered AmbientBackdropGrid pixels (premultiplied over fallbackCol so alpha<1 is NEVER black!)
        float4 amb = AmbientSnapTex.SampleLevel(LinearClamp, uv, 0);
        col = amb.rgb + fallbackCol * saturate(1.0 - amb.a);
    } else {
        col = fallbackCol;

        // UniformToFill subtle ambient cover wash (Opacity = 0.16)
        if (CoverSize.x > 1.0 && CoverSize.y > 1.0) {
            float winAspect = WinSize.x / max(WinSize.y, 1.0);
            float covAspect = CoverSize.x / max(CoverSize.y, 1.0);
            float2 cuv = uv;
            if (winAspect > covAspect) {
                float scaleY = covAspect / winAspect;
                cuv.y = (uv.y - 0.5) * scaleY + 0.5;
            } else {
                float scaleX = winAspect / covAspect;
                cuv.x = (uv.x - 0.5) * scaleX + 0.5;
            }
            float4 covSample = CoverTex.SampleLevel(LinearClamp, saturate(cuv), 0);
            col = lerp(col, covSample.rgb, 0.16 * covSample.a);
        }

        // Standard Porter-Duff Over alpha-blended bokeh orbs (matching XAML Ellipse Opacity!)
        float scale = WinSize.y / 720.0;
        col = blendOrb(col, px, float2(190.0 * scale, 200.0 * scale), 270.0 * scale, Orb1Color, 0.42);
        col = blendOrb(col, px, float2(WinSize.x * 0.5 - 60.0 * scale, WinSize.y - 180.0 * scale), 290.0 * scale, Orb2Color, 0.40);
        col = blendOrb(col, px, float2(WinSize.x * 0.5 - 90.0 * scale, WinSize.y - 200.0 * scale), 80.0 * scale, float4(0.984, 0.749, 0.141, 0.60), 0.24);
        col = blendOrb(col, px, float2(WinSize.x * 0.5 - 20.0 * scale, WinSize.y - 245.0 * scale), 55.0 * scale, float4(0.220, 0.741, 0.973, 0.60), 0.22);
    }

    // Premultiplied 3D Carrier Stage (CD / Vinyl / Gramophone / Cassette)
    if (Mode < 3.5 && StageVisible > 0.5 && StageRect.z > 2.0 && StageRect.w > 2.0) {
        float2 suv = (px - StageRect.xy) / StageRect.zw;
        if (suv.x >= 0.0 && suv.x <= 1.0 && suv.y >= 0.0 && suv.y <= 1.0) {
            float4 st = StageTex.SampleLevel(LinearClamp, suv, 0);
            col = st.rgb + col * saturate(1.0 - st.a);
        }
    }

    // Optional modal dim veil (#4C060914)
    if (ModalDim > 0.001) {
        float3 veil = float3(6.0 / 255.0, 9.0 / 255.0, 20.0 / 255.0);
        col = lerp(col, veil, saturate(ModalDim));
    }

    // Optional Layer-1 Modal/Popover Snapshot (e.g. LyricsStudioLayer0 under DropdownMenuCard!)
    if (HasOverlaySnap > 0.5 && OverlayRect.z > 2.0 && OverlayRect.w > 2.0) {
        float2 ouv = (px - OverlayRect.xy) / OverlayRect.zw;
        if (ouv.x >= 0.0 && ouv.x <= 1.0 && ouv.y >= 0.0 && ouv.y <= 1.0) {
            float4 ov = OverlaySnapTex.SampleLevel(LinearClamp, ouv, 0);
            col = ov.rgb + col * saturate(1.0 - ov.a);
        }
    }

    return float4(saturate(col), 1.0);
}
