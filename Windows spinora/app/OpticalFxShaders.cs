using ComputeSharp;
using ComputeSharp.D2D1;

namespace SpinoraNative;

/// <summary>
/// 1. 极光幕布舞 — HLSL GPU 多层谐波流体极光着色器 (D2D1 PixelShader 5.0)
/// </summary>
[D2DInputCount(0)]
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
internal readonly partial struct AuroraCurtainShader(
    float width,
    float height,
    float omega,
    float intensity,
    float zoneCenterY,
    float zoneHalfH,
    int colorMode) : ID2D1PixelShader
{
    public float4 Execute()
    {
        float2 pos = D2D.GetScenePosition().XY;
        float2 uv = new float2(pos.X / Hlsl.Max(width, 1.0f), pos.Y / Hlsl.Max(height, 1.0f));

        float distY = Hlsl.Abs(uv.Y - zoneCenterY) / Hlsl.Max(zoneHalfH, 0.22f);
        float envY = Hlsl.Exp(-distY * distY * 1.15f);

        // Sweeping multi-ribbon domain-warped borealis folds
        float fold1 = Hlsl.Sin(uv.X * 5.2f + omega + Hlsl.Sin(uv.Y * 3.5f - omega) * 1.25f);
        float fold2 = Hlsl.Sin(uv.X * 10.8f - omega * 2.0f + fold1 * 1.35f);
        float fold3 = Hlsl.Cos(uv.X * 18.5f + omega + fold2 * 0.85f);

        float ribbon = Hlsl.Saturate(0.48f + 0.36f * fold1 + 0.26f * fold2 + 0.18f * fold3);
        ribbon = Hlsl.Pow(ribbon, 1.75f);

        // Crisp vertical shimmering aurora rays
        float rays = 0.55f + 0.45f * Hlsl.Pow(0.5f + 0.5f * Hlsl.Sin(uv.X * 52.0f + fold1 * 3.4f + omega * 2.0f), 1.6f);
        float bottomEdge = Hlsl.SmoothStep(zoneCenterY + zoneHalfH * 0.85f, zoneCenterY - zoneHalfH * 0.1f, uv.Y);
        float topFade = Hlsl.SmoothStep(zoneCenterY - zoneHalfH * 1.35f, zoneCenterY - zoneHalfH * 0.15f, uv.Y);

        float energy = ribbon * rays * (0.40f * envY + 0.60f * bottomEdge * topFade) * intensity;

        float3 c1;
        float3 c2;
        float3 cCrown;
        if (colorMode == 1)
        {
            c1 = new float3(0.98f, 0.34f, 0.76f);
            c2 = new float3(0.46f, 0.30f, 1.00f);
            cCrown = new float3(0.32f, 0.86f, 1.00f);
        }
        else if (colorMode == 2)
        {
            c1 = new float3(0.18f, 0.96f, 0.72f);
            c2 = new float3(1.00f, 0.72f, 0.28f);
            cCrown = new float3(0.96f, 0.42f, 0.58f);
        }
        else
        {
            c1 = new float3(0.14f, 0.98f, 0.68f);
            c2 = new float3(0.20f, 0.74f, 1.00f);
            cCrown = new float3(0.68f, 0.32f, 0.98f);
        }

        float mixT = Hlsl.Saturate(0.5f + 0.5f * Hlsl.Sin(uv.X * 4.5f + fold2 + omega));
        float3 col = Hlsl.Lerp(c1, c2, mixT);
        float crown = Hlsl.Saturate((zoneCenterY - uv.Y) / Hlsl.Max(zoneHalfH, 0.22f));
        col = Hlsl.Lerp(col, cCrown, crown * 0.52f);

        float alpha = Hlsl.Clamp(energy * 0.88f, 0.0f, 0.84f);
        return new float4(col * alpha, alpha);
    }
}

/// <summary>
/// 2. 水波流动影 — HLSL GPU 光学水波焦散 (Caustics) 着色器
/// </summary>
[D2DInputCount(0)]
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
internal readonly partial struct LiquidCausticsShader(
    float width,
    float height,
    float omega,
    float densityScale,
    float intensity,
    float3 tintRgb) : ID2D1PixelShader
{
    public float4 Execute()
    {
        float2 pos = D2D.GetScenePosition().XY;
        float minS = Hlsl.Max(Hlsl.Min(width, height), 1.0f);
        float2 uv = (pos - 0.5f * new float2(width, height)) / minS;
        float2 p = uv * (4.4f * densityScale);

        float2 iter = p;
        float c = 0.0f;
        float inten = 0.062f;

        for (int i = 0; i < 4; i++)
        {
            float fi = (float)(i + 1);
            float t = omega * ((i & 1) == 0 ? 1.0f : -1.0f) + fi * 1.45f;
            float2 q = iter + new float2(
                Hlsl.Cos(t - iter.X) + Hlsl.Sin(t + iter.Y),
                Hlsl.Sin(t - iter.Y) + Hlsl.Cos(t + iter.X));
            float denom = Hlsl.Max(Hlsl.Length(new float2(
                p.X / Hlsl.Max(Hlsl.Abs(Hlsl.Sin(q.X + omega)) + 0.065f, 0.065f),
                p.Y / Hlsl.Max(Hlsl.Abs(Hlsl.Cos(q.Y - omega)) + 0.065f, 0.065f))), 0.12f);
            c += 1.0f / denom;
            iter = q * 1.15f;
        }

        c *= inten;
        float filament = Hlsl.Pow(Hlsl.Saturate(1.22f - c), 3.6f);
        float bloom = Hlsl.Pow(Hlsl.Saturate(1.06f - c * 0.72f), 1.7f) * 0.34f;
        float lum = (filament * 1.15f + bloom) * intensity;

        float3 col = Hlsl.Lerp(tintRgb, new float3(0.95f, 0.99f, 1.0f), Hlsl.Saturate(filament * 0.85f));
        float alpha = Hlsl.Clamp(lum * 0.74f, 0.0f, 0.82f);
        return new float4(col * alpha, alpha);
    }
}

/// <summary>
/// 3. 胶片暖漏光 — HLSL GPU 35mm 暗房 Halation 与扫动漏光着色器
/// </summary>
[D2DInputCount(0)]
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
internal readonly partial struct FilmLeakHalationShader(
    float width,
    float height,
    float omega,
    float intensity,
    int colorScheme) : ID2D1PixelShader
{
    public float4 Execute()
    {
        float2 pos = D2D.GetScenePosition().XY;
        float2 uv = new float2(pos.X / Hlsl.Max(width, 1.0f), pos.Y / Hlsl.Max(height, 1.0f));

        // Sweeping organic edge light-burn + moving vertical film burn wedge
        float2 c1 = new float2(0.06f + 0.14f * Hlsl.Sin(omega), 0.25f + 0.22f * Hlsl.Cos(omega));
        float2 c2 = new float2(0.94f + 0.08f * Hlsl.Cos(omega), 0.74f + 0.20f * Hlsl.Sin(omega));
        float sweepX = 0.5f + 0.42f * Hlsl.Sin(omega + uv.Y * 0.8f);
        float streak = Hlsl.Exp(-Hlsl.Pow((uv.X - sweepX) * 5.2f, 2.0f)) * (0.45f + 0.55f * Hlsl.Sin(uv.Y * 3.14159f));

        float d1 = Hlsl.Length((uv - c1) * new float2(1.05f, 0.52f));
        float d2 = Hlsl.Length((uv - c2) * new float2(1.10f, 0.55f));
        float g1 = Hlsl.Exp(-d1 * d1 * 4.4f);
        float g2 = Hlsl.Exp(-d2 * d2 * 5.0f);

        float band = 0.82f + 0.18f * Hlsl.Sin(uv.Y * 16.0f + omega * 2.0f + uv.X * 5.0f);

        float3 warm1;
        float3 warm2;
        float3 warm3;
        if (colorScheme == 1)
        {
            warm1 = new float3(1.00f, 0.46f, 0.12f);
            warm2 = new float3(0.12f, 0.82f, 0.90f);
            warm3 = new float3(1.00f, 0.80f, 0.36f);
        }
        else if (colorScheme == 2)
        {
            warm1 = new float3(1.00f, 0.22f, 0.56f);
            warm2 = new float3(0.60f, 0.26f, 1.00f);
            warm3 = new float3(1.00f, 0.62f, 0.24f);
        }
        else
        {
            warm1 = new float3(1.00f, 0.30f, 0.08f);
            warm2 = new float3(1.00f, 0.68f, 0.18f);
            warm3 = new float3(0.98f, 0.16f, 0.24f);
        }

        float3 col = (warm1 * g1 + warm2 * g2 * 0.90f + warm3 * streak * 0.68f) * band;
        float alpha = Hlsl.Clamp((g1 * 0.72f + g2 * 0.60f + streak * 0.46f) * intensity, 0.0f, 0.78f);
        return new float4(col * alpha, alpha);
    }
}

/// <summary>
/// 4. 玻璃雨滴落 — HLSL GPU 物理水珠球面法线、底部折射暗影、月牙高光、下滑水痕与玻璃涟漪
/// </summary>
[D2DInputCount(0)]
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
internal readonly partial struct RaindropGlassShader(
    float width,
    float height,
    float phase,
    float densityScale,
    float intensity) : ID2D1PixelShader
{
    private static float Hash21(float2 p)
    {
        p = Hlsl.Frac(p * new float2(123.34f, 345.45f));
        p += Hlsl.Dot(p, p + 34.345f);
        return Hlsl.Frac(p.X * p.Y);
    }

    public float4 Execute()
    {
        float2 pos = D2D.GetScenePosition().XY;
        float minS = Hlsl.Max(Hlsl.Min(width, height), 1.0f);
        float2 uv = pos / minS;

        float4 accum = new float4(0.0f, 0.0f, 0.0f, 0.0f);

        // Two realistic depth layers of droplets (large sliding + medium static/slow clinging)
        for (int layer = 0; layer < 2; layer++)
        {
            float gridScale = (layer == 0 ? 5.6f : 10.5f) * densityScale;
            float2 st = uv * new float2(gridScale, gridScale * 0.65f);

            float fall = phase * (layer == 0 ? 2.0f : 1.0f);
            st.Y -= fall;

            float2 id = Hlsl.Floor(st);
            float2 f = Hlsl.Frac(st) - 0.5f;

            float rnd = Hash21(id + (float)layer * 23.7f);
            if (rnd > 0.30f)
            {
                float wiggle = Hlsl.Sin(st.Y * 4.5f + rnd * 6.283f) * 0.16f;
                float2 dropPos = new float2((rnd - 0.65f) * 0.56f + wiggle, 0.0f);
                float2 d = f - dropPos;
                d.Y *= 0.78f; // teardrop vertical stretch

                float r = (layer == 0 ? 0.21f : 0.15f) * (0.72f + 0.56f * Hlsl.Frac(rnd * 17.3f));
                float dist = Hlsl.Length(d);

                // Drop cast shadow slightly below the droplet
                float shadowDist = Hlsl.Length(d - new float2(0.02f, r * 0.26f));
                if (shadowDist < r * 1.18f && dist >= r * 0.85f)
                {
                    float sh = Hlsl.SmoothStep(r * 1.18f, r * 0.75f, shadowDist) * 0.36f * intensity;
                    accum += new float4(new float3(0.03f, 0.05f, 0.09f) * sh, sh);
                }

                if (dist < r)
                {
                    float2 n = d / Hlsl.Max(r, 0.001f);
                    float nz = Hlsl.Sqrt(Hlsl.Max(1.0f - Hlsl.Dot(n, n), 0.0f));

                    // Crisp top-left specular crescent + bright bottom internal caustic + glass rim
                    float spec = Hlsl.Pow(Hlsl.Saturate(Hlsl.Dot(new float3(n, nz), Hlsl.Normalize(new float3(-0.46f, -0.58f, 0.67f)))), 14.0f);
                    float bottomCaustic = Hlsl.Pow(Hlsl.Saturate(n.Y * 1.25f), 1.8f) * (1.0f - nz * 0.55f);
                    float glassEdge = Hlsl.SmoothStep(r * 0.72f, r * 0.98f, dist);
                    float bodyMask = Hlsl.SmoothStep(r, r * 0.82f, dist);

                    float3 col = new float3(0.95f, 0.98f, 1.00f) * (spec * 1.15f + bottomCaustic * 0.68f + glassEdge * 0.34f)
                               + new float3(0.06f, 0.10f, 0.16f) * Hlsl.Saturate(-n.Y) * 0.30f;
                    float a = Hlsl.Saturate((spec * 0.92f + bottomCaustic * 0.55f + glassEdge * 0.34f + 0.14f) * bodyMask * intensity);
                    accum += new float4(col * a, a);
                }

                // Wet sliding trail above large drops
                if (layer == 0 && f.Y < 0.0f && Hlsl.Abs(d.X) < r * 0.36f)
                {
                    float trailFade = Hlsl.Saturate(1.0f + f.Y * 2.0f) * Hlsl.SmoothStep(r * 0.36f, 0.0f, Hlsl.Abs(d.X));
                    float ta = trailFade * 0.24f * intensity;
                    accum += new float4(new float3(0.90f, 0.95f, 1.0f) * ta, ta);
                }
            }
        }

        // Expanding soft glass ripple rings
        for (int rp = 0; rp < 3; rp++)
        {
            float fr = (float)rp;
            float rt = Hlsl.Frac(phase + fr * 0.333f);
            float2 rc = new float2(0.22f + fr * 0.28f, 0.24f + Hlsl.Frac(fr * 0.47f) * 0.52f);
            float rd = Hlsl.Length(uv - rc);
            float ringR = 0.025f + rt * 0.11f;
            float ring = Hlsl.Exp(-Hlsl.Pow((rd - ringR) * 85.0f, 2.0f)) * (1.0f - rt) * 0.38f * intensity;
            accum += new float4(new float3(0.88f, 0.96f, 1.0f) * ring, ring);
        }

        return Hlsl.Clamp(accum, 0.0f, 0.92f);
    }
}

/// <summary>
/// 5. 微光彩虹环 — HLSL GPU 柯西光学色散柔光彩虹光圈与斜向棱镜光带
/// </summary>
[D2DInputCount(0)]
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
internal readonly partial struct RainbowHaloShader(
    float width,
    float height,
    float omega,
    float centerX,
    float centerY,
    float haloRadius,
    float bandThickness,
    float intensity) : ID2D1PixelShader
{
    private static float3 SpectralColor(float t)
    {
        // Smooth optical spectrum from violet -> blue -> cyan -> green -> amber -> rose
        float3 c = 0.52f + 0.48f * Hlsl.Cos(6.28318f * (t + new float3(0.00f, 0.33f, 0.67f)));
        return Hlsl.Saturate(c);
    }

    public float4 Execute()
    {
        float2 pos = D2D.GetScenePosition().XY;
        float2 c = new float2(centerX, centerY);
        float2 d = pos - c;
        float dist = Hlsl.Length(d);

        // Smooth Gaussian-feathered circular rainbow halo (zero hard edges!)
        float signedR = (dist - haloRadius) / Hlsl.Max(bandThickness, 8.0f);
        float ringEnv = Hlsl.Exp(-signedR * signedR * 1.85f);
        float specT = Hlsl.Clamp(signedR * 0.42f + 0.5f, 0.0f, 1.0f);

        float pulse = 0.78f + 0.22f * Hlsl.Sin(omega * 2.0f + Hlsl.Atan2(d.Y, d.X));
        float3 ringCol = SpectralColor(specT);
        float ringAlpha = ringEnv * pulse * 0.44f * intensity;

        // Soft diagonal refracted prism flare
        float diagCoord = (d.X * 0.46f + d.Y * 0.88f) / Hlsl.Max(bandThickness * 2.2f, 16.0f);
        float diagEnv = Hlsl.Exp(-diagCoord * diagCoord * 1.4f) * Hlsl.Exp(-(dist * dist) / Hlsl.Max(haloRadius * haloRadius * 3.8f, 1.0f));
        float3 diagCol = SpectralColor(Hlsl.Clamp(diagCoord * 0.38f + 0.5f, 0.0f, 1.0f));
        float diagAlpha = diagEnv * 0.28f * intensity;

        float alpha = Hlsl.Clamp(ringAlpha + diagAlpha, 0.0f, 0.65f);
        float3 col = (ringCol * ringAlpha + diagCol * diagAlpha) / Hlsl.Max(alpha, 0.001f);
        return new float4(col * alpha, alpha);
    }
}

/// <summary>
/// 6. Cook-Torrance GGX 微表面物理材质 PBR 着色器
///    Input 0 = 1024×1024 无缝反照率贴图 (Albedo RGB)
///    Input 1 = 1024×1024 压缩法线/粗糙度/高度贴图 (R=NormalX, G=NormalY, B=Roughness, A=Height/MicroAO)
/// </summary>
[D2DInputCount(2)]
[D2DInputSimple(0)]
[D2DInputSimple(1)]
[D2DRequiresScenePosition]
[D2DShaderProfile(D2D1ShaderProfile.PixelShader50)]
[D2DGeneratedPixelShaderDescriptor]
internal readonly partial struct PbrMaterialReliefShader(
    float reliefStrength,
    float metallic,
    float roughnessScale,
    float specularGain,
    float overallOpacity,
    int materialMode,
    float lightPhase) : ID2D1PixelShader
{
    public float4 Execute()
    {
        float4 alb = D2D.GetInput(0);
        float4 nrmRaw = D2D.GetInput(1);

        // Recover straight NormalX, NormalY, Roughness from Win2D premultiplied alpha sample
        float height = Hlsl.Clamp(nrmRaw.A, 0.04f, 1.0f);
        float3 nrmStraight = Hlsl.Saturate(nrmRaw.RGB / height);

        // Reconstruct tangent-space normal N = (nx, ny, nz)
        float nx = (nrmStraight.X * 2.0f - 1.0f) * reliefStrength;
        float ny = (nrmStraight.Y * 2.0f - 1.0f) * reliefStrength;
        float3 n = Hlsl.Normalize(new float3(nx, ny, 1.0f));

        // Roughness mapped to GGX alpha (clamped to avoid division-by-zero specular spikes)
        float rough = Hlsl.Clamp(nrmStraight.Z * roughnessScale, 0.08f, 0.96f);
        float a = rough * rough;
        float a2 = a * a;

        // Subtle animated studio key light (breathing softbox sweep for dynamic video/Live Photo)
        float ang = lightPhase * 6.2831853f;
        float3 l = Hlsl.Normalize(new float3(
            -0.52f + 0.14f * Hlsl.Sin(ang),
            -0.62f + 0.10f * Hlsl.Cos(ang),
            0.58f));
        float3 v = new float3(0.0f, 0.0f, 1.0f);
        float3 h = Hlsl.Normalize(l + v);

        float ndotl = Hlsl.Saturate(Hlsl.Dot(n, l));
        float ndotv = Hlsl.Max(Hlsl.Dot(n, v), 0.001f);
        float ndoth = Hlsl.Saturate(Hlsl.Dot(n, h));
        float vdoth = Hlsl.Saturate(Hlsl.Dot(v, h));

        // Cook-Torrance GGX Normal Distribution Function (D)
        float denomD = ndoth * ndoth * (a2 - 1.0f) + 1.0f;
        float D = a2 / (3.14159265f * denomD * denomD + 0.0001f);

        // Smith-Schlick Geometry Function (G)
        float k = (rough + 1.0f) * (rough + 1.0f) * 0.125f;
        float gV = ndotv / (ndotv * (1.0f - k) + k);
        float gL = ndotl / (ndotl * (1.0f - k) + k);
        float G = gV * gL;

        // Schlick Fresnel (F)
        float f0Base = Hlsl.Lerp(0.04f, 0.82f, metallic);
        float fresnel = f0Base + (1.0f - f0Base) * Hlsl.Pow(1.0f - vdoth, 5.0f);

        // GGX Specular term (clamped for tasteful photographic highlight)
        float specRaw = (D * G * fresnel) / (4.0f * ndotv * Hlsl.Max(ndotl, 0.05f) + 0.001f);
        float spec = Hlsl.Clamp(specRaw * specularGain, 0.0f, 0.85f);

        // Micro-surface slope & cavity AO from height + normal tilt
        float slope = Hlsl.Length(new float2(nx, ny));
        float microContrast = Hlsl.Saturate(slope * 1.45f);
        float diffSigned = (ndotl - 0.54f) * 1.85f;
        float cavityAo = (0.5f - height) * 0.45f;

        // Material-specific photographic tinting
        float3 litRgb = new float3(0.99f, 0.99f, 1.00f);
        float3 darkRgb = new float3(0.06f, 0.06f, 0.09f);
        if (materialMode == 1)
        {
            // Warm archival paper (Kraft / Parchment / Newsprint / Washi)
            litRgb = new float3(1.00f, 0.95f, 0.84f);
            darkRgb = new float3(0.20f, 0.13f, 0.06f);
        }
        else if (materialMode == 2)
        {
            // Cool metallic / satin frosted acrylic
            litRgb = new float3(0.93f, 0.97f, 1.00f);
            darkRgb = new float3(0.05f, 0.08f, 0.13f);
        }
        else if (materialMode == 3)
        {
            // Laser Hologram thin-film spectral iridescence driven by normal + phase
            float2 pos = D2D.GetScenePosition().XY;
            float iridT = (pos.X * 0.0014f + pos.Y * 0.0010f) + (nx - ny) * 0.35f + lightPhase;
            litRgb = 0.62f + 0.38f * Hlsl.Cos(6.2831853f * (iridT + new float3(0.00f, 0.33f, 0.67f)));
            darkRgb = new float3(0.07f, 0.06f, 0.14f);
        }

        // Albedo micro-texture deviation centered around neutral 0.5 so light & dark cards stay crisp
        float3 albDelta = alb.RGB - new float3(0.5f, 0.5f, 0.5f);
        float albHighlight = Hlsl.Saturate(Hlsl.Max(albDelta.X, Hlsl.Max(albDelta.Y, albDelta.Z)) * 1.6f);
        float albShadow = Hlsl.Saturate(Hlsl.Max(-albDelta.X, Hlsl.Max(-albDelta.Y, -albDelta.Z)) * 1.6f);

        float hiTerm = Hlsl.Saturate(Hlsl.Max(0.0f, diffSigned) * microContrast + spec + albHighlight * 0.55f);
        float shTerm = Hlsl.Saturate(Hlsl.Max(0.0f, -diffSigned) * microContrast + Hlsl.Max(0.0f, cavityAo) + albShadow * 0.55f);

        float outA = Hlsl.Clamp((hiTerm + shTerm) * overallOpacity, 0.0f, 0.58f);
        float denomMix = Hlsl.Max(hiTerm + shTerm, 0.001f);
        float3 tintAlb = Hlsl.Saturate(litRgb * (0.78f + alb.RGB * 0.44f));
        float3 finalRgb = (tintAlb * hiTerm + darkRgb * shTerm) / denomMix;

        return new float4(finalRgb * outA, outA);
    }
}
